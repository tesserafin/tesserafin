using System;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Networking;

namespace Tesserafin.Server;

/// <summary>
/// <c>tesserafin discovery PORT</c>: does not start a server, but lets the home network find the one that a container
/// holds on this port. See <see cref="HomeNetworkCompanion"/>.
/// </summary>
internal static class DiscoveryCommand
{
    /// <summary>
    /// Runs until the process is asked to stop.
    /// </summary>
    /// <param name="args">The command line.</param>
    /// <returns>A task.</returns>
    public static async Task RunAsync(string[] args)
    {
        if (args.Length != 2 || !ushort.TryParse(args[1], out var port) || port == 0)
        {
            await Console.Error.WriteLineAsync("Usage: tesserafin discovery PORT, where PORT is the one of the server on this machine.").ConfigureAwait(false);
            Environment.ExitCode = 1;
            return;
        }

        using var stop = new CancellationTokenSource();
        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Cancel();
        }

        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var logging = LoggerFactory.Create(builder => builder.AddSimpleConsole(options => options.SingleLine = true));
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        await new HomeNetworkCompanion(logging.CreateLogger<HomeNetworkCompanion>(), client, port).RunAsync(stop.Token).ConfigureAwait(false);
    }
}
