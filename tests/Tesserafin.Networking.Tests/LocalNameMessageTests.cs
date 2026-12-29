using System;
using System.Net;
using System.Text;
using Tesserafin.Networking.LocalName;
using Xunit;

namespace Tesserafin.Networking.Tests;

public class LocalNameMessageTests
{
    private const string Name = "tesserafin.local";
    private static readonly IPAddress _address = IPAddress.Parse("192.168.1.20");

    // Two questions, as a device sends them together: one for xyz.local, then the IPv6 address of tesserafin.local, in
    // capitals and with "local" left out, since the first question wrote it already.
    private static readonly byte[] _question = [.. Hex("0000000000020000000000000378797A056C6F63616C0000010001"), .. Hex("0A"), .. Encoding.ASCII.GetBytes("TESSERAFIN"), .. Hex("C010001C0001")];

    [Fact]
    public void Answer_GivesTheAddress_AndSaysThatThereIsNoOther()
    {
        var name = "0A7465737365726166696E056C6F63616C00";
        Assert.Equal(
            "000084000000000100000001"
            + name + "0001" + "8001" + "00000078" + "0004" + "C0A80114"
            + name + "002F" + "8001" + "00000078" + "0015" + name + "000140",
            Convert.ToHexString(LocalNameMessage.Answer(Name, _address)));
    }

    [Fact]
    public void AnswerPlain_RepeatsTheQuestionAndItsNumber()
    {
        var question = LocalNameMessage.Ask(Name);
        question[1] = 7;
        Assert.True(LocalNameMessage.TryReadQuestion(question, Name, out var asked));

        var answer = LocalNameMessage.AnswerPlain(asked, Name, _address);

        Assert.Equal("000784000001000100000000", Convert.ToHexString(answer.AsSpan(0, 12)));
        Assert.True(LocalNameMessage.TryReadAddress(answer, Name, out var address));
        Assert.Equal(_address, address);
    }

    [Fact]
    public void AnswerPlain_ToAQuestionOnIPv6_GivesNoAddress()
    {
        Assert.True(LocalNameMessage.TryReadQuestion(_question, Name, out var asked));
        Assert.Equal("000084000001000000000000", Convert.ToHexString(LocalNameMessage.AnswerPlain(asked, Name, _address).AsSpan(0, 12)));
    }

    [Fact]
    public void TryReadQuestion_OnThisNameOnly()
    {
        Assert.True(LocalNameMessage.TryReadQuestion(LocalNameMessage.Ask(Name), Name, out _));
        Assert.True(LocalNameMessage.TryReadQuestion(_question, Name, out _));
        Assert.False(LocalNameMessage.TryReadQuestion(LocalNameMessage.Ask("tesserafin-2.local"), Name, out _));
        Assert.False(LocalNameMessage.TryReadQuestion(LocalNameMessage.Answer(Name, _address), Name, out _));
    }

    [Fact]
    public void TryReadAddress_OfThisNameOnly()
    {
        Assert.True(LocalNameMessage.TryReadAddress(LocalNameMessage.Answer(Name, _address), Name, out var address));
        Assert.Equal(_address, address);
        Assert.False(LocalNameMessage.TryReadAddress(LocalNameMessage.Answer("tesserafin-2.local", _address), Name, out _));
        Assert.False(LocalNameMessage.TryReadAddress(LocalNameMessage.Ask(Name), Name, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0000000000010000")]
    [InlineData("0000000000010000000000003F61")] // a name longer than the message
    [InlineData("000000000001000000000000C00C00010001")] // a name that points to itself
    [InlineData("000000000001000000000000C0")] // half of a pointer
    [InlineData("00000000FFFF0000000000000001610000010001")] // more questions than there are
    [InlineData("0000840000000001000000000000010001000000780004C0")] // an address cut in the middle
    public void ADamagedMessage_IsIgnored(string message)
    {
        Assert.False(LocalNameMessage.TryReadQuestion(Hex(message), Name, out _));
        Assert.False(LocalNameMessage.TryReadAddress(Hex(message), Name, out _));
    }

    [Fact]
    public void AMessageCutAnywhere_IsNeverAnError()
    {
        foreach (var message in new[] { _question, LocalNameMessage.Answer(Name, _address) })
        {
            for (var length = 0; length < message.Length; length++)
            {
                LocalNameMessage.TryReadQuestion(message.AsSpan(0, length), Name, out _);
                LocalNameMessage.TryReadAddress(message.AsSpan(0, length), Name, out _);
            }
        }
    }

    private static byte[] Hex(string text) => Convert.FromHexString(text);
}
