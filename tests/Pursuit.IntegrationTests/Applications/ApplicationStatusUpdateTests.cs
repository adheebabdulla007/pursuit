using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Application.Interfaces;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Persistence;
using Pursuit.IntegrationTests.Infrastructure;

namespace Pursuit.IntegrationTests.Applications;

[Collection("Integration Tests")]
public sealed class ApplicationStatusUpdateTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task StatusChange_DoesNotWriteBackAStaleCopyOfTheApplicant()
    {
        using var employer = await ApiSession.CreateAsync(factory, UserRole.Employer);
        using var seeker = await ApiSession.CreateAsync(factory, UserRole.JobSeeker);
        var job = await employer.PostJobAsync($"status-{Guid.NewGuid():N}");
        var applicationId = Guid.NewGuid();
        using (var seed = factory.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Applications.Add(new Pursuit.Domain.Entities.Application
            {
                Id = applicationId, JobId = job.Id, TenantId = employer.User.TenantId!.Value,
                ApplicantId = seeker.User.Id, ResumeUrl = "https://example.test/resume.pdf"
            });
            await db.SaveChangesAsync();
        }

        using var employerScope = factory.Services.CreateScope();
        var applications = employerScope.ServiceProvider.GetRequiredService<IApplicationRepository>();
        var application = (await applications.GetByIdWithDetailsAsync(applicationId))!;
        application.Applicant.IsActive.Should().BeTrue();

        using (var adminScope = factory.Services.CreateScope())
            await adminScope.ServiceProvider.GetRequiredService<AppDbContext>().Users
                .Where(user => user.Id == seeker.User.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(user => user.IsActive, false));

        application.Status = ApplicationStatus.Reviewed;
        await applications.UpdateAsync(application);

        using var verify = factory.Services.CreateScope();
        var stored = await verify.ServiceProvider.GetRequiredService<AppDbContext>().Applications
            .Include(value => value.Applicant).SingleAsync(value => value.Id == applicationId);
        stored.Status.Should().Be(ApplicationStatus.Reviewed);
        stored.Applicant.IsActive.Should().BeFalse();
    }
}
