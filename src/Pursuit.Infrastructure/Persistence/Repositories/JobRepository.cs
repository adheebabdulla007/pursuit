using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Pursuit.Application.Interfaces;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Persistence;
using Pursuit.Domain.Exceptions;

namespace Pursuit.Infrastructure.Persistence.Repositories;

public class JobRepository : Repository<Job>, IJobRepository
{
    public JobRepository(AppDbContext context) : base(context)
    {
    }

    public new async Task<Job?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .Include(j => j.Tenant)
            .FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
    }

    // The Restrict FK from Applications is the guard. Checking for applications first
    // would leave a window in which one is submitted between the check and the delete.
    public override async Task DeleteAsync(Job job, CancellationToken cancellationToken = default)
    {
        try
        {
            await base.DeleteAsync(job, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 })
        {
            throw new BusinessRuleException(
                "This job has applications and cannot be deleted. Deactivate it instead.", ex);
        }
    }

    public async Task<IReadOnlyList<Job>> SearchAsync(
        string? title,
        string? location,
        JobType? jobType,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbSet
            .Include(j => j.Tenant)
            .Where(j => j.IsActive);

        if (!string.IsNullOrWhiteSpace(title))
            query = query.Where(j => j.Title.Contains(title));

        if (!string.IsNullOrWhiteSpace(location))
            query = query.Where(j => j.Location.Contains(location));

        if (jobType.HasValue)
            query = query.Where(j => j.JobType == jobType.Value);

        return await query
            .OrderByDescending(j => j.CreatedAt)
            .ThenByDescending(j => j.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountAsync(
        string? title,
        string? location,
        JobType? jobType,
        CancellationToken cancellationToken = default)
    {
        var query = _dbSet
            .Where(j => j.IsActive);

        if (!string.IsNullOrWhiteSpace(title))
            query = query.Where(j => j.Title.Contains(title));

        if (!string.IsNullOrWhiteSpace(location))
            query = query.Where(j => j.Location.Contains(location));

        if (jobType.HasValue)
            query = query.Where(j => j.JobType == jobType.Value);

        return await query.CountAsync(cancellationToken);
    }

    public async Task<int> CountAllAsync(CancellationToken cancellationToken = default)
    {
        return await _dbSet.CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Job>> GetByTenantAsync(
        Guid tenantId,
        bool? isActive,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbSet
            .Include(j => j.Tenant)
            .Where(j => j.TenantId == tenantId);

        if (isActive.HasValue)
            query = query.Where(j => j.IsActive == isActive.Value);

        return await query
            .OrderByDescending(j => j.CreatedAt)
            .ThenByDescending(j => j.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountByTenantAsync(
        Guid tenantId,
        bool? isActive,
        CancellationToken cancellationToken = default)
    {
        var query = _dbSet.Where(j => j.TenantId == tenantId);

        if (isActive.HasValue)
            query = query.Where(j => j.IsActive == isActive.Value);

        return await query.CountAsync(cancellationToken);
    }
}
