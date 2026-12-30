using System;
using System.Linq;
using Microsoft.Extensions.Logging;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Tesserafin.Playback.Decision;
using Tesserafin.Playback.Engine;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// Plans every playback session: a library video or audio track, a Live TV channel or a recording. The
/// engine decides from what the client declared. Its decision becomes the plan of the session only when this
/// server executes it: a direct play of a local file, or what <see cref="ExecutablePlan"/> describes.
/// </summary>
public sealed class PlaybackSessionPlanner : IPlaybackSessionPlanner
{
    private readonly IPlaybackEngine _engine;
    private readonly ILogger<PlaybackSessionPlanner> _logger;
    private readonly Func<bool> _canTonemap;
    private readonly Func<IsoType, bool> _canReadDiscImage;
    private readonly Func<string, string?, bool> _encodesOnCard;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaybackSessionPlanner"/> class.
    /// </summary>
    /// <param name="engine">The decision engine.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="canTonemap">Whether this server tone-maps HDR to SDR, in software or with its hardware.</param>
    /// <param name="canReadDiscImage">Whether this server's FFmpeg opens a disc image of the given kind.</param>
    /// <param name="encodesOnCard">Whether the graphics card encodes to the given codec, for the given media source.</param>
    public PlaybackSessionPlanner(
        IPlaybackEngine engine,
        ILogger<PlaybackSessionPlanner> logger,
        Func<bool> canTonemap,
        Func<IsoType, bool> canReadDiscImage,
        Func<string, string?, bool> encodesOnCard)
    {
        _engine = engine;
        _logger = logger;
        _canTonemap = canTonemap;
        _canReadDiscImage = canReadDiscImage;
        _encodesOnCard = encodesOnCard;
    }

    /// <inheritdoc/>
    public PlaybackPlan? Plan(PlaybackSessionRequest request, out PlaybackSessionRefusal refusal)
    {
        ArgumentNullException.ThrowIfNull(request);

        var plan = PlanBestSource(request, out refusal);
        if (plan is null)
        {
            _logger.LogInformation("Playback for item {ItemId} refused: {Refusal}.", request.ItemId, refusal);
            return null;
        }

        refusal = PlaybackSessionRefusal.None;
        _logger.LogInformation(
            "Playback for item {ItemId} planned ({Method}, source {MediaSourceId}, {Protocol} {Container}).",
            request.ItemId,
            plan.Execution.Method,
            plan.Execution.SourceId,
            plan.Execution.Protocol,
            plan.Execution.Container);
        return plan;
    }

    /// <summary>
    /// The first source that plays as it is, else the first that is remuxed, else the first that is
    /// transcoded. A source that cannot be played says why, and leaves the others their chance.
    /// </summary>
    private PlaybackPlan? PlanBestSource(PlaybackSessionRequest request, out PlaybackSessionRefusal refusal)
    {
        var sources = request.MediaSources
            .Where(source => string.IsNullOrEmpty(request.MediaSourceId) || string.Equals(source.Id, request.MediaSourceId, StringComparison.Ordinal))
            .ToList();
        refusal = sources.Count == 0 ? PlaybackSessionRefusal.NoSource : PlaybackSessionRefusal.None;

        PlaybackPlan? remux = null;
        PlaybackPlan? transcode = null;
        foreach (var source in sources)
        {
            var plan = PlanSource(request, source, ref refusal);
            switch (plan?.Execution.Method)
            {
                case PlaybackMethod.DirectPlay:
                    return plan;
                case PlaybackMethod.Remux:
                    remux ??= plan;
                    break;
                case PlaybackMethod.Transcode:
                    transcode ??= plan;
                    break;
            }
        }

        return remux ?? transcode;
    }

    /// <summary>
    /// Plans one source. When the engine picks an output this server does not produce, it is asked again
    /// without it: the client may accept another one.
    /// </summary>
    private PlaybackPlan? PlanSource(PlaybackSessionRequest request, MediaSourceInfo source, ref PlaybackSessionRefusal refusal)
    {
        if (!IsReadable(source, request.LiveStreamId, ref refusal))
        {
            return null;
        }

        // A disc is always encoded by the processor (VideoEncoderSelection).
        bool EncodesOnCard(string codec) => source.VideoType is null or VideoType.VideoFile && _encodesOnCard(codec, source.Id);

        var capabilities = request.Capabilities.WithExecutableTargetsFirst(EncodesOnCard);
        var plan = Decide(request, source, capabilities);

        // Sound that loses channels in AAC keeps them in a codec that the amplifier of the client takes.
        if (plan is not null
            && capabilities.WithMoreChannels(plan.Execution) is { } forAnAmplifier
            && Decide(request, source, forAnAmplifier) is { } surround
            && surround.Execution.AudioChannels > plan.Execution.AudioChannels)
        {
            capabilities = forAnAmplifier;
            plan = surround;
        }

        if (plan is not null && ExecutablePlan.WritesSubtitleIntoOutput(plan.Execution))
        {
            capabilities = capabilities.WithoutSubtitleInOutput();
            plan = Decide(request, source, capabilities);
            if (plan is null)
            {
                refusal = PlaybackSessionRefusal.SubtitleDeliveryNotExecuted;
            }
        }

        if (plan is not null && ExecutablePlan.EncodesToHdr(plan.Execution))
        {
            var sdrOnly = capabilities.WithSdrOnly(plan.Execution.VideoCodec);
            plan = sdrOnly is null ? null : Decide(request, source, sdrOnly);
            if (plan is null || ExecutablePlan.EncodesToHdr(plan.Execution))
            {
                refusal = PlaybackSessionRefusal.HdrOutputNotExecuted;
                return null;
            }
        }

        if (plan is null || plan.Execution.Method == PlaybackMethod.DirectPlay)
        {
            return plan;
        }

        var tooSlow = ExecutablePlan.IsForTheCard(plan.Execution) && !EncodesOnCard(plan.Execution.VideoCodec!);
        if (tooSlow || !ExecutablePlan.IsSessionOutput(plan.Execution))
        {
            if (tooSlow || ExecutablePlan.EncodesToAnotherCodec(plan.Execution))
            {
                refusal = PlaybackSessionRefusal.TranscodeTargetNotExecuted;
            }

            return null;
        }

        if (ExecutablePlan.IsToneMappingToSdr(plan.Execution) && !_canTonemap())
        {
            refusal = PlaybackSessionRefusal.ToneMappingUnavailable;
            return null;
        }

        return plan;
    }

    /// <summary>
    /// A live session reads the stream it holds, and nothing else. Any other reads a file, a disc or a
    /// remote file whose duration is known.
    /// </summary>
    private bool IsReadable(MediaSourceInfo source, string? liveStreamId, ref PlaybackSessionRefusal refusal)
    {
        if (!string.IsNullOrEmpty(liveStreamId))
        {
            var held = SessionSource.IsHeldLiveStream(source, liveStreamId);
            refusal = held ? refusal : PlaybackSessionRefusal.NotTheHeldLiveStream;
            return held;
        }

        if (SessionSource.IsLocalFile(source)
            || SessionSource.IsLocalDisc(source)
            || SessionSource.IsSeekableRemote(source)
            || (SessionSource.IsLocalDiscImage(source) && _canReadDiscImage(source.IsoType!.Value)))
        {
            return true;
        }

        if (source.Protocol != MediaProtocol.File || source.VideoType == VideoType.Iso || source.IsoType is not null)
        {
            refusal = PlaybackSessionRefusal.NoSessionProvider;
        }

        return false;
    }

    private PlaybackPlan? Decide(PlaybackSessionRequest request, MediaSourceInfo source, ClientCapabilities capabilities)
    {
        var constraints = WithUserDefaults(request.Constraints, source);
        var decision = _engine.Decide(
            new PlaybackRequestContext(Guid.NewGuid(), request.ItemId, request.MediaSourceId, request.UserId, request.Kind, DateTimeOffset.UtcNow, PlaybackEngine.EngineVersion),
            capabilities,
            [source.ToSnapshot()],
            SessionSource.IsLocalFile(source) ? constraints : constraints with { AllowDirectPlay = false });
        return PlaybackExecutionPlan.From(decision) is { } execution ? new PlaybackPlan(decision, execution) : null;
    }

    /// <summary>
    /// Fills what the client left open with the user's own preferences, as <c>MediaSourceManager</c>
    /// resolved them onto the source.
    /// </summary>
    /// <param name="declared">The constraints the client declared.</param>
    /// <param name="source">The source the user's defaults were resolved onto.</param>
    /// <returns>The constraints the engine decides with.</returns>
    internal static PlaybackConstraints WithUserDefaults(PlaybackConstraints declared, MediaSourceInfo source)
        => declared with
        {
            PreferredAudioStreamIndex = declared.PreferredAudioStreamIndex ?? source.DefaultAudioStreamIndex,
            // No default on the source means "no subtitle", which the engine spells -1. With null it
            // would apply the subtitle mode the client declared.
            PreferredSubtitleStreamIndex = declared.PreferredSubtitleStreamIndex ?? source.DefaultSubtitleStreamIndex ?? -1,
        };
}
