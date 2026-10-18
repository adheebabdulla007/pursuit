using Pursuit.Application.DTOs;
using Pursuit.Application.Validators;

namespace Pursuit.IntegrationTests.Auth;

public sealed class AuthInputBoundsTests
{
    [Fact]
    public void Login_RejectsOversizedEmailAndPassword()
    {
        var result = new LoginDtoValidator().Validate(new LoginDto
        {
            Email = new string('a', 257) + "@example.com",
            Password = new string('P', 129)
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == "Email" && error.ErrorMessage.Contains("256"));
        Assert.Contains(result.Errors, error => error.PropertyName == "Password" && error.ErrorMessage.Contains("128"));
    }

    [Fact]
    public void Registration_RejectsOversizedPassword()
    {
        var result = new RegisterDtoValidator().Validate(new RegisterDto
        {
            FirstName = "Test", LastName = "Person", Email = "person@example.com",
            Password = "Password123!" + new string('a', 129), Role = "JobSeeker"
        });

        Assert.Contains(result.Errors, error => error.PropertyName == "Password" && error.ErrorMessage.Contains("128"));
    }
}
