#pragma warning disable CS1591

namespace Tesserafin.Model.Notifications
{
    public enum NotificationType
    {
        ApplicationUpdateAvailable,
        ApplicationUpdateInstalled,
        AudioPlayback,
        VideoPlayback,
        AudioPlaybackStopped,
        VideoPlaybackStopped,
        NewLibraryContent,
        ServerRestartRequired,
        TaskFailed,
        UserLockedOut
    }
}
