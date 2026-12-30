using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Pursuit.Application.Common;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Domain.Exceptions;

namespace Pursuit.Application.Services;

public class JobService : IJobService
{
    private const int MaxSearchTextLength = 200;

    private readonly IJobRepository _jobRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly ICacheService _cacheService;

    public JobService(
        IJobRepository jobRepository,
        ICurrentUserService currentUserService,
        ICacheService cacheService)
    {
        _jobRepository = jobRepository;
        _currentUserService = currentUserService;
        _cacheService = cacheService;
    }

    public async Task<JobDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var job = await _jobRepository.GetByIdAsync(id, cancellationToken);

        if (job is null)
            throw new KeyNotFoundException($"Job with ID {id} was not found.");

        var dto = MapToDto(job);
        // A job nobody can review is presented as closed; the employer's own setting is left untouched.
        dto.IsActive = job.IsActive && await _jobRepository.IsTenantHiringAsync(job.TenantId, cancellationToken);
        return dto;
    }

    public async Task<PagedResult<JobDto>> SearchAsync(
        string? title,
        string? location,
        JobType? jobType,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationPolicy.EnsureValid(page, pageSize);

        if (title?.Length > MaxSearchTextLength || location?.Length > MaxSearchTextLength)
            throw new InvalidRequestException($"Search text must be {MaxSearchTextLength} characters or less.");

        // The version must be read before the database, or a concurrent write could be cached as current.
        var version = await _cacheService.GetVersionAsync(JobSearchCache.VersionKey, cancellationToken);
        var cacheKey = version is null
            ? null
            : JobSearchCache.BuildKey(version, title, location, jobType, page, pageSize);

        if (cacheKey is not null
            && await _cacheService.GetAsync<PagedResult<JobDto>>(cacheKey, cancellationToken) is { } cached)
            return cached;

        var jobs = await _jobRepository.SearchAsync(title, location, jobType, page, pageSize, cancellationToken);
        // A page that is not full is the last one, so the total is known without scanning again.
        var isLastPage = jobs.Count < pageSize && (page == 1 || jobs.Count > 0);
        var total = isLastPage
            ? (page - 1) * pageSize + jobs.Count
            : await _jobRepository.CountAsync(title, location, jobType, cancellationToken);

        var result = new PagedResult<JobDto>
        {
            Items = jobs.Select(MapToDto).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };

        if (cacheKey is not null)
            await _cacheService.SetAsync(cacheKey, result, JobSearchCache.Lifetime, cancellationToken);

        return result;
    }

    public async Task<JobDto> CreateAsync(CreateJobDto dto, CancellationToken cancellationToken = default)
    {
        var tenantId = _currentUserService.TenantId
            ?? throw new UnauthorizedAccessException("Employer tenant not found.");

        var job = new Job
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Title = dto.Title,
            Description = dto.Description,
            Location = dto.Location,
            SalaryMin = dto.SalaryMin,
            SalaryMax = dto.SalaryMax,
            JobType = dto.JobType,
            IsActive = true
        };

        await _jobRepository.AddAsync(job, cancellationToken);
        await _cacheService.RenewVersionAsync(JobSearchCache.VersionKey, cancellationToken);

        var created = await _jobRepository.GetByIdAsync(job.Id, cancellationToken)
            ?? throw new InvalidOperationException("Job was created but could not be reloaded.");

        return MapToDto(created);
    }

    public async Task<JobDto> UpdateAsync(Guid id, UpdateJobDto dto, CancellationToken cancellationToken = default)
    {
        var job = await _jobRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException($"Job with ID {id} was not found.");

        if (job.TenantId != _currentUserService.TenantId)
            throw new ForbiddenAccessException("You do not have permission to modify this job.");

        job.Title = dto.Title;
        job.Description = dto.Description;
        job.Location = dto.Location;
        job.SalaryMin = dto.SalaryMin;
        job.SalaryMax = dto.SalaryMax;
        job.JobType = dto.JobType;
        job.IsActive = dto.IsActive ?? throw new InvalidRequestException("IsActive is required.");

        await _jobRepository.UpdateAsync(job, Convert.FromBase64String(dto.Version), cancellationToken);
        await _cacheService.RenewVersionAsync(JobSearchCache.VersionKey, cancellationToken);

        return MapToDto(job);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var job = await _jobRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException($"Job with ID {id} was not found.");

        if (job.TenantId != _currentUserService.TenantId)
            throw new ForbiddenAccessException("You do not have permission to delete this job.");

        await _jobRepository.DeleteAsync(job, cancellationToken);
        await _cacheService.RenewVersionAsync(JobSearchCache.VersionKey, cancellationToken);
    }

    public async Task<PagedResult<JobDto>> GetByTenantAsync(
        bool? isActive,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationPolicy.EnsureValid(page, pageSize);

        var tenantId = _currentUserService.TenantId
            ?? throw new UnauthorizedAccessException("Employer tenant not found.");

        var jobs = await _jobRepository.GetByTenantAsync(
            tenantId, isActive, page, pageSize, cancellationToken);
        var total = await _jobRepository.CountByTenantAsync(
            tenantId, isActive, cancellationToken);

        return new PagedResult<JobDto>
        {
            Items = jobs.Select(MapToDto).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    private static JobDto MapToDto(Job job) => new()
    {
        Id = job.Id,
        TenantId = job.TenantId,
        Title = job.Title,
        CompanyName = job.Tenant.Name,
        Description = job.Description,
        Location = job.Location,
        SalaryMin = job.SalaryMin,
        SalaryMax = job.SalaryMax,
        JobType = job.JobType,
        IsActive = job.IsActive,
        CreatedAt = job.CreatedAt,
        Version = Convert.ToBase64String(job.RowVersion)
    };
}
