#nullable disable

#pragma warning disable CS1591

using System;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Entities.Movies
{
    /// <summary>
    /// Class Movie.
    /// </summary>
    public partial class Movie : Video, IHasLookupInfo<MovieInfo>, ISupportsBoxSetGrouping
    {
        /// <summary>
        /// Gets or sets the name of the TMDb collection.
        /// </summary>
        /// <value>The name of the TMDb collection.</value>
        public string TmdbCollectionName { get; set; }

        [JsonIgnore]
        public string CollectionName
        {
            get => TmdbCollectionName;
            set => TmdbCollectionName = value;
        }

        public override double GetDefaultPrimaryImageAspectRatio()
        {
            // hack for tv plugins
            if (SourceType == SourceType.Channel)
            {
                return 0;
            }

            return 2.0 / 3;
        }

        /// <inheritdoc />
        public override UnratedItem GetBlockUnratedType()
        {
            return UnratedItem.Movie;
        }

        public MovieInfo GetLookupInfo()
        {
            var info = GetItemLookupInfo<MovieInfo>();

            if (!IsInMixedFolder)
            {
                info.Name = GetNameFromOwnFolder(this);
            }

            return info;
        }

        /// <summary>
        /// Gets the name that identifies a video with its own folder. The folder wins unless only the file carries a
        /// release year: a folder such as "Film 14" says nothing about "Octopussy (1983).mkv".
        /// </summary>
        /// <param name="video">The video, alone in its folder.</param>
        /// <returns>The folder's name, or the file's name without its extension.</returns>
        public static string GetNameFromOwnFolder(Video video)
        {
            var folderName = System.IO.Path.GetFileName(video.ContainingFolderPath);
            if (video.VideoType is not (VideoType.VideoFile or VideoType.Iso))
            {
                return folderName;
            }

            var fileName = System.IO.Path.GetFileNameWithoutExtension(video.Path);

            // if the folder has the file extension, strip it
            var isNamedLikeFile = string.Equals(folderName, System.IO.Path.GetFileName(video.Path), StringComparison.OrdinalIgnoreCase);

            return isNamedLikeFile || (!ReleaseYearRegex().IsMatch(folderName) && ReleaseYearRegex().IsMatch(fileName))
                ? fileName
                : folderName;
        }

        [GeneratedRegex(@"[^\W_].*[ _.,()\[\]\-](19|20)[0-9]{2}(?![0-9])")]
        private static partial Regex ReleaseYearRegex();
    }
}
