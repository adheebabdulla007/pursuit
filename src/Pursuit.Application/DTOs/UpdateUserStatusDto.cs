namespace Pursuit.Application.DTOs;

public class UpdateUserStatusDto
{
    /// <summary>Nullable so that an omitted value is rejected instead of being read as false.</summary>
    public bool? IsActive { get; set; }
}