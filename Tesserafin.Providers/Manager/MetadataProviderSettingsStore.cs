using System;
using System.IO;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Providers;
using Tesserafin.Extensions;
using Tesserafin.Model.MetadataProviders;
using Tesserafin.Model.Serialization;

namespace Tesserafin.Providers.Manager;

/// <summary>
/// Keeps the settings of the metadata providers in one file.
/// </summary>
public sealed class MetadataProviderSettingsStore : IMetadataProviderSettings
{
    /// <summary>
    /// The files of 0.3.0, one for each provider, with the section that replaces each and the name its key had.
    /// </summary>
    private static readonly (string File, string Section, string? Key)[] _previousFiles =
    [
        ("Tesserafin.Plugin.Tmdb.xml", nameof(MetadataProviderSettings.Tmdb), "TmdbApiKey"),
        ("Tesserafin.Plugin.Omdb.xml", nameof(MetadataProviderSettings.Omdb), "OmdbApiKey"),
        ("Tesserafin.Plugin.AudioDb.xml", nameof(MetadataProviderSettings.AudioDb), "AudioDbApiKey"),
        ("Tesserafin.Plugin.MusicBrainz.xml", nameof(MetadataProviderSettings.MusicBrainz), null),
        ("Tesserafin.Plugin.ListenBrainz.xml", nameof(MetadataProviderSettings.ListenBrainz), null),
        ("Tesserafin.Plugin.StudioImages.xml", nameof(MetadataProviderSettings.StudioImages), null)
    ];

    private readonly IXmlSerializer _xmlSerializer;
    private readonly ILogger<MetadataProviderSettingsStore> _logger;
    private readonly string _path;
    private readonly string _previousFolder;
    private readonly Lock _lock = new();
    private MetadataProviderSettings? _current;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataProviderSettingsStore"/> class.
    /// </summary>
    /// <param name="applicationPaths">Says where the settings are.</param>
    /// <param name="xmlSerializer">Reads and writes the file.</param>
    /// <param name="logger">The logger.</param>
    public MetadataProviderSettingsStore(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer, ILogger<MetadataProviderSettingsStore> logger)
    {
        _xmlSerializer = xmlSerializer;
        _logger = logger;
        _path = Path.Combine(applicationPaths.ConfigurationDirectoryPath, "metadataproviders.xml");
        _previousFolder = Path.Combine(applicationPaths.ProgramDataPath, "plugins", "configurations");
    }

    /// <inheritdoc />
    public event EventHandler? Saved;

    /// <inheritdoc />
    public MetadataProviderSettings Current
    {
        get
        {
            lock (_lock)
            {
                return _current ??= Load();
            }
        }
    }

    /// <inheritdoc />
    public void Save(MetadataProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_lock)
        {
            Write(settings);
            _current = settings;
        }

        Saved?.Invoke(this, EventArgs.Empty);
    }

    private MetadataProviderSettings Load()
    {
        if (!File.Exists(_path))
        {
            return LoadPreviousFiles();
        }

        try
        {
            return (MetadataProviderSettings)_xmlSerializer.DeserializeFromFile(typeof(MetadataProviderSettings), _path)!;
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogError(ex, "The settings of the metadata providers in {Path} are damaged. Using the default settings; the file was copied to {Copy}", _path, FileHelper.KeepDamagedCopy(_path));
            return new MetadataProviderSettings();
        }
    }

    private MetadataProviderSettings LoadPreviousFiles()
    {
        var root = new XElement(nameof(MetadataProviderSettings));
        var allRead = true;
        foreach (var (file, section, key) in _previousFiles)
        {
            var path = Path.Combine(_previousFolder, file);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var settings = new XElement(section, XElement.Load(path).Elements());
                if (key is not null && settings.Element(key) is { } keyElement)
                {
                    keyElement.Name = nameof(TmdbSettings.ApiKey);
                }

                root.Add(settings);
            }
            catch (XmlException ex)
            {
                _logger.LogError(ex, "The settings in {Path} are damaged and were not taken over", path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "The settings in {Path} could not be read. The next start tries again", path);
                allRead = false;
            }
        }

        if (!root.HasElements)
        {
            return new MetadataProviderSettings();
        }

        using var stream = new MemoryStream();
        root.Save(stream);
        stream.Position = 0;
        var result = (MetadataProviderSettings)_xmlSerializer.DeserializeFromStream(typeof(MetadataProviderSettings), stream)!;
        if (!allRead)
        {
            return result;
        }

        try
        {
            Write(result);
            foreach (var section in root.Elements())
            {
                // They hold the keys, which must not stay behind in a file that nothing reads.
                File.Delete(Path.Combine(_previousFolder, Array.Find(_previousFiles, p => p.Section == section.Name.LocalName).File));
            }

            _logger.LogInformation("The settings of the metadata providers moved to {Path}", _path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The settings of the metadata providers could not all be moved from {Folder} to {Path}", _previousFolder, _path);
        }

        return result;
    }

    private void Write(MetadataProviderSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _xmlSerializer.SerializeToFile(settings, _path);
    }
}
