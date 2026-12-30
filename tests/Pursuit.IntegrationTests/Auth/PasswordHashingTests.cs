using FluentAssertions;
using Microsoft.AspNetCore.Cryptography.KeyDerivation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Identity;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.IntegrationTests.Auth;

[Collection("Integration Tests")]
public sealed class PasswordHashingTests(CustomWebApplicationFactory factory)
{
    private const string Password = "TestPassword123!";

    [Fact]
    public void NewHash_VerifiesOnlyItsOwnPassword()
    {
        var hasher = new PasswordHasher();
        var hash = hasher.Hash(Password);

        hash.Should().StartWith("v2.600000.");
        hasher.Verify(Password, hash).Should().BeTrue();
        hasher.Verify("Other" + Password, hash).Should().BeFalse();
        hasher.NeedsRehash(hash).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64")]
    [InlineData("v2.600000")]
    [InlineData("v2.0.AAAA")]
    [InlineData("AAAA")]
    public void MissingOrMalformedHash_IsRejectedWithoutThrowing(string? hash)
    {
        new PasswordHasher().Verify(Password, hash).Should().BeFalse();
    }

    [Fact]
    public async Task Login_UpgradesAHashFromTheFirstFormat()
    {
        byte[] salt = [.. Enumerable.Range(1, 16).Select(value => (byte)value)];
        var legacyHash = Convert.ToBase64String(
            [.. salt, .. KeyDerivation.Pbkdf2(Password, salt, KeyDerivationPrf.HMACSHA256, 100_000, 32)]);
        var user = new User
        {
            Id = Guid.NewGuid(), Email = $"legacy-{Guid.NewGuid()}@test.com", PasswordHash = legacyHash,
            FirstName = "Legacy", LastName = "Hash", Role = UserRole.JobSeeker
        };
        using (var seed = factory.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        await LoginAsync(user.Email);
        using (var verify = factory.Services.CreateScope())
            (await verify.ServiceProvider.GetRequiredService<AppDbContext>().Users
                .SingleAsync(value => value.Id == user.Id)).PasswordHash.Should().StartWith("v2.600000.");

        await LoginAsync(user.Email);
    }

    private async Task LoginAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var session = await scope.ServiceProvider.GetRequiredService<IAuthService>()
            .LoginAsync(new LoginDto { Email = email, Password = Password });
        session.Email.Should().Be(email);
    }
}
