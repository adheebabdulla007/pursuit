using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Pursuit.Application.Interfaces;

namespace Pursuit.Infrastructure.Storage;

public class AzureBlobStorageService : IBlobStorageService
{
    private readonly string _connectionString;
    private readonly string _containerName;
    private readonly Uri? _publicEndpoint;
    private readonly ILogger<AzureBlobStorageService> _logger;
    private static readonly BlobClientOptions _clientOptions = new(BlobClientOptions.ServiceVersion.V2024_08_04);

    public AzureBlobStorageService(IConfiguration configuration, ILogger<AzureBlobStorageService> logger)
    {
        _connectionString = configuration["AzureBlobSettings:ConnectionString"]!;
        _containerName = configuration["AzureBlobSettings:ContainerName"]!;
        _publicEndpoint = configuration["AzureBlobSettings:PublicEndpoint"] is { Length: > 0 } endpoint
            ? new Uri(endpoint)
            : null;
        _logger = logger;
    }

    public async Task<string> UploadAsync(Stream fileStream, string fileName, string contentType, CancellationToken cancellationToken = default)
    {
        var containerClient = new BlobServiceClient(_connectionString, _clientOptions)
            .GetBlobContainerClient(_containerName);

        await containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        var extension = Path.GetExtension(fileName);
        var blobName = $"{Guid.NewGuid()}{extension}";

        var blobClient = containerClient.GetBlobClient(blobName);

        await blobClient.UploadAsync(fileStream, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType }
        }, cancellationToken);

        _logger.LogInformation("Uploaded blob {BlobName} to container {Container}", blobName, _containerName);

        return blobClient.Uri.ToString();
    }

    public Task<string> GetDownloadUrlAsync(string blobUrl, TimeSpan expiry, CancellationToken cancellationToken = default)
    {
        var blobName = new Uri(blobUrl).Segments.Last();
        var blobClient = new BlobServiceClient(_connectionString, _clientOptions)
            .GetBlobContainerClient(_containerName)
            .GetBlobClient(blobName);

        var sasUri = blobClient.GenerateSasUri(
            new BlobSasBuilder(BlobSasPermissions.Read, DateTimeOffset.UtcNow.Add(expiry))
            {
                BlobContainerName = _containerName,
                BlobName = blobName,
                Resource = "b",
                // Uploaded files are untrusted, so the browser must save them rather than render them.
                ContentDisposition = $"attachment; filename=\"resume{Path.GetExtension(blobName)}\""
            });

        _logger.LogInformation("Generated SAS URL for blob {BlobName} expiring in {Expiry}", blobName, expiry);
        return Task.FromResult(ToPublicUrl(sasUri));
    }

    private string ToPublicUrl(Uri sasUri)
    {
        if (_publicEndpoint is null)
            return sasUri.AbsoluteUri;

        // The SAS signature covers the account, container, and blob but not the host, so the host can change.
        return new UriBuilder(sasUri)
        {
            Scheme = _publicEndpoint.Scheme,
            Host = _publicEndpoint.Host,
            Port = _publicEndpoint.Port
        }.Uri.AbsoluteUri;
    }

    public async Task DeleteAsync(string blobUrl, CancellationToken cancellationToken = default)
    {
        var blobName = new Uri(blobUrl).Segments.Last();
        await new BlobServiceClient(_connectionString, _clientOptions)
            .GetBlobContainerClient(_containerName)
            .GetBlobClient(blobName)
            .DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }
}
