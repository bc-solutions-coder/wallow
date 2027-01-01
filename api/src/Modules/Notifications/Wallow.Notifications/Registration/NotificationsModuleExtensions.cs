using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Polly;
using Polly.Timeout;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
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
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Extensions;

public static class NotificationsModuleExtensions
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

        if (configuration["Notifications:Mode"] is not null)
        {
            // A settings-file reload cannot modify an enrolled sender or undo a send pause.
            configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(configuration.GetSection("Notifications").AsEnumerable())
                .AddInMemoryCollection(configuration.GetSection("Smtp").AsEnumerable())
                .AddInMemoryCollection(configuration.GetSection("TwilioSettings").AsEnumerable())
                .AddInMemoryCollection(configuration.GetSection("PushSettings").AsEnumerable()).Build();
        }
        services.AddResiliencePipeline("smtp", builder =>
        {
            // SMTP cannot distinguish a lost final acknowledgement from non-delivery.
            builder.AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromSeconds(30)
            });
        });


        services.Configure<SmtpSettings>(configuration.GetSection("Smtp"));
        RegisterEmailProvider(services, configuration);
        // Previously recorded retry jobs must keep their original transport.
        services.AddKeyedScoped<IEmailService, EmailProviderAdapter>("legacy-smtp");
        if (configuration.GetValue<bool>("Notifications:ManagedEmail:SharedEnabled"))
        {
            services.AddScoped<IEmailService, AppriseSharedEmailService>();
        }
        else
        {
            services.AddScoped<IEmailService, EmailProviderAdapter>();
        }
        services.AddScoped<IEmailTemplateService, SimpleEmailTemplateService>();


        services.AddScoped<INotificationService, SseNotificationService>();


        services.AddScoped<INotificationPreferenceChecker, NotificationPreferenceChecker>();


        services.AddScoped<RetryFailedEmailsJob>();
        services.Configure<ManagedEmailOptions>(configuration.GetSection("Notifications:ManagedEmail"));
        services.AddScoped<IManagedEmailQueue, ManagedEmailQueue>();
        services.AddScoped<EmailRoutes>();
        services.AddScoped<EmailEligibility>();
        services.AddScoped<EmailDispatcher>();
        services.AddScoped<IIdentityMailDelivery, IdentityMailDelivery>();
        services.AddScoped<IdentityMailRenderer>();
        services.AddScoped<IdentityMailSource>();
        services.AddScoped<PlatformEmailDelivery>();
        services.AddScoped<AppriseEmailAdapter>();
        services.AddHostedService<EmailDispatchWorker>();
        services.AddHostedService<NotificationRetentionWorker>();
        services.AddHostedService<NotificationHealthWorker>();
        services.AddSingleton<NotificationBacklog>();
        services.AddHttpClient<AppriseClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(90);
                client.MaxResponseContentBufferSize = 16 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ActivityHeadersPropagator = null,
                RequestHeaderEncodingSelector = static (name, _) => name.Equals("X-Apprise-Title", StringComparison.OrdinalIgnoreCase) ? System.Text.Encoding.UTF8 : null,
                UseCookies = false,
                UseProxy = false
            })
            // Only the durable worker can retry a POST. Remove the defaults added by ServiceDefaults.
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear())
            .RemoveAllLoggers();


        services.Configure<ManagedSmsOptions>(configuration.GetSection("Notifications:ManagedSms"));
        services.AddScoped<IWelcomeSmsQueue, WelcomeSmsQueue>();
        services.AddScoped<WelcomeSmsPolicy>();
        services.AddScoped<AppriseSmsAdapter>();
        services.AddScoped<SmsDispatcher>();
        services.AddHostedService<SmsDispatchWorker>();

        services.Configure<TwilioSettings>(configuration.GetSection("TwilioSettings"));

        string? twilioAccountSid = configuration["TwilioSettings:AccountSid"];
        if (!NotificationDeployment.CanSendDirect(configuration))
        {
            services.AddScoped<ISmsProvider, DisabledTransport>();
        }
        else if (!string.IsNullOrEmpty(twilioAccountSid))
        {
            services.AddHttpClient<TwilioSmsProvider>()
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    UseProxy = false,
                    ActivityHeadersPropagator = null
                })
                .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear())
                .RemoveAllLoggers();
            services.AddScoped<ISmsProvider>(sp => sp.GetRequiredService<TwilioSmsProvider>());
        }
        else if (configuration["Notifications:Mode"] is not null)
        {
            services.AddScoped<ISmsProvider, DisabledTransport>();
        }
        else
        {
            services.AddScoped<ISmsProvider, NullSmsProvider>();
        }


        services.AddDataProtection();
        services.Configure<PushSettings>(configuration.GetSection("PushSettings"));
        services.Configure<ManagedPushOptions>(configuration.GetSection("Notifications:ManagedPush"));
        services.AddScoped<IManagedPushQueue, ManagedPushQueue>();
        services.AddScoped<IPushProfileCatalog, PushProfileCatalog>();
        services.AddScoped<PushProfileCatalog>();
        services.AddScoped<PushPolicy>();
        services.AddScoped<ApprisePushAdapter>();
        services.AddScoped<PushDispatcher>();
        services.AddHostedService<PushDispatchWorker>();
        services.AddSingleton<IPushCredentialEncryptor, PushCredentialEncryptor>();
        if (NotificationDeployment.CanSendDirect(configuration))
        {
            services.AddScoped<IPushProviderFactory, PushProviderFactory>();
        }
        else
        {
            services.AddScoped<IPushProviderFactory, DisabledTransport>();
        }
        services.AddScoped<IWebPushConfiguration, WebPushConfiguration>();
        services.AddHttpClient("Push_Fcm", ConfigurePushClient)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                ActivityHeadersPropagator = null
            })
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear())
            .RemoveAllLoggers();
        services.AddHttpClient("Push_Apns", ConfigurePushClient)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                ActivityHeadersPropagator = null,
                PooledConnectionLifetime = TimeSpan.Zero
            })
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear())
            .RemoveAllLoggers();
        services.AddHttpClient("Push_WebPush", ConfigurePushClient).ConfigurePrimaryHttpMessageHandler(WebPushTransport.CreateHandler)
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear())
            .RemoveAllLoggers();

        return services;
    }

    private static void RegisterEmailProvider(IServiceCollection services, IConfiguration configuration)
    {
        string provider = configuration.GetValue<string>("Notifications:Email:Provider") ?? "Smtp";

        if (!string.Equals(provider, "Smtp", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Only SMTP is available through Notifications:Email:Provider. Configure Apprise through Notifications:ManagedEmail.");
        }
        if (NotificationDeployment.CanSendDirect(configuration))
        {
            services.AddScoped<IEmailProvider, SmtpEmailProvider>();
        }
        else
        {
            services.AddScoped<IEmailProvider, DisabledTransport>();
        }
    }
    private static void ConfigurePushClient(HttpClient client)
    {
        client.Timeout = TimeSpan.FromSeconds(10);
        client.MaxResponseContentBufferSize = 16 * 1024;
    }
}
