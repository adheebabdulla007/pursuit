using Microsoft.Extensions.Logging;
using Pursuit.Application.DTOs;
using Pursuit.Application.Common;
using Pursuit.Application.Interfaces;
using Pursuit.Application.Messages;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Exceptions;

namespace Pursuit.Application.Services;

public class ApplicationService : IApplicationService
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly IJobRepository _jobRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IUserRepository _userRepository;
    private readonly ITenantRepository _tenantRepository;
    private readonly ILogger<ApplicationService> _logger;

    public ApplicationService(
        IApplicationRepository applicationRepository,
        IJobRepository jobRepository,
        ICurrentUserService currentUserService,
        IUserRepository userRepository,
        ITenantRepository tenantRepository,
        ILogger<ApplicationService> logger)
    {
        _applicationRepository = applicationRepository;
        _jobRepository = jobRepository;
        _currentUserService = currentUserService;
        _userRepository = userRepository;
        _tenantRepository = tenantRepository;
        _logger = logger;
    }

    public async Task EnsureCanApplyAsync(
        Guid jobId,
        CancellationToken cancellationToken = default)
    {
        await GetEligibleJobAsync(jobId, cancellationToken);
    }

    public async Task<ApplicationDto> ApplyAsync(
        CreateApplicationDto dto,
        CancellationToken cancellationToken = default)
    {
        var job = await GetEligibleJobAsync(dto.JobId, cancellationToken);
        var applicantId = _currentUserService.UserId;

        var application = new Domain.Entities.Application
        {
            Id = Guid.NewGuid(),
            JobId = dto.JobId,
            TenantId = job.TenantId,
            ApplicantId = applicantId,
            ResumeUrl = dto.ResumeUrl,
            Status = Domain.Enums.ApplicationStatus.Applied
        };

        var message = await BuildApplicationSubmittedAsync(application.Id, applicantId, job, cancellationToken);
        await _applicationRepository.AddWithSubmissionEventAsync(application, message, cancellationToken);

        return MapToDto(application, job, null);
    }

    private async Task<Job> GetEligibleJobAsync(
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var job = await _jobRepository.GetByIdAsync(jobId, cancellationToken)
            ?? throw new KeyNotFoundException($"Job with ID {jobId} was not found.");

        if (!job.IsActive || !await _jobRepository.IsTenantHiringAsync(job.TenantId, cancellationToken))
            throw new BusinessRuleException("This job is no longer accepting applications.");

        if (await _applicationRepository.ExistsAsync(
                jobId, _currentUserService.UserId, cancellationToken))
            throw new BusinessRuleException("You have already applied to this job.");

        return job;
    }

    private async Task<ApplicationSubmittedMessage> BuildApplicationSubmittedAsync(
        Guid applicationId,
        Guid applicantId,
        Job job,
        CancellationToken cancellationToken)
    {
        var applicant = await _userRepository.GetByIdAsync(applicantId, cancellationToken);
        var tenant = await _tenantRepository.GetByIdAsync(job.TenantId, cancellationToken);
        var employer = await _userRepository.GetEmployerByTenantIdAsync(job.TenantId, cancellationToken);

        if (applicant is null)
            _logger.LogWarning("Applicant {ApplicantId} not found when building ApplicationSubmittedMessage.", applicantId);

        if (tenant is null)
            _logger.LogWarning("Tenant {TenantId} not found when building ApplicationSubmittedMessage.", job.TenantId);

        if (employer is null)
            _logger.LogWarning("Employer for tenant {TenantId} not found when building ApplicationSubmittedMessage.", job.TenantId);

        var message = new ApplicationSubmittedMessage
        {
            EventId = Guid.NewGuid(),
            ApplicationId = applicationId,
            ApplicantName = applicant is not null ? $"{applicant.FirstName} {applicant.LastName}" : string.Empty,
            ApplicantEmail = applicant?.Email ?? string.Empty,
            JobTitle = job.Title,
            CompanyName = tenant?.Name ?? string.Empty,
            EmployerEmail = employer?.Email ?? string.Empty
        };

        return message;
    }

    public async Task<PagedResult<ApplicationDto>> GetMyApplicationsAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationPolicy.EnsureValid(page, pageSize);

        var applicantId = _currentUserService.UserId;
        var applications = await _applicationRepository.GetByApplicantAsync(
            applicantId, page, pageSize, cancellationToken);
        var total = await _applicationRepository.CountByApplicantAsync(applicantId, cancellationToken);

        return new PagedResult<ApplicationDto>
        {
            Items = applications.Select(a => MapToDto(a, a.Job, a.Applicant)).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<PagedResult<ApplicationDto>> GetByJobAsync(
        Guid jobId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationPolicy.EnsureValid(page, pageSize);

        var applications = await _applicationRepository.GetByJobAsync(
            jobId, page, pageSize, cancellationToken);
        var total = await _applicationRepository.CountByJobAsync(jobId, cancellationToken);

        return new PagedResult<ApplicationDto>
        {
            Items = applications.Select(a => MapToDto(a, a.Job, a.Applicant)).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<ApplicationDto> UpdateStatusAsync(
        Guid applicationId,
        UpdateApplicationStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithDetailsAsync(applicationId, cancellationToken)
            ?? throw new KeyNotFoundException($"Application with ID {applicationId} was not found.");

        application.Status = dto.Status;

        await _applicationRepository.UpdateAsync(application, cancellationToken);

        return MapToDto(application, application.Job, application.Applicant);
    }

    public async Task<ApplicationDto> GetByIdAsync(
    Guid applicationId,
    CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithDetailsAsync(applicationId, cancellationToken)
            ?? throw new KeyNotFoundException($"Application with ID {applicationId} was not found.");

        return MapToDto(application, application.Job, application.Applicant);
    }

    public async Task<string> GetResumeStorageUrlAsync(
        Guid applicationId,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithDetailsAsync(applicationId, cancellationToken)
            ?? throw new KeyNotFoundException($"Application with ID {applicationId} was not found.");

        return application.ResumeUrl;
    }

    private static ApplicationDto MapToDto(Domain.Entities.Application application, Job? job, User? applicant) => new()
    {
        Id = application.Id,
        JobId = application.JobId,
        JobTitle = job?.Title ?? string.Empty,
        CompanyName = job?.Tenant?.Name ?? string.Empty,
        ApplicantId = application.ApplicantId,
        ApplicantName = applicant is not null ? $"{applicant.FirstName} {applicant.LastName}" : string.Empty,
        Status = application.Status,
        CreatedAt = application.CreatedAt
    };
}
