using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zelvo.Data;

namespace Zelvo.Notifications;

/// <summary>Registers notifications for the API and the worker.</summary>
public static class NotificationsServiceCollectionExtensions
{
    /// <summary>
    /// What both hosts need: installation options, the interceptor that queues notifications with
    /// each change and the sources of tickets, SLA alerts and knowledge, the composer, the processor
    /// and the SMTP sender. Needs <c>AddZelvoData</c>.
    /// </summary>
    public static IServiceCollection AddZelvoNotifications(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(_ => NotificationOptions.From(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IEmailSender, SmtpEmailSender>();
        services.TryAddScoped<NotificationComposer>();
        services.TryAddScoped<NotificationProcessor>();
        services.TryAddScoped<PendingNotifications>();
        // Task J2: web push.
        services.TryAddScoped<WebPush.WebPushKeys>();
        services.TryAddScoped<WebPush.PushProcessor>();
        services.TryAddSingleton<WebPush.IWebPushSender, WebPush.WebPushSender>();
        if (!services.Any(d => d.ImplementationType == typeof(NotificationInterceptor)))
        {
            services.AddZelvoSaveChangesInterceptor<NotificationInterceptor>();
            services.AddScoped<INotificationSource, IncidentNotificationSource>();
            services.AddScoped<INotificationSource, SlaNotificationSource>();
            services.AddScoped<INotificationSource, KnowledgeNotificationSource>();
            services.AddScoped<INotificationSource, CommentNotificationSource>();
            services.AddScoped<INotificationSource, VoiceNotificationSource>();
            services.AddScoped<INotificationSource, ProblemNotificationSource>();
            services.AddScoped<INotificationSource, ChangeNotificationSource>();
            services.AddScoped<INotificationSource, MeetingNotificationSource>();
            services.AddScoped<INotificationSource, RecordNotificationSource>();
            services.AddScoped<INotificationSource, SentimentNotificationSource>();
            services.AddScoped<INotificationSource, ApprovalNotificationSource>();
            services.AddScoped<INotificationSource, ServiceRequestNotificationSource>();
            services.AddScoped<INotificationSource, RequestTaskNotificationSource>();
            services.AddScoped<INotificationSource, PendingNotificationSource>();
        }

        return services;
    }

    /// <summary>The worker side: rendering and sending, removal of old notifications, and scheduled reports (task F2).</summary>
    public static IServiceCollection AddZelvoNotificationJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddZelvoNotifications(configuration);
        services.TryAddSingleton<NotificationDispatcher>();
        services.TryAddSingleton<NotificationPurge>();
        services.AddHostedService(sp => sp.GetRequiredService<NotificationDispatcher>());
        services.AddHostedService(sp => sp.GetRequiredService<NotificationPurge>());
        // Task F2: scheduled reports, printed with the PDF renderer of task F1.
        services.TryAddSingleton(_ => Zelvo.Tickets.Exports.PdfOptions.From(configuration));
        services.TryAddSingleton<Zelvo.Tickets.Exports.IPdfRenderer, Zelvo.Tickets.Exports.ChromiumPdfRenderer>();
        services.TryAddSingleton<ReportScheduleJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ReportScheduleJob>());
        // Task N4: messages to the status page's subscribers.
        services.TryAddSingleton<StatusDeliveryJob>();
        services.AddHostedService(sp => sp.GetRequiredService<StatusDeliveryJob>());
        return services;
    }
}
