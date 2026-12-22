using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Extensions;

namespace Tesserafin.Server.Core.Devices
{
    /// <summary>
    /// The identity by which clients recognise this server, created on its first start.
    /// </summary>
    public class DeviceId
    {
        private readonly IApplicationPaths _appPaths;
        private readonly ILogger<DeviceId> _logger;
        private readonly Lock _syncLock = new();

        private string? _id;

        /// <summary>
        /// Initializes a new instance of the <see cref="DeviceId"/> class.
        /// </summary>
        /// <param name="appPaths">Gives the data directory the identity is kept in.</param>
        /// <param name="logger">The logger.</param>
        public DeviceId(IApplicationPaths appPaths, ILogger<DeviceId> logger)
        {
            _appPaths = appPaths;
            _logger = logger;
        }

        /// <summary>
        /// Gets the identity. Fails when it exists but cannot be read: with another one, every client
        /// would take this for a server it does not know.
        /// </summary>
        public string Value
        {
            get
            {
                lock (_syncLock)
                {
                    return _id ??= Load() ?? Create();
                }
            }
        }

        private string FilePath => Path.Combine(_appPaths.DataPath, "device.txt");

        private string? Load()
        {
            string value;
            try
            {
                value = File.ReadAllText(FilePath, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }

            if (Guid.TryParse(value, out _))
            {
                return value;
            }

            _logger.LogError("{Path} does not contain a server id. Creating another one: clients will see a new server", FilePath);
            return null;
        }

        private string Create()
        {
            var id = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            Directory.CreateDirectory(_appPaths.DataPath);
            FileHelper.WriteAtomically(FilePath, Encoding.UTF8.GetBytes(id));
            return id;
        }
    }
}
