#nullable disable

#pragma warning disable CS1591

using System.Net;
using Microsoft.AspNetCore.Http;
using Tesserafin.Common;

namespace Tesserafin.Controller
{
    /// <summary>
    /// Interface IServerApplicationHost.
    /// </summary>
    public interface IServerApplicationHost : IApplicationHost
    {
        bool CoreStartupHasCompleted { get; }

        /// <summary>
        /// Gets the HTTP server port.
        /// </summary>
        /// <value>The HTTP server port.</value>
        int HttpPort { get; }

        /// <summary>
        /// Gets the HTTPS port.
        /// </summary>
        /// <value>The HTTPS port.</value>
        int HttpsPort { get; }

        /// <summary>
        /// Gets a value indicating whether the server should listen on an HTTPS port.
        /// </summary>
        bool ListenWithHttps { get; }

        /// <summary>
        /// Gets the name of the friendly.
        /// </summary>
        /// <value>The name of the friendly.</value>
        string FriendlyName { get; }

        /// <summary>
        /// Gets or sets the path to the backup archive used to restore upon restart.
        /// </summary>
        string RestoreBackupPath { get; set; }

        /// <summary>
        /// Gets a URL specific for the request.
        /// </summary>
        /// <param name="request">The <see cref="HttpRequest"/> instance.</param>
        /// <returns>An accessible URL.</returns>
        string GetSmartApiUrl(HttpRequest request);

        /// <summary>
        /// Gets a URL specific for the request.
        /// </summary>
        /// <param name="remoteAddr">The remote <see cref="IPAddress"/> of the connection.</param>
        /// <returns>An accessible URL.</returns>
        string GetSmartApiUrl(IPAddress remoteAddr);

        /// <summary>
        /// Gets the address that the programs started by the server reach it at.
        /// </summary>
        /// <returns>The API URL.</returns>
        string GetApiUrlForLocalAccess();

        string ExpandVirtualPath(string path);

        string ReverseVirtualPath(string path);
    }
}
