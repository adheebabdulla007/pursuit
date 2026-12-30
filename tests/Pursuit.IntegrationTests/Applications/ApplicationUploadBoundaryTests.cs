using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pursuit.Application.Interfaces;
using Pursuit.Application.DTOs;
using Pursuit.API.Controllers;
using Pursuit.Application.Security;
using Pursuit.IntegrationTests.Infrastructure;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.IntegrationTests.Applications;

[Collection("Integration Tests")]
public class ApplicationUploadBoundaryTests
{
    private readonly CustomWebApplicationFactory _factory;

    public ApplicationUploadBoundaryTests(CustomWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task DuplicateApplication_DoesNotUploadAnotherResume()
    {
        var marker = Guid.NewGuid().ToString("N");
        Guid jobId;
        string seekerToken;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var tenant = new Tenant { Id = Guid.NewGuid(), Name = $"Company {marker}", Slug = marker };
            var seeker = new User
            {
                Id = Guid.NewGuid(), Email = $"seeker-{marker}@test.com", PasswordHash = "x",
                FirstName = "Test", LastName = "Seeker", Role = UserRole.JobSeeker
            };
            var job = new Job
            {
                Id = Guid.NewGuid(), TenantId = tenant.Id, Title = "Open job",
                Description = "A role", Location = "Remote", SalaryMin = 1_000,
                SalaryMax = 2_000, JobType = JobType.FullTime, IsActive = true
            };
            db.Tenants.Add(tenant);
            db.Users.AddRange(seeker, new User
            {
                Id = Guid.NewGuid(), TenantId = tenant.Id, Email = $"employer-{marker}@test.com",
                PasswordHash = "x", FirstName = "Test", LastName = "Employer", Role = UserRole.Employer
            });
            db.Jobs.Add(job);
            db.Applications.Add(new Domain.Entities.Application
            {
                Id = Guid.NewGuid(), JobId = job.Id, TenantId = tenant.Id,
                ApplicantId = seeker.Id, ResumeUrl = "https://example.test/resume.pdf",
                Status = ApplicationStatus.Applied
            });
            await db.SaveChangesAsync();
            jobId = job.Id;
            seekerToken = tokenService.GenerateToken(seeker);
        }

        var storage = new CountingBlobStorageService();
        using var app = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IBlobStorageService>();
            services.AddSingleton<IBlobStorageService>(storage);
        }));
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", seekerToken);
        using var body = new MultipartFormDataContent();
        body.Add(new StringContent(jobId.ToString()), "jobId");
        using var resume = new ByteArrayContent("%PDF-1.4"u8.ToArray());
        resume.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        body.Add(resume, "resume", "resume.pdf");

        var response = await client.PostAsync("/api/applications", body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("already applied");
        storage.UploadCount.Should().Be(0);
    }

    [Theory]
    [InlineData("malware.exe", "application/pdf", "MZ")]
    [InlineData("page.html", "application/pdf", "<script>alert(1)</script>")]
    [InlineData("resume.docx", ResumeFilePolicy.DocxContentType, "%PDF-1.4")]
    [InlineData("resume.docx", ResumeFilePolicy.DocxContentType, "PK\u0003\u0004")]
    public async Task ContentThatDoesNotMatchTheDeclaredType_IsNotStored(
        string fileName, string contentType, string content)
    {
        var storage = new CountingBlobStorageService();
        var controller = new ApplicationsController(new LateDuplicateApplicationService(), storage);

        var result = await controller.Apply(
            Guid.NewGuid(), FormFile(fileName, contentType, Encoding.ASCII.GetBytes(content)), CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
        storage.UploadCount.Should().Be(0);
    }

    [Theory]
    [InlineData(0xFF)]
    [InlineData(0x00)]
    public async Task DamagedArchive_IsRejectedAsInvalidContent(byte filler)
    {
        // An end-of-directory record whose size and offset fields are nonsense.
        byte[] damaged = [.. new byte[64], 0x50, 0x4B, 0x05, 0x06, .. Enumerable.Repeat(filler, 16), 0, 0];
        var controller = new ApplicationsController(new LateDuplicateApplicationService(), new CountingBlobStorageService());

        var result = await controller.Apply(
            Guid.NewGuid(), FormFile("resume.docx", ResumeFilePolicy.DocxContentType, damaged), CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task StoredName_ComesFromTheContent_NotTheClientFileName()
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("[Content_Types].xml");
            archive.CreateEntry("word/document.xml");
        }
        var storage = new CountingBlobStorageService();
        var controller = new ApplicationsController(new LateDuplicateApplicationService(), storage);

        var action = () => controller.Apply(Guid.NewGuid(),
            FormFile($"cv.{new string('x', 600)}", ResumeFilePolicy.DocxContentType, buffer.ToArray()),
            CancellationToken.None);

        await action.Should().ThrowAsync<InvalidOperationException>("the fake service rejects after the upload");
        storage.LastFileName.Should().Be("resume.docx");
    }

    [Fact]
    public async Task OversizedRequestBody_IsRejectedBeforeTheApplicationRuns()
    {
        using var seeker = await ApiSession.CreateAsync(_factory, UserRole.JobSeeker);
        using var resume = new ByteArrayContent(new byte[ResumeFilePolicy.MaxRequestBytes + 1]);
        resume.Headers.ContentType = new MediaTypeHeaderValue(ResumeFilePolicy.PdfContentType);
        using var body = new MultipartFormDataContent
        {
            { new StringContent(Guid.NewGuid().ToString()), "jobId" },
            { resume, "resume", "resume.pdf" }
        };

        using var response = await seeker.Client.PostAsync("/api/applications", body);

        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("File size must not exceed",
            "the framework limit must stop the read before the action measures the file");
    }

    private static FormFile FormFile(string fileName, string contentType, byte[] content) =>
        new(new MemoryStream(content), 0, content.Length, "resume", fileName)
        {
            Headers = new HeaderDictionary(), ContentType = contentType
        };

    [Fact]
    public async Task DuplicateDetectedAfterUpload_DeletesUnreferencedResume()
    {
        var storage = new CountingBlobStorageService();
        var controller = new ApplicationsController(new LateDuplicateApplicationService(), storage);
        var bytes = "%PDF-1.4"u8.ToArray();
        using var stream = new MemoryStream(bytes);
        var resume = new FormFile(stream, 0, bytes.Length, "resume", "resume.pdf")
        {
            Headers = new HeaderDictionary(), ContentType = "application/pdf"
        };

        var action = () => controller.Apply(Guid.NewGuid(), resume, CancellationToken.None);

        await action.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("You have already applied to this job.");
        storage.UploadCount.Should().Be(1);
        storage.DeleteCount.Should().Be(1);
    }

    [Fact]
    public async Task JobRemovedAfterUpload_DeletesUnreferencedResume()
    {
        var storage = new CountingBlobStorageService();
        var controller = new ApplicationsController(
            new LateDuplicateApplicationService(new KeyNotFoundException("Job no longer exists.")), storage);
        var bytes = "%PDF-1.4"u8.ToArray();
        using var stream = new MemoryStream(bytes);
        var resume = new FormFile(stream, 0, bytes.Length, "resume", "resume.pdf")
        {
            Headers = new HeaderDictionary(), ContentType = "application/pdf"
        };

        var action = () => controller.Apply(Guid.NewGuid(), resume, CancellationToken.None);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        storage.UploadCount.Should().Be(1);
        storage.DeleteCount.Should().Be(1);
    }

    private sealed class CountingBlobStorageService : IBlobStorageService
    {
        public int UploadCount { get; private set; }
        public int DeleteCount { get; private set; }
        public string? LastFileName { get; private set; }

        public Task<string> UploadAsync(Stream fileStream, string fileName, string contentType, CancellationToken cancellationToken = default)
        {
            UploadCount++;
            LastFileName = fileName;
            return Task.FromResult("https://example.test/extra.pdf");
        }

        public Task<string> GetDownloadUrlAsync(string blobUrl, TimeSpan expiry, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string blobUrl, CancellationToken cancellationToken = default)
        {
            DeleteCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class LateDuplicateApplicationService(Exception? failure = null) : IApplicationService
    {
        public Task EnsureCanApplyAsync(Guid jobId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ApplicationDto> ApplyAsync(CreateApplicationDto dto, CancellationToken cancellationToken = default) =>
            throw failure ?? new InvalidOperationException("You have already applied to this job.");
        public Task<PagedResult<ApplicationDto>> GetMyApplicationsAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ApplicationDto>> GetByJobAsync(Guid jobId, int page, int pageSize,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApplicationDto> UpdateStatusAsync(Guid applicationId, UpdateApplicationStatusDto dto,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApplicationDto> GetByIdAsync(Guid applicationId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> GetResumeStorageUrlAsync(Guid applicationId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
