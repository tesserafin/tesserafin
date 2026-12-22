using System;
using System.IO;
using Tesserafin.Extensions;
using Tesserafin.Model.Serialization;

namespace Tesserafin.Server.Core.AppBase
{
    /// <summary>
    /// Reads the XML configuration files. A missing file means the defaults; a file that is there but
    /// cannot be read is an error, never a reason to use the defaults.
    /// </summary>
    public static class ConfigurationHelper
    {
        /// <summary>
        /// Reads an XML configuration file, or gives the default configuration when there is none.
        /// </summary>
        /// <param name="type">The type of the configuration.</param>
        /// <param name="path">The path of the file.</param>
        /// <param name="xmlSerializer">The XML serializer.</param>
        /// <returns>The configuration.</returns>
        /// <exception cref="InvalidDataException">The file does not contain a configuration of that type.</exception>
        public static object ReadXmlConfiguration(Type type, string path, IXmlSerializer xmlSerializer)
            => Read(type, path, xmlSerializer, out _);

        /// <summary>
        /// Reads an XML configuration file, and writes it back when it does not list every current setting.
        /// </summary>
        /// <param name="type">The type of the configuration.</param>
        /// <param name="path">The path of the file.</param>
        /// <param name="xmlSerializer">The XML serializer.</param>
        /// <returns>The configuration.</returns>
        /// <exception cref="InvalidDataException">The file does not contain a configuration of that type.</exception>
        public static object GetXmlConfiguration(Type type, string path, IXmlSerializer xmlSerializer)
        {
            var configuration = Read(type, path, xmlSerializer, out var contents);

            using var stream = new MemoryStream(contents?.Length ?? 0);
            xmlSerializer.SerializeToStream(configuration, stream);

            // Take the object we just got and serialize it back to bytes
            Span<byte> newBytes = stream.GetBuffer().AsSpan(0, (int)stream.Length);

            // If the file didn't exist before, or if something has changed, re-save
            if (contents is null || !newBytes.SequenceEqual(contents))
            {
                var directory = Path.GetDirectoryName(path) ?? throw new ArgumentException($"Provided path ({path}) is not valid.", nameof(path));

                Directory.CreateDirectory(directory);

                FileHelper.WriteAtomically(path, newBytes);
            }

            return configuration;
        }

        private static object Read(Type type, string path, IXmlSerializer xmlSerializer, out byte[]? contents)
        {
            try
            {
                contents = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                contents = null;
                return Activator.CreateInstance(type)
                    ?? throw new InvalidOperationException("Configuration type can't be Nullable<T>.");
            }

            try
            {
                return xmlSerializer.DeserializeFromBytes(type, contents);
            }
            catch (InvalidOperationException ex)
            {
                // The defaults would drop the operator's settings, access restrictions included, and
                // the next save would destroy what is left of the file.
                throw new InvalidDataException(
                    $"The configuration file {path} is damaged and was left untouched. Repair it, restore it from a backup, or delete it to go back to the default settings.",
                    ex);
            }
        }
    }
}
