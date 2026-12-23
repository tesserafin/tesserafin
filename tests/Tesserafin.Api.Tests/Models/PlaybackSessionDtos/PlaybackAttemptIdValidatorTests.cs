using System.Collections.Generic;
using Tesserafin.Api.Models.PlaybackSessionDtos;
using Xunit;

namespace Tesserafin.Api.Tests.Models.PlaybackSessionDtos;

/// <summary>
/// The attempt id is the client's to choose and to leave out: no structure is asked of a value, and none is
/// always valid.
/// </summary>
public class PlaybackAttemptIdValidatorTests
{
    [Fact]
    public void Validate_Null_IsAccepted()
    {
        var errors = new List<string>();
        PlaybackAttemptIdValidator.Validate(null, errors);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("attempt:42/retry")]
    [InlineData("не-ascii-и-это-нормально")]
    [InlineData("{\"looks\":\"like json\"}")]
    [InlineData("has spaces in the middle")]
    public void Validate_ImposesNoStructureOnASuppliedValue(string value)
    {
        var errors = new List<string>();
        PlaybackAttemptIdValidator.Validate(value, errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_AtExactlyMaxLength_IsAccepted()
    {
        var errors = new List<string>();
        PlaybackAttemptIdValidator.Validate(new string('x', PlaybackAttemptIdValidator.MaxLength), errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_OverMaxLength_IsRejected()
    {
        var errors = new List<string>();
        PlaybackAttemptIdValidator.Validate(new string('x', PlaybackAttemptIdValidator.MaxLength + 1), errors);
        Assert.Single(errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyOrWhitespace_IsRejectedRatherThanTreatedAsOmitted(string value)
    {
        var errors = new List<string>();
        PlaybackAttemptIdValidator.Validate(value, errors);
        Assert.Single(errors);
    }

    [Fact]
    public void Validate_ControlCharacters_AreRejected()
    {
        var errors = new List<string>();
        PlaybackAttemptIdValidator.Validate("attempt\n42", errors);
        Assert.Single(errors);
    }
}
