using Pursuit.Domain.Enums;

namespace Pursuit.Application.DTOs;

public class UpdateJobDto
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public decimal SalaryMin { get; set; }
    public decimal SalaryMax { get; set; }
    public JobType JobType { get; set; }
    /// <summary>Nullable so that an omitted value is rejected instead of being read as false.</summary>
    public bool? IsActive { get; set; }

    /// <summary>The version of the job this edit is based on.</summary>
    public string Version { get; set; } = string.Empty;
}