using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Controller.Events;
using Tesserafin.Controller.Events.Authentication;
using Tesserafin.Controller.Events.Session;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Lyrics;
using Tesserafin.Controller.Subtitles;
using Tesserafin.Controller.Webhooks;
using Tesserafin.Data.Events.System;
using Tesserafin.Data.Events.Users;
using Tesserafin.Model.Tasks;
using Tesserafin.Server.Implementations.Events.Consumers.Library;
using Tesserafin.Server.Implementations.Events.Consumers.Security;
using Tesserafin.Server.Implementations.Events.Consumers.Session;
using Tesserafin.Server.Implementations.Events.Consumers.System;
using Tesserafin.Server.Implementations.Events.Consumers.Users;
using Tesserafin.Server.Implementations.Webhooks;

namespace Tesserafin.Server.Implementations.Events
{
    /// <summary>
    /// A class containing extensions to <see cref="IServiceCollection"/> for eventing.
    /// </summary>
    public static class EventingServiceCollectionExtensions
    {
        /// <summary>
        /// Adds the event services to the service collection.
        /// </summary>
        /// <param name="collection">The service collection.</param>
        public static void AddEventServices(this IServiceCollection collection)
        {
            // Library consumers
            collection.AddScoped<IEventConsumer<LyricDownloadFailureEventArgs>, LyricDownloadFailureLogger>();
            collection.AddScoped<IEventConsumer<SubtitleDownloadFailureEventArgs>, SubtitleDownloadFailureLogger>();

            // Security consumers
            collection.AddScoped<IEventConsumer<AuthenticationRequestEventArgs>, AuthenticationFailedLogger>();
            collection.AddScoped<IEventConsumer<AuthenticationResultEventArgs>, AuthenticationSucceededLogger>();

            // Session consumers
            collection.AddScoped<IEventConsumer<PlaybackStartEventArgs>, PlaybackStartLogger>();
            collection.AddScoped<IEventConsumer<PlaybackStopEventArgs>, PlaybackStopLogger>();
            collection.AddScoped<IEventConsumer<SessionEndedEventArgs>, SessionEndedLogger>();
            collection.AddScoped<IEventConsumer<SessionStartedEventArgs>, SessionStartedLogger>();

            // System consumers
            collection.AddScoped<IEventConsumer<PendingRestartEventArgs>, PendingRestartNotifier>();
            collection.AddScoped<IEventConsumer<TaskCompletionEventArgs>, TaskCompletedLogger>();
            collection.AddScoped<IEventConsumer<TaskCompletionEventArgs>, TaskCompletedNotifier>();

            // Other applications
            collection.AddSingleton<IWebhookManager, WebhookManager>();
            collection.AddSingleton<WebhookPlaybackEvents>();
            collection.AddSingleton<IEventConsumer<PlaybackStartEventArgs>>(provider => provider.GetRequiredService<WebhookPlaybackEvents>());
            collection.AddSingleton<IEventConsumer<PlaybackProgressEventArgs>>(provider => provider.GetRequiredService<WebhookPlaybackEvents>());
            collection.AddSingleton<IEventConsumer<PlaybackStopEventArgs>>(provider => provider.GetRequiredService<WebhookPlaybackEvents>());
            collection.AddSingleton<IEventConsumer<SessionEndedEventArgs>>(provider => provider.GetRequiredService<WebhookPlaybackEvents>());
            collection.AddHostedService<WebhookLibraryEvents>();

            // Update consumers

            // User consumers
            collection.AddScoped<IEventConsumer<UserCreatedEventArgs>, UserCreatedLogger>();
            collection.AddScoped<IEventConsumer<UserDeletedEventArgs>, UserDeletedLogger>();
            collection.AddScoped<IEventConsumer<UserDeletedEventArgs>, UserDeletedNotifier>();
            collection.AddScoped<IEventConsumer<UserLockedOutEventArgs>, UserLockedOutLogger>();
            collection.AddScoped<IEventConsumer<UserPasswordChangedEventArgs>, UserPasswordChangedLogger>();
            collection.AddScoped<IEventConsumer<UserUpdatedEventArgs>, UserUpdatedNotifier>();
        }
    }
}
