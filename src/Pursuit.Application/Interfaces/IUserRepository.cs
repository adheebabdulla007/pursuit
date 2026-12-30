using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;

namespace Pursuit.Application.Interfaces;

public interface IUserRepository : IRepository<User>
{
    Task<bool> IsAuthenticationAllowedAsync(Guid userId, Guid securityVersion, UserRole role,
        Guid? tenantId, CancellationToken cancellationToken = default);

    /// <summary>Saves the account and, for an employer, its new company in one transaction.</summary>
    Task AddAccountAsync(User user, Tenant? tenant, CancellationToken cancellationToken = default);

    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<User?> GetEmployerByTenantIdAsync(Guid tenantId, CancellationToken cancellationToken = default);

    Task<bool> ExistsByRoleAsync(UserRole role, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<User>> GetPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default);

    Task<int> CountAsync(CancellationToken cancellationToken = default);

    Task<int> CountByRoleAsync(UserRole role, CancellationToken cancellationToken = default);

    Task<User?> GetByIdIgnoringFiltersAsync(Guid id, CancellationToken cancellationToken = default);
}
