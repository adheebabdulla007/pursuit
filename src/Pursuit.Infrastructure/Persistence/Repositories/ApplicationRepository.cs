using Microsoft.EntityFrameworkCore;
using Pursuit.Application.Interfaces;
using Pursuit.Application.Messages;
using System.Text.Json;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.Infrastructure.Persistence.Repositories;

public class ApplicationRepository : Repository<Domain.Entities.Application>, IApplicationRepository
{
    public ApplicationRepository(AppDbContext context) : base(context)
    {
    }

    public async Task AddWithSubmissionEventAsync(
        Domain.Entities.Application application,
        ApplicationSubmittedMessage message,
        CancellationToken cancellationToken = default)
    {
        await _dbSet.AddAsync(application, cancellationToken);
        await _context.OutboxMessages.AddAsync(new OutboxMessage
        {
            Id = message.EventId,
            EventType = nameof(ApplicationSubmittedMessage),
            Payload = JsonSerializer.Serialize(message),
            CreatedAtUtc = DateTime.UtcNow,
            NextAttemptAtUtc = DateTime.UtcNow
        }, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Domain.Entities.Application>> GetByJobAsync(
        Guid jobId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .Include(a => a.Job)
                .ThenInclude(j => j.Tenant)
            .Include(a => a.Applicant)
            .Where(a => a.JobId == jobId)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountByJobAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        return await _dbSet.CountAsync(a => a.JobId == jobId, cancellationToken);
    }

    public async Task<IReadOnlyList<Domain.Entities.Application>> GetByApplicantAsync(
        Guid applicantId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .Include(a => a.Applicant)
            .Include(a => a.Job)
                .ThenInclude(j => j.Tenant)
            .Where(a => a.ApplicantId == applicantId)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountByApplicantAsync(Guid applicantId, CancellationToken cancellationToken = default)
    {
        return await _dbSet.CountAsync(a => a.ApplicantId == applicantId, cancellationToken);
    }

    public async Task<bool> ExistsAsync(
        Guid jobId,
        Guid applicantId,
        CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .AnyAsync(a => a.JobId == jobId && a.ApplicantId == applicantId, cancellationToken);
    }

    public async Task<IReadOnlyList<Domain.Entities.Application>> GetByStatusAsync(
        ApplicationStatus status,
        CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .Where(a => a.Status == status)
            .ToListAsync(cancellationToken);
    }

    public async Task<Domain.Entities.Application?> GetByIdWithDetailsAsync(
    Guid id,
    CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .Include(a => a.Job)
                .ThenInclude(j => j.Tenant)
            .Include(a => a.Applicant)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .IgnoreQueryFilters()
            .CountAsync(cancellationToken);
    }
}
