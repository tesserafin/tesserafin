using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Extensions;
using Tesserafin.Model.Net;
using Tesserafin.Networking.Https;
using Tesserafin.Networking.Manager;
using Tesserafin.Server.Helpers;
using Tesserafin.Server.Net;

namespace Tesserafin.Server.Extensions;

/// <summary>
/// Extensions for configuring the web host builder.
/// </summary>
public static class WebHostBuilderExtensions
{
    /// <summary>
    /// Configure the web host builder.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="appHost">The application host.</param>
    /// <param name="startupConfig">The application configuration.</param>
    /// <param name="appPaths">The application paths.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The configured web host builder.</returns>
    public static IWebHostBuilder ConfigureWebHostBuilder(
        this IWebHostBuilder builder,
        CoreAppHost appHost,
        IConfiguration startupConfig,
        IApplicationPaths appPaths,
        ILogger logger)
    {
        return builder
            .UseKestrel((builderContext, options) =>
            {
                SetupTesserafinWebServer(
                    [NetworkTopology.GetListenAddress()],
                    appHost.HttpPort,
                    appHost.HttpsPort,
                    options.ApplicationServices.GetRequiredService<ServerCertificates>(),
                    startupConfig,
                    appPaths,
                    logger,
                    builderContext,
                    options);
            })
            .UseStartup(context => new Startup(appHost, context.Configuration));
    }

    /// <summary>
    /// Configures a Kestrel type webServer to bind to the specific arguments.
    /// </summary>
    /// <param name="addresses">The IP addresses that should be listend to.</param>
    /// <param name="httpPort">The http port.</param>
    /// <param name="httpsPort">The https port.</param>
    /// <param name="certificates">What to show on the https port, or <c>null</c> to leave it closed.</param>
    /// <param name="startupConfig">The startup config.</param>
    /// <param name="appPaths">The app paths.</param>
    /// <param name="logger">A logger.</param>
    /// <param name="builderContext">The kestrel build pipeline context.</param>
    /// <param name="options">The kestrel server options.</param>
    public static void SetupTesserafinWebServer(
        IReadOnlyList<IPData> addresses,
        int httpPort,
        int httpsPort,
        ServerCertificates? certificates,
        IConfiguration startupConfig,
        IApplicationPaths appPaths,
        ILogger logger,
        WebHostBuilderContext builderContext,
        KestrelServerOptions options)
    {
        // Secure bootstrap mode (#242). The ONE place the constraint is applied, deliberately here
        // rather than in either caller: this method is the only path to `options.Listen`, and both
        // the pre-startup setup server and the main Kestrel host call it — on every start and on
        // every restart, because each rebuilds its host rather than reusing one. Applying it before
        // the loop below means no wildcard, LAN or public address can reach `Listen`, whatever the
        // network configuration says and whatever the wizard has since written to network.xml.
        var bindAddresses = addresses;
        if (SecureBootstrap.IsEnabled(startupConfig))
        {
            bindAddresses = SecureBootstrap.ConstrainToLoopback(addresses);
            logger.LogInformation(
                "Secure bootstrap is active: every HTTP listener is confined to loopback. This is not public access, and the server is not reachable from another host until an operator configures one deliberately.");
        }

        foreach (var netAdd in bindAddresses)
        {
            var address = netAdd.Address;
            logger.LogInformation("Kestrel is listening on {Address}", address.Equals(IPAddress.IPv6Any) ? "all interfaces" : address);
            options.Listen(address, httpPort);
            if (certificates is null)
            {
                continue;
            }

            // The port is open even without a certificate: the server gets one while it runs. Another program may have
            // the port, and the devices of the home do not need it.
            certificates.IsPortInUse = !IsFree(address, httpsPort);
            if (certificates.IsPortInUse)
            {
                logger.LogError("HTTPS is off, because another program uses the port {Port}", httpsPort);
                continue;
            }

            options.Listen(address, httpsPort, listenOptions => listenOptions.UseHttps(certificates.Configure));
        }

        // Bind to unix socket (only on unix systems)
        if (startupConfig.UseUnixSocket() && Environment.OSVersion.Platform == PlatformID.Unix)
        {
            var socketPath = StartupHelpers.GetUnixSocketPath(startupConfig, appPaths);

            // Workaround for https://github.com/aspnet/AspNetCore/issues/14134
            if (File.Exists(socketPath))
            {
                File.Delete(socketPath);
            }

            options.ListenUnixSocket(socketPath);
            logger.LogInformation("Kestrel listening to unix socket {SocketPath}", socketPath);
        }
    }

    private static bool IsFree(IPAddress address, int port)
    {
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            if (address.Equals(IPAddress.IPv6Any))
            {
                socket.DualMode = true;
            }

            socket.Bind(new IPEndPoint(address, port));
            socket.Listen();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
