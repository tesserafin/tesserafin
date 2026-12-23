namespace Tesserafin.Playback.Decision;

/// <summary>
/// How a subtitle is chosen when the request names no subtitle stream.
/// </summary>
/// <remarks>
/// Same member names and values as <c>Tesserafin.Data.Enums.SubtitlePlaybackMode</c>: this assembly
/// references no other. The engine applies each mode the way
/// <c>MediaStreamSelector.GetDefaultSubtitleStreamIndex</c> does.
/// </remarks>
public enum SubtitlePlaybackMode
{
    /// <summary>
    /// Load subtitles according to the external/default/forced flags on the stream itself.
    /// </summary>
    Default = 0,

    /// <summary>
    /// Always load a full (non-forced) subtitle of a preferred language if one exists, otherwise
    /// behave like <see cref="OnlyForced"/>.
    /// </summary>
    Always = 1,

    /// <summary>
    /// Only load subtitles flagged forced, in a preferred language or with an undefined language.
    /// </summary>
    OnlyForced = 2,

    /// <summary>
    /// Never auto-select a subtitle.
    /// </summary>
    None = 3,

    /// <summary>
    /// Only load subtitles when the selected audio track's language is not already one of the
    /// preferred subtitle languages; when it is, behave like <see cref="OnlyForced"/>.
    /// </summary>
    Smart = 4,
}
