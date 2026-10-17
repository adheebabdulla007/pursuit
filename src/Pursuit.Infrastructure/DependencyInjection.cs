using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Application.Interfaces;
using Pursuit.Infrastructure.Caching;
using Pursuit.Infrastructure.Identity;
using Pursuit.Infrastructure.Messaging;
using Pursuit.Infrastructure.Persistence;
using Pursuit.Infrastructure.Persistence.Repositories;
using Pursuit.Infrastructure.Services;
using Pursuit.Infrastructure.Storage;
using RabbitMQ.Client;
using StackExchange.Redis;

namespace Pursuit.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")));

        services.AddHttpContextAccessor();
        services.AddScoped<IDbContextScope, HttpDbContextScope>();

        services.AddScoped<IJobRepository, JobRepository>();
        services.AddScoped<IApplicationRepository, ApplicationRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();

        services.AddScoped<ITenantService, TenantService>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();

        services.AddScoped<IPasswordHasher, PasswordHasher>();
        services.AddScoped<ITokenService, TokenService>();

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ITenantRepository, TenantRepository>();

        var redisConnectionString = configuration["RedisSettings:ConnectionString"]!;

        var redisOptions = ConfigurationOptions.Parse(redisConnectionString);
        redisOptions.AbortOnConnectFail = false;

        services.AddSingleton<IConnectionMultiplexer>(sp =>
            ConnectionMultiplexer.Connect(redisOptions));

        services.AddSingleton<ICacheService, RedisCacheService>();

        services.AddSingleton<IConnectionFactory>(_ => new ConnectionFactory
        {
            HostName = configuration["RabbitMqSettings:Host"]!,
            Port = int.Parse(configuration["RabbitMqSettings:Port"]!),
            UserName = configuration["RabbitMqSettings:Username"]!,
            Password = configuration["RabbitMqSettings:Password"]!
        });
        services.AddSingleton<IRabbitMqConnectionProvider, RabbitMqConnectionProvider>();

        services.AddScoped<IMessagePublisher, RabbitMqPublisher>();
        services.AddScoped<OutboxStore>();
        services.AddSingleton(TimeProvider.System);
        services.AddHostedService<OutboxPublisher>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<ApplicationEmailDeliveryProcessor>();
        if (bool.TryParse(configuration["SmtpSettings:Enabled"], out var smtpEnabled) && smtpEnabled)
            services.AddHostedService<ApplicationSubmittedConsumer>();
        services.AddScoped<IBlobStorageService, AzureBlobStorageService>();

        return services;
    }
}
