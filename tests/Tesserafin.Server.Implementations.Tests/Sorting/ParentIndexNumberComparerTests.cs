using System;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Server.Core.Sorting;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Sorting;

public class ParentIndexNumberComparerTests
{
    private readonly ParentIndexNumberComparer _cmp = new ParentIndexNumberComparer();

    public static TheoryData<BaseItem?, BaseItem?> Compare_GivenNull_ThrowsArgumentNullException_TestData()
        => new()
        {
            { null, new Audio() },
            { new Audio(), null }
        };

    [Theory]
    [MemberData(nameof(Compare_GivenNull_ThrowsArgumentNullException_TestData))]
    public void Compare_GivenNull_ThrowsArgumentNullException(BaseItem? x, BaseItem? y)
    {
        Assert.Throws<ArgumentNullException>(() => _cmp.Compare(x, y));
    }

    [Theory]
    [InlineData(null, null, 0)]
    [InlineData(0, null, 1)]
    [InlineData(null, 0, -1)]
    [InlineData(1, 1, 0)]
    [InlineData(0, 1, -1)]
    [InlineData(1, 0, 1)]
    public void Compare_ValidIndices_SortsExpected(int? parentIndex1, int? parentIndex2, int expected)
    {
        BaseItem x = new Audio
        {
            ParentIndexNumber = parentIndex1
        };
        BaseItem y = new Audio
        {
            ParentIndexNumber = parentIndex2
        };

        Assert.Equal(expected, _cmp.Compare(x, y));
        Assert.Equal(-expected, _cmp.Compare(y, x));
    }
}
