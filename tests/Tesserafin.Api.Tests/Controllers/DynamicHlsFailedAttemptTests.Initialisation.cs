using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Tesserafin.Controller.MediaEncoding;
using Xunit;

namespace Tesserafin.Api.Tests.Controllers;

/// <summary>
/// The initialisation segment of a playback that does not start at the beginning. A player asks for it
/// and for the segment it starts from at the same time, and either request can come first.
/// </summary>
/// <remarks>
/// ffmpeg creates the file of the initialisation segment as it starts, and leaves it empty until it has
/// its first segment: here the test writes both moments.
/// </remarks>
public sealed partial class DynamicHlsFailedAttemptTests
{
    [Fact]
    public async Task InitialisationSegmentAskedForFirst_ThenTheSegmentThePlaybackStartsFrom_BothAreServed()
    {
        Configure(hardware: true);
        var next = NextStart();
        var initialisation = Request(Init);
        var atTheBeginning = await next.WaitAsync(Patience, TestContext.Current.CancellationToken);
        atTheBeginning.Write(Init, string.Empty);

        next = NextStart();
        var segment = Request(40);
        var atTheSegment = await next.WaitAsync(Patience, TestContext.Current.CancellationToken);
        await atTheBeginning.Ended.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.False(initialisation.IsCompleted, "the request for the initialisation segment did not wait for the attempt that replaced its own");

        atTheSegment.Write(Init, "init");
        atTheSegment.Write(40, "segment 40");
        atTheSegment.Write(41, "segment 41");

        Assert.Equal(new Response(StatusCodes.Status200OK, null, "init"), await Settled(initialisation));
        Assert.Equal(new Response(StatusCodes.Status200OK, null, "segment 40"), await Settled(segment));
        Assert.Same(atTheSegment.Job, _manager!.GetTranscodingJob(atTheSegment.Job.Path!, TranscodingJobType.Hls));
        Assert.Equal(2, _starts.Count);
    }

    [Fact]
    public async Task InitialisationSegmentAskedForSecond_IsNotServedWhileItIsEmpty()
    {
        Configure(hardware: true);
        var next = NextStart();
        var segment = Request(40);
        var attempt = await next.WaitAsync(Patience, TestContext.Current.CancellationToken);
        attempt.Write(Init, string.Empty);

        // The request has looked at the empty file, and goes on to wait for its turn.
        var beforeLock = new Gate("the lock");
        _lockGate = beforeLock;
        var initialisation = Request(Init);
        await beforeLock.Reached;
        beforeLock.Open();

        attempt.Write(Init, "init");
        attempt.Write(40, "segment 40");
        attempt.Write(41, "segment 41");

        Assert.Equal(new Response(StatusCodes.Status200OK, null, "init"), await Settled(initialisation));
        Assert.Equal(new Response(StatusCodes.Status200OK, null, "segment 40"), await Settled(segment));
        Assert.Single(_starts);
    }

    [Fact]
    public async Task InitialisationSegment_IsServedAsSoonAsItIsWritten()
    {
        Configure(hardware: true);
        var next = NextStart();
        var initialisation = Request(Init);
        var attempt = await next.WaitAsync(Patience, TestContext.Current.CancellationToken);

        attempt.Write(Init, string.Empty);
        attempt.Write(Init, "init");

        Assert.Equal(new Response(StatusCodes.Status200OK, null, "init"), await Settled(initialisation));
        Assert.Single(_starts);
    }

    [Fact]
    public async Task InitialisationSegmentOfAPlaybackThatEnds_StartsNothing()
    {
        Configure(hardware: true);
        var next = NextStart();
        var initialisation = Request(Init);
        var attempt = await next.WaitAsync(Patience, TestContext.Current.CancellationToken);
        attempt.Write(Init, string.Empty);

        await Release(deleteFiles: true);

        await Assert.ThrowsAnyAsync<System.OperationCanceledException>(() => Settled(initialisation));
        Assert.Single(_starts);
    }
}
