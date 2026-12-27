using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Exceptions;

namespace Pursuit.Application.Services;

public class UserService : IUserService
{
    private readonly IUserRepository _userRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IRefreshTokenRepository _refreshTokenRepository;

    public UserService(
        IUserRepository userRepository,
        ICurrentUserService currentUserService,
        IRefreshTokenRepository refreshTokenRepository)
    {
        _userRepository = userRepository;
        _currentUserService = currentUserService;
        _refreshTokenRepository = refreshTokenRepository;
    }

    public async Task<PagedResult<UserDto>> GetAllUsersAsync(int page, int pageSize, CancellationToken cancellationToken = default)
    {
        Common.PaginationPolicy.EnsureValid(page, pageSize);
        var users = await _userRepository.GetPagedAsync(page, pageSize, cancellationToken);
        var total = await _userRepository.CountAsync(cancellationToken);

        return new PagedResult<UserDto>
        {
            Items = users.Select(MapToDto).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task SetUserStatusAsync(Guid userId, bool isActive, CancellationToken cancellationToken = default)
    {
        if (userId == _currentUserService.UserId)
            throw new BusinessRuleException("You cannot change your own account status.");

        await _refreshTokenRepository.ExecuteWithUserLockAsync(userId, async () =>
        {
            var user = await _userRepository.GetByIdIgnoringFiltersAsync(userId, cancellationToken)
                ?? throw new KeyNotFoundException($"User with ID {userId} not found.");
            user.IsActive = isActive;
            if (!isActive)
                user.SecurityVersion = Guid.NewGuid();
            await _userRepository.UpdateAsync(user, cancellationToken);
            if (!isActive)
                await _refreshTokenRepository.RevokeAllForUserAsync(userId, cancellationToken);
            return true;
        }, cancellationToken);
    }

    private static UserDto MapToDto(User user) => new()
    {
        Id = user.Id,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Email = user.Email,
        Role = user.Role,
        TenantId = user.TenantId,
        CreatedAt = user.CreatedAt,
        IsActive = user.IsActive
    };
}
