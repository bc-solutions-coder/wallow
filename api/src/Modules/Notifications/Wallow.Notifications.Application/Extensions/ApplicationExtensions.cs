using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Notifications.Application.EventHandlers;

namespace Wallow.Notifications.Application.Extensions;

public static class ApplicationExtensions
{
    public static IServiceCollection AddNotificationsApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(ApplicationExtensions).Assembly);
        services.AddScoped<InquiryStatusAudience>();
        services.AddScoped<IEmailDeliveryService, EmailDeliveryService>();
        services.AddScoped<IInAppNotificationService, InAppNotificationService>();
        services.AddScoped<ISmsDeliveryService, SmsDeliveryService>();
        return services;
    }
}
