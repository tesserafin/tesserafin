using System;
using Moq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Globalization;
using Xunit;

namespace Tesserafin.Controller.Tests.Library;

/// <summary>
/// Rating scores come from the localization the caller passes; the entities no longer score ratings.
/// </summary>
public sealed class ItemParentalRatingTests
{
    [Fact]
    public void ApplyInherited_StoresTheScoreOfTheOfficialRating()
    {
        var movie = new Movie { OfficialRating = "R" };
        var localization = Mock.Of<ILocalizationManager>(l => l.GetRatingScore("R", "US") == new ParentalRatingScore(17, 2));

        Assert.True(ItemParentalRating.ApplyInherited(movie, localization).HasFlag(ItemUpdateType.MetadataImport));
        Assert.Equal(17, movie.InheritedParentalRatingValue);
        Assert.Equal(2, movie.InheritedParentalRatingSubValue);
        Assert.Equal(ItemUpdateType.None, ItemParentalRating.ApplyInherited(movie, localization));
    }

    [Fact]
    public void ApplyInherited_PrefersTheCustomRating()
    {
        var movie = new Movie { OfficialRating = "R", CustomRating = "PG" };
        var localization = new Mock<ILocalizationManager>();
        localization.Setup(l => l.GetRatingScore("PG", "US")).Returns(new ParentalRatingScore(10, null));

        ItemParentalRating.ApplyInherited(movie, localization.Object);

        Assert.Equal(10, movie.InheritedParentalRatingValue);
        localization.Verify(l => l.GetRatingScore("R", It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("UNKNOWN")]
    public void ApplyInherited_ClearsTheStoredScore_WhenNoRatingScores(string? rating)
    {
        var movie = new Movie { OfficialRating = rating, InheritedParentalRatingValue = 17, InheritedParentalRatingSubValue = 2 };

        Assert.True(ItemParentalRating.ApplyInherited(movie, Mock.Of<ILocalizationManager>()).HasFlag(ItemUpdateType.MetadataImport));
        Assert.Null(movie.InheritedParentalRatingValue);
        Assert.Null(movie.InheritedParentalRatingSubValue);
    }

    [Fact]
    public void UpdateFromChildren_TakesTheLowestScoredChildRating_UnknownLast()
    {
        var boxSet = new BoxSet();
        var children = new BaseItem[] { new Movie { OfficialRating = "R" }, new Movie { OfficialRating = "XYZ" }, new Movie { OfficialRating = "PG" } };
        var localization = new Mock<ILocalizationManager>();
        localization.Setup(l => l.GetRatingScore("R", "US")).Returns(new ParentalRatingScore(17, null));
        localization.Setup(l => l.GetRatingScore("PG", "US")).Returns(new ParentalRatingScore(10, null));

        Assert.True(ItemParentalRating.UpdateFromChildren(boxSet, children, localization.Object));
        Assert.Equal("PG", boxSet.OfficialRating);
        Assert.False(ItemParentalRating.UpdateFromChildren(boxSet, children, localization.Object));
    }

    [Fact]
    public void UpdateFromChildren_KeepsTheOwnRating_WhenNoChildIsRated()
    {
        var boxSet = new BoxSet { OfficialRating = "PG-13" };

        Assert.False(ItemParentalRating.UpdateFromChildren(boxSet, [new Movie()], Mock.Of<ILocalizationManager>()));
        Assert.Equal("PG-13", boxSet.OfficialRating);
    }

    [Fact]
    public void Entities_NoLongerScoreRatings()
    {
        foreach (var name in new[] { "OnMetadataChanged", "UpdateRatingToItems", "GetParentalRatingScore" })
        {
            Assert.Null(typeof(BaseItem).GetMethod(name));
        }
    }
}
