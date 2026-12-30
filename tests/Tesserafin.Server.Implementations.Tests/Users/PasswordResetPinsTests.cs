using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Server.Implementations.Users;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Users;

public sealed class PasswordResetPinsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tesserafin-pins-").FullName;
    private readonly List<string> _reset = [];
    private readonly PasswordResetPins _pins;

    public PasswordResetPinsTests()
    {
        _pins = new PasswordResetPins(Mock.Of<IApplicationPaths>(p => p.ProgramDataPath == _folder));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACode_ResetsItsUserOnce_WithOrWithoutDashes(bool dashes)
    {
        var pin = await CreateAsync("bea");
        await CreateAsync("cleo");
        pin = dashes ? pin : pin.Replace("-", string.Empty, StringComparison.Ordinal);

        Assert.Equal(["bea"], await _pins.RedeemAsync(pin, ResetAsync));
        Assert.Empty(await _pins.RedeemAsync(pin, ResetAsync));

        Assert.Equal(["bea"], _reset);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task AnUnknownUser_GetsTheSameAnswer_AndNoCode()
    {
        var unknown = await _pins.CreateAsync("nobody", null);

        Assert.StartsWith(_folder, unknown.PinFile, StringComparison.Ordinal);
        Assert.NotNull(unknown.PinExpirationDate);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task AnOldCode_IsDeletedUnused()
    {
        var pin = await CreateAsync("bea");
        var path = Assert.Single(Directory.GetFiles(_folder));
        var content = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!;
        content["ExpirationDate"] = DateTime.UtcNow.AddSeconds(-1);
        await File.WriteAllTextAsync(path, content.ToJsonString(), TestContext.Current.CancellationToken);

        Assert.Empty(await _pins.RedeemAsync(pin, ResetAsync));

        Assert.Empty(_reset);
        Assert.False(File.Exists(path));
    }

    private Task ResetAsync(string username)
    {
        _reset.Add(username);
        return Task.CompletedTask;
    }

    private async Task<string> CreateAsync(string username)
    {
        var created = await _pins.CreateAsync(username, username);
        using var file = JsonDocument.Parse(await File.ReadAllTextAsync(created.PinFile, TestContext.Current.CancellationToken));
        return file.RootElement.GetProperty("Pin").GetString()!;
    }
}
