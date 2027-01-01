using Microsoft.EntityFrameworkCore;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.InApp.Entities;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Preferences.Entities;
using Wallow.Notifications.Infrastructure.Modules;
using Wallow.Shared.Infrastructure.Core.Persistence;

namespace Wallow.Notifications.Infrastructure.Persistence;

public sealed class NotificationsDbContext : TenantAwareDbContext<NotificationsDbContext>
{

    internal DbSet<PlatformEmail> PlatformEmails => Set<PlatformEmail>();
    public DbSet<EmailOperation> EmailOperations => Set<EmailOperation>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<EmailPreference> EmailPreferences => Set<EmailPreference>();


    public DbSet<WelcomeSms> WelcomeSms => Set<WelcomeSms>();
    internal DbSet<SmsBudget> SmsBudgets => Set<SmsBudget>();
    public DbSet<SmsMessage> SmsMessages => Set<SmsMessage>();
    public DbSet<SmsPreference> SmsPreferences => Set<SmsPreference>();


    public DbSet<Notification> Notifications => Set<Notification>();


    public DbSet<ChannelPreference> ChannelPreferences => Set<ChannelPreference>();


    public DbSet<DeviceRegistration> DeviceRegistrations => Set<DeviceRegistration>();
    public DbSet<TenantPushConfiguration> TenantPushConfigurations => Set<TenantPushConfiguration>();
    internal DbSet<PushOperation> PushOperations => Set<PushOperation>();
    internal DbSet<PushDelivery> PushDeliveries => Set<PushDelivery>();
    public DbSet<PushMessage> PushMessages => Set<PushMessage>();

    public NotificationsDbContext(DbContextOptions<NotificationsDbContext> options)
        : base(options)
    {
        ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(NotificationsModule.Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);

        ApplyTenantQueryFilters(modelBuilder);
    }
}
