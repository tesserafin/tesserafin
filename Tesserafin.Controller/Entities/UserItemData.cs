#pragma warning disable CS1591

using System;
using System.Text.Json.Serialization;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Model.Dto;

namespace Tesserafin.Controller.Entities
{
    /// <summary>
    /// Class UserItemData.
    /// </summary>
    public class UserItemData
    {
        public const double MinLikeValue = 6.5;

        /// <summary>
        /// The _rating.
        /// </summary>
        private double? _rating;

        /// <summary>
        /// Gets or sets the key.
        /// </summary>
        /// <value>The key.</value>
        public required string Key { get; set; }

        /// <summary>
        /// Gets or sets the users 0-10 rating.
        /// </summary>
        /// <value>The rating.</value>
        /// <exception cref="ArgumentOutOfRangeException">Rating;A 0 to 10 rating is required for UserItemData.</exception>
        public double? Rating
        {
            get => _rating;
            set
            {
                if (value.HasValue)
                {
                    if (value.Value < 0 || value.Value > 10)
                    {
                        throw new ArgumentOutOfRangeException(nameof(value), "A 0 to 10 rating is required for UserItemData.");
                    }
                }

                _rating = value;
            }
        }

        /// <summary>
        /// Gets or sets the playback position ticks.
        /// </summary>
        /// <value>The playback position ticks.</value>
        public long PlaybackPositionTicks { get; set; }

        /// <summary>
        /// Gets or sets the play count.
        /// </summary>
        /// <value>The play count.</value>
        public int PlayCount { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this instance is favorite.
        /// </summary>
        /// <value><c>true</c> if this instance is favorite; otherwise, <c>false</c>.</value>
        public bool IsFavorite { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the item is on the watchlist.
        /// </summary>
        public bool IsInWatchlist { get; set; }

        /// <summary>
        /// Gets or sets when the item was last hidden from Continue Watching.
        /// </summary>
        public DateTime? ResumeDismissedAt { get; set; }

        /// <summary>
        /// Gets or sets the last played date.
        /// </summary>
        /// <value>The last played date.</value>
        public DateTime? LastPlayedDate { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this <see cref="UserItemData" /> is played.
        /// </summary>
        /// <value><c>true</c> if played; otherwise, <c>false</c>.</value>
        public bool Played { get; set; }

        /// <summary>
        /// Gets or sets the index of the audio stream.
        /// </summary>
        /// <value>The index of the audio stream.</value>
        public int? AudioStreamIndex { get; set; }

        /// <summary>
        /// Gets or sets the index of the subtitle stream.
        /// </summary>
        /// <value>The index of the subtitle stream.</value>
        public int? SubtitleStreamIndex { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the item is liked or not.
        /// This should never be serialized.
        /// </summary>
        /// <value><c>null</c> if [likes] contains no value, <c>true</c> if [likes]; otherwise, <c>false</c>.</value>
        [JsonIgnore]
        public bool? Likes
        {
            get
            {
                if (Rating is not null)
                {
                    return Rating >= MinLikeValue;
                }

                return null;
            }

            set
            {
                if (value.HasValue)
                {
                    Rating = value.Value ? 10 : 1;
                }
                else
                {
                    Rating = null;
                }
            }
        }

        /// <summary>
        /// Converts this data to what the API answers.
        /// </summary>
        /// <param name="item">The item that this data is about.</param>
        /// <param name="counts">For a folder, how many of its media the user played, and how many there are.</param>
        /// <param name="resume">For an item with several versions, the data of the version that was played last.</param>
        /// <returns>The data.</returns>
        public UserItemDataDto ToDto(BaseItem item, MediaCounts counts, VersionResumeData? resume)
        {
            var dto = new UserItemDataDto
            {
                IsFavorite = IsFavorite,
                IsInWatchlist = IsInWatchlist,
                IsResumeDismissed = ResumeDismissedAt is { } dismissed && (LastPlayedDate is null || LastPlayedDate <= dismissed),
                Likes = Likes,
                PlaybackPositionTicks = PlaybackPositionTicks,
                PlayCount = PlayCount,
                Rating = Rating,
                Played = Played,
                LastPlayedDate = LastPlayedDate,
                ItemId = item.Id,
                Key = Key
            };

            item.FillUserDataDtoValues(dto, this, counts);
            resume?.ApplyTo(dto);
            return dto;
        }
    }
}
