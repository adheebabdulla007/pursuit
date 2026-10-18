using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Pursuit.Application.Messages;
using Pursuit.Application.Services;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.IntegrationTests.Applications;

[Collection("Integration Tests")]
public sealed class ApplicationOutboxTests
{
    private readonly CustomWebApplicationFactory _factory;

    public ApplicationOutboxTests(CustomWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task Submission_CommitsApplicationAndOnePendingEvent()
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var marker = Guid.NewGuid().ToString("N");
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = $"Company {marker}", Slug = marker };
        var seeker = new User
        {
            Id = Guid.NewGuid(), Email = $"seeker-{marker}@test.com", PasswordHash = "x",
            FirstName = "Test", LastName = "Seeker", Role = UserRole.JobSeeker
        };
        var employer = new User
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, Email = $"employer-{marker}@test.com",
            PasswordHash = "x", FirstName = "Test", LastName = "Employer", Role = UserRole.Employer
        };
        var job = new Job
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, Title = $"Job {marker}",
            Description = "A role", Location = "Remote", SalaryMin = 1000,
            SalaryMax = 2000, JobType = JobType.FullTime, IsActive = true
        };
        db.Tenants.Add(tenant);
        db.Users.AddRange(seeker, employer);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var service = new ApplicationService(
            services.GetRequiredService<IApplicationRepository>(),
            services.GetRequiredService<IJobRepository>(),
            new TestCurrentUser(seeker.Id),
            services.GetRequiredService<IUserRepository>(),
            services.GetRequiredService<ITenantRepository>(),
            services.GetRequiredService<ILogger<ApplicationService>>());

        var result = await service.ApplyAsync(new CreateApplicationDto
        {
            JobId = job.Id,
            ResumeUrl = "https://example.test/resume.pdf"
        });

        result.JobId.Should().Be(job.Id);
        (await db.Applications.IgnoreQueryFilters().CountAsync(a => a.JobId == job.Id && a.ApplicantId == seeker.Id))
            .Should().Be(1);
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM dbo.OutboxMessages WHERE Payload LIKE {0}",
            $"%{result.Id}%").SingleAsync()).Should().Be(1);

        var duplicate = () => service.ApplyAsync(new CreateApplicationDto
        {
            JobId = job.Id,
            ResumeUrl = "https://example.test/another-resume.pdf"
        });
        await duplicate.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("You have already applied to this job.");
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM dbo.OutboxMessages WHERE Payload LIKE {0}",
            $"%{result.Id}%").SingleAsync()).Should().Be(1);
    }

    [Fact]
    public async Task OutboxInsertFailure_RollsBackApplication()
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var marker = Guid.NewGuid().ToString("N");
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = $"Company {marker}", Slug = marker };
        var seeker = new User
        {
            Id = Guid.NewGuid(), Email = $"seeker-{marker}@test.com", PasswordHash = "x",
            FirstName = "Test", LastName = "Seeker", Role = UserRole.JobSeeker
        };
        var employer = new User
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, Email = $"employer-{marker}@test.com",
            PasswordHash = "x", FirstName = "Test", LastName = "Employer", Role = UserRole.Employer
        };
        var job = new Job
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, Title = $"Job {marker}",
            Description = "A role", Location = "Remote", SalaryMin = 1000,
            SalaryMax = 2000, JobType = JobType.FullTime, IsActive = true
        };
        db.Tenants.Add(tenant);
        db.Users.AddRange(seeker, employer);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var duplicateEventId = Guid.NewGuid();
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = duplicateEventId,
            EventType = nameof(ApplicationSubmittedMessage),
            Payload = "{}",
            CreatedAtUtc = DateTime.UtcNow,
            NextAttemptAtUtc = DateTime.UtcNow.AddHours(1)
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var application = new Pursuit.Domain.Entities.Application
        {
            Id = Guid.NewGuid(), JobId = job.Id, TenantId = tenant.Id,
            ApplicantId = seeker.Id, ResumeUrl = "https://example.test/resume.pdf"
        };
        var action = () => services.GetRequiredService<IApplicationRepository>()
            .AddWithSubmissionEventAsync(application, new ApplicationSubmittedMessage
            {
                EventId = duplicateEventId, ApplicationId = application.Id
            });

        await action.Should().ThrowAsync<DbUpdateException>();
        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await verifyDb.Applications.IgnoreQueryFilters().CountAsync(a => a.Id == application.Id))
            .Should().Be(0);
    }

    private sealed class TestCurrentUser(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public Guid? TenantId => null;
        public UserRole Role => UserRole.JobSeeker;
        public bool IsAuthenticated => true;
    }

}
