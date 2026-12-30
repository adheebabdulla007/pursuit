using FluentValidation;
using Pursuit.Application.DTOs;

namespace Pursuit.Application.Validators;

public class UpdateJobDtoValidator : AbstractValidator<UpdateJobDto>
{
    private const int RowVersionLength = 8;

    public UpdateJobDtoValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Title is required.")
            .MaximumLength(300).WithMessage("Title must be 300 characters or less.");

        RuleFor(x => x.Description)
            .NotEmpty().WithMessage("Description is required.")
            .MaximumLength(5000).WithMessage("Description must be 5000 characters or less.");

        RuleFor(x => x.Location)
            .NotEmpty().WithMessage("Location is required.")
            .MaximumLength(200).WithMessage("Location must be 200 characters or less.");

        RuleFor(x => x.SalaryMin)
            .GreaterThanOrEqualTo(0).WithMessage("SalaryMin cannot be negative.")
            .PrecisionScale(18, 2, ignoreTrailingZeros: true)
            .WithMessage("SalaryMin must have at most 16 whole digits and 2 decimals.");

        RuleFor(x => x.SalaryMax)
            .GreaterThanOrEqualTo(0).WithMessage("SalaryMax cannot be negative.")
            .PrecisionScale(18, 2, ignoreTrailingZeros: true)
            .WithMessage("SalaryMax must have at most 16 whole digits and 2 decimals.")
            .GreaterThan(x => x.SalaryMin).WithMessage("SalaryMax must be greater than SalaryMin.");

        RuleFor(x => x.JobType)
            .IsInEnum().WithMessage("JobType must be a valid job type.");

        RuleFor(x => x.IsActive)
            .NotNull().WithMessage("IsActive is required.");

        RuleFor(x => x.Version)
            .Must(BeARowVersion).WithMessage("Version must be the value returned with the job.");
    }

    private static bool BeARowVersion(string? version) =>
        version is not null
        && Convert.TryFromBase64String(version, stackalloc byte[RowVersionLength], out var written)
        && written == RowVersionLength;
}
