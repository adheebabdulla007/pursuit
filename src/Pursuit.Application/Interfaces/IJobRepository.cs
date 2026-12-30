using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;

namespace Pursuit.Application.Interfaces;

public interface IJobRepository : IRepository<Job>
{
    /// <summary>Saves the job only if it is still at the version the caller read.</summary>
    Task UpdateAsync(Job job, byte[] expectedVersion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Job>> SearchAsync(
        string? title,
        string? location,
        JobType? jobType,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<int> CountAsync(
        string? title,
        string? location,
        JobType? jobType,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// True while the company is active and at least one employer account can still review applications.
    /// </summary>
    Task<bool> IsTenantHiringAsync(Guid tenantId, CancellationToken cancellationToken = default);

    Task<int> CountAllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Job>> GetByTenantAsync(
        Guid tenantId,
        bool? isActive,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<int> CountByTenantAsync(
        Guid tenantId,
        bool? isActive,
        CancellationToken cancellationToken = default);
}
