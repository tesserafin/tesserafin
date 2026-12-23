using System;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Controller.Channels;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// The end-to-end host of the playback journeys: a channel plugin the tests feed, and the FFmpeg
/// they choose.
/// </summary>
public class SessionsApplicationFactory : E2eApplicationFactory
{
    /// <summary>
    /// Gets the FFmpeg the server runs: <c>TESSERAFIN_PROJECT_FFMPEG</c> when set (the project's
    /// FFmpeg build, which tone-maps and opens disc images), otherwise the default one.
    /// </summary>
    protected override string ServerFfmpegPath
        => Environment.GetEnvironmentVariable("TESSERAFIN_PROJECT_FFMPEG") is { Length: > 0 } path ? path : FfmpegPath;

    /// <summary>
    /// Gets the channel plugin this host serves channel items from.
    /// </summary>
    internal TestChannel Channel { get; } = new();

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IChannel>(Channel));
    }
}
