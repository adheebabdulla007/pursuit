using System.Net.Mail;
using System.Net;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Pursuit.API.Configuration;

public static class StartupConfigurationValidator
{
    public static void Validate(IConfiguration configuration, bool isProduction)
    {
        var failures = new List<string>();

        var database = RequireConnectionString(configuration, "DefaultConnection", failures);
        var jwtSecret = Require(configuration, "JwtSettings:Secret", failures);
        Require(configuration, "JwtSettings:Issuer", failures);
        Require(configuration, "JwtSettings:Audience", failures);
        ValidateInteger(configuration, "JwtSettings:ExpiryInMinutes", 1, 15, failures);
        ValidateInteger(configuration, "JwtSettings:RefreshTokenExpiryInDays", 1, 30, failures);
        Require(configuration, "RedisSettings:ConnectionString", failures);
        Require(configuration, "RabbitMqSettings:Host", failures);
        ValidateInteger(configuration, "RabbitMqSettings:Port", 1, 65535, failures);
        var rabbitUsername = Require(configuration, "RabbitMqSettings:Username", failures);
        var rabbitPassword = Require(configuration, "RabbitMqSettings:Password", failures);
        var rabbitTlsSetting = configuration["RabbitMqSettings:UseTls"];
        var rabbitTlsEnabled = bool.TryParse(rabbitTlsSetting, out var parsedRabbitTls) && parsedRabbitTls;
        if (!string.IsNullOrWhiteSpace(rabbitTlsSetting) && !bool.TryParse(rabbitTlsSetting, out _))
            failures.Add("RabbitMqSettings:UseTls must be either true or false.");
        if (rabbitTlsEnabled)
            Require(configuration, "RabbitMqSettings:ServerName", failures);
        var blobConnection = Require(configuration, "AzureBlobSettings:ConnectionString", failures);
        Require(configuration, "AzureBlobSettings:ContainerName", failures);
        ValidateBlobPublicEndpoint(configuration, isProduction, failures);

        var smtpEnabledSetting = configuration["SmtpSettings:Enabled"];
        var smtpEnabled = bool.TryParse(smtpEnabledSetting, out var parsedSmtpEnabled) && parsedSmtpEnabled;
        if (!string.IsNullOrWhiteSpace(smtpEnabledSetting) && !bool.TryParse(smtpEnabledSetting, out _))
            failures.Add("SmtpSettings:Enabled must be either true or false.");
        if (smtpEnabled)
        {
            Require(configuration, "SmtpSettings:Host", failures);
            ValidateInteger(configuration, "SmtpSettings:Port", 1, 65535, failures);
            var smtpSecurity = Require(configuration, "SmtpSettings:Security", failures);
            Require(configuration, "SmtpSettings:Username", failures);
            Require(configuration, "SmtpSettings:Password", failures);
            var fromAddress = Require(configuration, "SmtpSettings:FromAddress", failures);
            if (smtpSecurity is not ("StartTls" or "SslOnConnect"))
                failures.Add("SmtpSettings:Security must be StartTls or SslOnConnect.");
            if (fromAddress is not null && (!MailAddress.TryCreate(fromAddress, out var parsedFrom)
                                             || !string.Equals(parsedFrom.Address, fromAddress, StringComparison.OrdinalIgnoreCase)))
                failures.Add("SmtpSettings:FromAddress must be a valid email address.");
        }

        if (jwtSecret is not null && Encoding.UTF8.GetByteCount(jwtSecret) < 32)
            failures.Add("JwtSettings:Secret must contain at least 32 bytes.");

        var bootstrapEnabled = ValidateBoolean(configuration, "AdminBootstrapSettings:Enabled", failures);
        if (bootstrapEnabled)
            ValidateAdministratorBootstrap(configuration, failures);

        ValidateDatabase(database, isProduction, failures);

        if (isProduction)
        {
            var trustedProxies = configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [];
            if (trustedProxies.Length == 0)
                failures.Add("Production requires at least one ReverseProxy:KnownProxies address for reliable login rate limiting.");
            foreach (var proxy in trustedProxies)
                if (!IPAddress.TryParse(proxy, out var address) || address.Equals(IPAddress.Any)
                    || address.Equals(IPAddress.IPv6Any))
                    failures.Add("ReverseProxy:KnownProxies must contain concrete IP addresses.");
            if (!smtpEnabled)
                failures.Add("Production SMTP delivery must be enabled.");
            if (!rabbitTlsEnabled)
                failures.Add("Production RabbitMQ must use TLS.");

            if (string.Equals(rabbitUsername, "guest", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rabbitPassword, "guest", StringComparison.Ordinal))
                failures.Add("Production RabbitMQ credentials must not use the guest account.");

            if (blobConnection?.Contains("UseDevelopmentStorage=true", StringComparison.OrdinalIgnoreCase) is true)
                failures.Add("Production Azure Blob storage must not use the development emulator.");
        }

        if (failures.Count != 0)
            throw new InvalidOperationException(
                "Invalid startup configuration:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    private static void ValidateBlobPublicEndpoint(
        IConfiguration configuration,
        bool isProduction,
        ICollection<string> failures)
    {
        var value = configuration["AzureBlobSettings:PublicEndpoint"];
        if (string.IsNullOrWhiteSpace(value))
            return;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint)
            || endpoint.Scheme is not ("http" or "https")
            || endpoint.PathAndQuery != "/")
        {
            failures.Add("AzureBlobSettings:PublicEndpoint must be an http or https origin without a path.");
            return;
        }

        if (isProduction && endpoint.Scheme != Uri.UriSchemeHttps)
            failures.Add("Production AzureBlobSettings:PublicEndpoint must use https.");
    }

    private static string? Require(
        IConfiguration configuration,
        string key,
        ICollection<string> failures)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            failures.Add($"{key} is required.");
            return null;
        }

        return value;
    }

    private static string? RequireConnectionString(
        IConfiguration configuration,
        string name,
        ICollection<string> failures)
    {
        var value = configuration.GetConnectionString(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            failures.Add($"ConnectionStrings:{name} is required.");
            return null;
        }

        return value;
    }

    private static void ValidateInteger(
        IConfiguration configuration,
        string key,
        int minimum,
        int maximum,
        ICollection<string> failures)
    {
        if (!int.TryParse(configuration[key], out var value) || value < minimum || value > maximum)
            failures.Add($"{key} must be between {minimum} and {maximum}.");
    }

    private static bool ValidateBoolean(
        IConfiguration configuration,
        string key,
        ICollection<string> failures)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            failures.Add($"{key} is required.");
            return false;
        }

        if (bool.TryParse(value, out var parsed))
            return parsed;

        failures.Add($"{key} must be either true or false.");
        return false;
    }

    private static void ValidateAdministratorBootstrap(
        IConfiguration configuration,
        ICollection<string> failures)
    {
        var email = Require(configuration, "AdminBootstrapSettings:Email", failures);
        var password = Require(configuration, "AdminBootstrapSettings:Password", failures);

        if (email is not null && (!MailAddress.TryCreate(email, out var address)
                                  || !string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase)))
            failures.Add("AdminBootstrapSettings:Email must be a valid email address.");

        if (password is not null
            && (password.Length < 12
                || !password.Any(char.IsUpper)
                || !password.Any(char.IsLower)
                || !password.Any(char.IsDigit)
                || password.All(char.IsLetterOrDigit)))
            failures.Add("AdminBootstrapSettings:Password must be at least 12 characters and include upper-case, lower-case, numeric, and non-alphanumeric characters.");
    }

    private static void ValidateDatabase(
        string? connectionString,
        bool isProduction,
        ICollection<string> failures)
    {
        if (connectionString is null)
            return;

        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            if (isProduction && builder.Encrypt == SqlConnectionEncryptOption.Optional)
                failures.Add("Production SQL Server configuration must encrypt the connection.");
            if (isProduction && builder.TrustServerCertificate)
                failures.Add("Production SQL Server configuration must validate the server certificate.");
        }
        catch (ArgumentException)
        {
            failures.Add("ConnectionStrings:DefaultConnection is not a valid SQL Server connection string.");
        }
    }
}
