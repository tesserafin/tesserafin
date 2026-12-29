using Tesserafin.Controller.MediaEncoding;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public sealed class TranscodingSegmentCleanerTests
{
    [Theory]
    [InlineData(null, 6, false)]
    [InlineData(120, 6, false)] // twelve minutes: everything is kept
    [InlineData(121, 6, false)]
    [InlineData(122, 6, true)]
    [InlineData(500, 0, false)]
    public void WhatTheViewerMayGoBackToStays(int? downloaded, int segmentLength, bool deletes)
    {
        var last = TranscodingSegmentCleaner.LastToDelete(downloaded, segmentLength);

        Assert.Equal(deletes, last > 0);
        Assert.True(last < (downloaded ?? 0));
    }

    [Fact]
    public void ASegmentThatWasNotSentIsNeverDeleted()
        => Assert.Equal(379, TranscodingSegmentCleaner.LastToDelete(500, 6));
}
