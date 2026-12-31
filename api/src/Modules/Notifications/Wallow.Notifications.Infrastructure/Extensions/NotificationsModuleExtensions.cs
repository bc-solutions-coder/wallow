using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Polly;
using Polly.Retry;
using Polly.Timeout;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Application.Extensions;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Errors;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Notifications.Infrastructure.Modules;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence.Repositories;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Infrastructure.Core.Extensions;
using Wallow.Shared.Infrastructure.Core.Resilience;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Extensions;

public static partial class NotificationsModuleExtensions
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddErrorCatalog(typeof(NotificationsErrors));
        services.AddNotificationsApplication();
        services
            .AddNotificationsPersistence(configuration)
            .AddNotificationsServices(configuration);
        services.AddReadDbContext<NotificationsDbContext>(configuration);

        return services;
    }

    private static IServiceCollection AddNotificationsPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        int maxPoolSize = configuration.GetValue("Database:MaxPoolSize", 200);
        int minPoolSize = configuration.GetValue("Database:MinPoolSize", 10);

        string defaultConnectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddPooledDbContextFactory<NotificationsDbContext>((sp, options) =>
        {
            NpgsqlConnectionStringBuilder builder = new(defaultConnectionString)
            {
                MaxPoolSize = maxPoolSize,
                MinPoolSize = minPoolSize
            };
            options.UseNpgsql(builder.ConnectionString, npgsql =>
            {
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", NotificationsModule.Schema);
                npgsql.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(30),
                    errorCodesToAdd: null);
                npgsql.CommandTimeout(30);
            });
            options.ConfigureWarnings(w =>
                w.Ignore(RelationalEventId.PendingModelChangesWarning));
            options.AddInterceptors(sp.GetRequiredService<TenantSaveChangesInterceptor>());
        });

        services.AddTenantAwareScopedContext<NotificationsDbContext>();


        services.AddScoped<IEmailMessageRepository, EmailMessageRepository>();
        services.AddScoped<IEmailPreferenceRepository, EmailPreferenceRepository>();


        services.AddScoped<INotificationRepository, NotificationRepository>();


        services.AddScoped<ISmsMessageRepository, SmsMessageRepository>();


        services.AddScoped<IChannelPreferenceRepository, ChannelPreferenceRepository>();


        services.AddScoped<IDeviceRegistrationRepository, DeviceRegistrationRepository>();
        services.AddScoped<ITenantPushConfigurationRepository, TenantPushConfigurationRepository>();
        services.AddScoped<IPushMessageRepository, PushMessageRepository>();

        return services;
    }

    private static IServiceCollection AddNotificationsServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {

        services.AddResiliencePipeline("smtp", builder =>
        {
            builder
                .AddRetry(new RetryStrategyOptions
                {
                    MaxRetryAttempts = 3,
                    BackoffType = DelayBackoffType.Exponential,
                    Delay = TimeSpan.FromSeconds(2)
                })
                .AddTimeout(new TimeoutStrategyOptions
                {
                    Timeout = TimeSpan.FromSeconds(30)
                });
        });


        services.Configure<SmtpSettings>(configuration.GetSection("Smtp"));
        RegisterEmailProvider(services, configuration);
        services.AddScoped<IEmailService, EmailProviderAdapter>();
        services.AddScoped<IEmailTemplateService, SimpleEmailTemplateService>();


        services.AddScoped<INotificationService, SseNotificationService>();


        services.AddScoped<INotificationPreferenceChecker, NotificationPreferenceChecker>();


        services.AddScoped<RetryFailedEmailsJob>();
        services.Configure<ManagedEmailOptions>(configuration.GetSection("Notifications:ManagedEmail"));
        services.AddScoped<IManagedEmailQueue, ManagedEmailQueue>();
        services.AddScoped<EmailRoutes>();
        services.AddScoped<EmailEligibility>();
        services.AddScoped<EmailDispatcher>();
        services.AddScoped<AppriseEmailAdapter>();
        services.AddHostedService<EmailDispatchWorker>();
        services.AddHttpClient<AppriseClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                client.MaxResponseContentBufferSize = 16 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            })
            // Only the durable worker can retry a POST. Remove the defaults added by ServiceDefaults.
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear())
            .RemoveAllLoggers();


        services.Configure<TwilioSettings>(configuration.GetSection("TwilioSettings"));

        string? twilioAccountSid = configuration["TwilioSettings:AccountSid"];
        if (!string.IsNullOrEmpty(twilioAccountSid))
        {
            services.AddHttpClient<TwilioSmsProvider>()
                .AddWallowResilienceHandler("external-api");
            services.AddScoped<ISmsProvider, TwilioSmsProvider>();
        }
        else
        {
            services.AddScoped<ISmsProvider, NullSmsProvider>();
        }


        services.AddDataProtection();
        services.Configure<PushSettings>(configuration.GetSection("PushSettings"));
        services.AddSingleton<IPushCredentialEncryptor, PushCredentialEncryptor>();
        services.AddScoped<IPushProviderFactory, PushProviderFactory>();
        services.AddScoped<IWebPushConfiguration, WebPushConfiguration>();
        services.AddHttpClient("Push_WebPush").ConfigurePrimaryHttpMessageHandler(WebPushTransport.CreateHandler)
            .RemoveAllLoggers();

        return services;
    }

    private static void RegisterEmailProvider(IServiceCollection services, IConfiguration configuration)
    {
        string provider = configuration.GetValue<string>("Notifications:Email:Provider") ?? "Smtp";

        switch (provider)
        {
            case "Smtp":
                services.AddScoped<IEmailProvider, SmtpEmailProvider>();
                break;
            default:
                ILoggerFactory loggerFactory = services.BuildServiceProvider()
                    .GetService<ILoggerFactory>() ?? Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
                ILogger logger = loggerFactory.CreateLogger("Wallow.Notifications.EmailProvider");
                LogUnrecognizedEmailProvider(logger, provider);
                services.AddScoped<IEmailProvider, SmtpEmailProvider>();
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unrecognized email provider '{Provider}'. Defaulting to Smtp")]
    private static partial void LogUnrecognizedEmailProvider(ILogger logger, string provider);
}
