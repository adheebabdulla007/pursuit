using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Domain.Exceptions;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.IntegrationTests.Auth;

[Collection("Integration Tests")]
public sealed class RegistrationAtomicityTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task RejectedAccount_DoesNotReserveTheCompanyName()
    {
        var marker = Guid.NewGuid().ToString("N");
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        await users.AddAccountAsync(NewUser(marker, null), null);

        // The email check has already passed for both requests when they race, so only the index is left.
        using var racing = factory.Services.CreateScope();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = $"Company {marker}", Slug = marker };
        var late = () => racing.ServiceProvider.GetRequiredService<IUserRepository>()
            .AddAccountAsync(NewUser(marker, tenant.Id), tenant);

        await late.Should().ThrowAsync<BusinessRuleException>().WithMessage("An account with email*");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Tenants.AnyAsync(value => value.Slug == marker)).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimultaneousRegistrations_CreateExactlyOneAccount(bool sameEmail)
    {
        var marker = Guid.NewGuid().ToString("N");
        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            using var scope = factory.Services.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<IAuthService>().RegisterAsync(new RegisterDto
                {
                    FirstName = "Race", LastName = "Condition", Password = "TestPassword123!", Role = "Employer",
                    Email = sameEmail ? $"{marker}@test.com" : $"{marker}-{index}@test.com",
                    TenantName = sameEmail ? $"{marker} {index}" : marker
                });
                return true;
            }
            catch (BusinessRuleException)
            {
                return false;
            }
        }));

        attempts.Count(created => created).Should().Be(1);
        using var verify = factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Users.IgnoreQueryFilters().CountAsync(user => user.Email.StartsWith(marker))).Should().Be(1);
        (await db.Tenants.CountAsync(tenant => tenant.Slug.StartsWith(marker))).Should().Be(1);
    }

    private static User NewUser(string marker, Guid? tenantId) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenantId, Email = $"{marker}@test.com", PasswordHash = "x",
        FirstName = "Test", LastName = "User", Role = tenantId is null ? UserRole.JobSeeker : UserRole.Employer
    };
}
