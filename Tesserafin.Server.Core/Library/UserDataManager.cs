#pragma warning disable RS0030 // Do not use banned APIs

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using BitFaster.Caching.Lru;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using AudioBook = Tesserafin.Controller.Entities.AudioBook;
using Book = Tesserafin.Controller.Entities.Book;

namespace Tesserafin.Server.Core.Library
{
    /// <summary>
    /// Class UserDataManager.
    /// </summary>
    public class UserDataManager : IUserDataManager
    {
        private readonly IServerConfigurationManager _config;
        private readonly IDbContextFactory<TesserafinDbContext> _repository;
        private readonly IItemCountService _itemCountService;
        private readonly Lazy<IItemRepository> _items;
        private readonly FastConcurrentLru<string, UserItemData> _cache;

        /// <summary>
        /// Initializes a new instance of the <see cref="UserDataManager"/> class.
        /// </summary>
        /// <param name="config">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
        /// <param name="repository">Instance of the <see cref="IDbContextFactory{TesserafinDbContext}"/> interface.</param>
        /// <param name="itemCountService">Instance of the <see cref="IItemCountService"/> interface.</param>
        /// <param name="items">The item repository, for the played state of a folder.</param>
        public UserDataManager(
            IServerConfigurationManager config,
            IDbContextFactory<TesserafinDbContext> repository,
            IItemCountService itemCountService,
            Lazy<IItemRepository> items)
        {
            _items = items;
            _config = config;
            _repository = repository;
            _itemCountService = itemCountService;
            _cache = new FastConcurrentLru<string, UserItemData>(Environment.ProcessorCount, _config.Configuration.CacheSize, StringComparer.OrdinalIgnoreCase);
        }

        /// <inheritdoc />
        public event EventHandler<UserDataSaveEventArgs>? UserDataSaved;

        /// <inheritdoc />
        public void SaveUserData(User user, BaseItem item, UserItemData userData, UserDataSaveReason reason, CancellationToken cancellationToken)
            => SaveUserData(user, item, userData, reason, cancellationToken, null, null, true);

        private void SaveUserData(
            User user,
            BaseItem item,
            UserItemData userData,
            UserDataSaveReason reason,
            CancellationToken cancellationToken,
            bool? isInWatchlist,
            bool? isResumeDismissed,
            bool writePlaybackState)
        {
            ArgumentNullException.ThrowIfNull(userData);

            ArgumentNullException.ThrowIfNull(item);

            cancellationToken.ThrowIfCancellationRequested();

            var keys = item.GetUserDataKeys();

            using var dbContext = _repository.CreateDbContext();
            using var transaction = dbContext.Database.BeginTransaction();

            var dismissedAt = isResumeDismissed is true ? DateTime.UtcNow : (DateTime?)null;
            foreach (var key in keys)
            {
                userData.Key = key;
                var userDataEntry = Map(userData, user.Id, item.Id);
                userDataEntry.IsInWatchlist = isInWatchlist ?? false;
                userDataEntry.ResumeDismissedAt = dismissedAt;
                if (dbContext.UserData.Any(f => f.ItemId == userDataEntry.ItemId && f.UserId == userDataEntry.UserId && f.CustomDataKey == userDataEntry.CustomDataKey))
                {
                    var entry = dbContext.UserData.Attach(userDataEntry);
                    if (writePlaybackState)
                    {
                        entry.State = EntityState.Modified;
                    }

                    entry.Property(data => data.IsInWatchlist).IsModified = isInWatchlist.HasValue;
                    entry.Property(data => data.ResumeDismissedAt).IsModified = isResumeDismissed.HasValue;
                }
                else
                {
                    dbContext.UserData.Add(userDataEntry);
                }
            }

            dbContext.SaveChanges();
            transaction.Commit();

            var cacheKey = GetCacheKey(user.Id, item.Id);
            item.UserData = dbContext.UserData.Where(e => e.ItemId == item.Id).AsNoTracking().ToArray();
            var stored = item.UserData.FirstOrDefault(data => data.UserId == user.Id && data.CustomDataKey == userData.Key);
            if (stored is not null)
            {
                userData = Map(stored);
            }

            _cache.AddOrUpdate(cacheKey, userData);

            UserDataSaved?.Invoke(this, new UserDataSaveEventArgs
            {
                Keys = keys,
                UserData = userData,
                SaveReason = reason,
                UserId = user.Id,
                Item = item
            });
        }

        /// <inheritdoc />
        public void SaveUserData(User user, BaseItem item, UpdateUserItemDataDto userDataDto, UserDataSaveReason reason)
        {
            ArgumentNullException.ThrowIfNull(user);
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(userDataDto);

            var userData = GetUserData(user, item) ?? throw new InvalidOperationException("UserData should not be null.");

            if (userDataDto.PlaybackPositionTicks.HasValue)
            {
                userData.PlaybackPositionTicks = userDataDto.PlaybackPositionTicks.Value;
            }

            if (userDataDto.PlayCount.HasValue)
            {
                userData.PlayCount = userDataDto.PlayCount.Value;
            }

            if (userDataDto.IsFavorite.HasValue)
            {
                userData.IsFavorite = userDataDto.IsFavorite.Value;
            }

            if (userDataDto.Likes.HasValue)
            {
                userData.Likes = userDataDto.Likes.Value;
            }

            if (userDataDto.Played.HasValue)
            {
                userData.Played = userDataDto.Played.Value;
            }

            if (userDataDto.LastPlayedDate.HasValue)
            {
                userData.LastPlayedDate = userDataDto.LastPlayedDate.Value;
            }

            if (userDataDto.Rating.HasValue)
            {
                userData.Rating = userDataDto.Rating.Value;
            }

            var hasShelfChange = userDataDto.IsInWatchlist.HasValue || userDataDto.IsResumeDismissed.HasValue;
            var writePlaybackState = !hasShelfChange
                || userDataDto.PlaybackPositionTicks.HasValue
                || userDataDto.PlayCount.HasValue
                || userDataDto.IsFavorite.HasValue
                || userDataDto.Likes.HasValue
                || userDataDto.Played.HasValue
                || userDataDto.LastPlayedDate.HasValue
                || userDataDto.Rating.HasValue;
            SaveUserData(
                user,
                item,
                userData,
                reason,
                CancellationToken.None,
                userDataDto.IsInWatchlist,
                userDataDto.IsResumeDismissed,
                writePlaybackState);
        }

        private UserData Map(UserItemData dto, Guid userId, Guid itemId)
        {
            return new UserData()
            {
                ItemId = itemId,
                CustomDataKey = dto.Key,
                Item = null,
                User = null,
                AudioStreamIndex = dto.AudioStreamIndex,
                IsFavorite = dto.IsFavorite,
                IsInWatchlist = dto.IsInWatchlist,
                ResumeDismissedAt = dto.ResumeDismissedAt,
                LastPlayedDate = dto.LastPlayedDate,
                Likes = dto.Likes,
                PlaybackPositionTicks = dto.PlaybackPositionTicks,
                PlayCount = dto.PlayCount,
                Played = dto.Played,
                Rating = dto.Rating,
                UserId = userId,
                SubtitleStreamIndex = dto.SubtitleStreamIndex,
            };
        }

        private static UserItemData Map(UserData dto)
        {
            return new UserItemData()
            {
                Key = dto.CustomDataKey!,
                AudioStreamIndex = dto.AudioStreamIndex,
                IsFavorite = dto.IsFavorite,
                IsInWatchlist = dto.IsInWatchlist,
                ResumeDismissedAt = dto.ResumeDismissedAt,
                LastPlayedDate = dto.LastPlayedDate,
                Likes = dto.Likes,
                PlaybackPositionTicks = dto.PlaybackPositionTicks,
                PlayCount = dto.PlayCount,
                Played = dto.Played,
                Rating = dto.Rating,
                SubtitleStreamIndex = dto.SubtitleStreamIndex,
            };
        }

        /// <inheritdoc />
        public Dictionary<Guid, UserItemData> GetUserDataBatch(IReadOnlyList<BaseItem> items, User user)
        {
            var result = new Dictionary<Guid, UserItemData>(items.Count);
            var itemsNeedingQuery = new List<(BaseItem Item, List<string> Keys)>();

            foreach (var item in items)
            {
                var cacheKey = GetCacheKey(user.Id, item.Id);
                if (_cache.TryGet(cacheKey, out var cachedData))
                {
                    result[item.Id] = cachedData;
                }
                else
                {
                    var userData = item.UserData?.Where(e => e.UserId.Equals(user.Id)).Select(Map).FirstOrDefault();
                    if (userData is not null)
                    {
                        result[item.Id] = userData;
                        _cache.AddOrUpdate(cacheKey, userData);
                    }
                    else
                    {
                        var keys = item.GetUserDataKeys();
                        itemsNeedingQuery.Add((item, keys));
                    }
                }
            }

            if (itemsNeedingQuery.Count == 0)
            {
                return result;
            }

            // Build a single query for all missing items
            var allItemIds = itemsNeedingQuery.Select(x => x.Item.Id).ToList();
            var allKeys = itemsNeedingQuery.SelectMany(x => x.Keys).Distinct().ToList();
            if (allKeys.Count > 0)
            {
                using var context = _repository.CreateDbContext();
                var userDataArray = context.UserData
                    .AsNoTracking()
                    .Where(e => e.UserId.Equals(user.Id))
                    .WhereOneOrMany(allItemIds, e => e.ItemId)
                    .WhereOneOrMany(allKeys, e => e.CustomDataKey)
                    .ToArray();

                var userDataByItem = userDataArray.GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.ToArray());
                foreach (var (item, keys) in itemsNeedingQuery)
                {
                    UserItemData userData;
                    if (userDataByItem.TryGetValue(item.Id, out var itemUserData) && itemUserData.Length > 0)
                    {
                        var directDataReference = itemUserData.FirstOrDefault(e => e.CustomDataKey == item.Id.ToString("N"));
                        userData = directDataReference is not null ? Map(directDataReference) : Map(itemUserData.First());
                    }
                    else
                    {
                        userData = new UserItemData { Key = keys.Count > 0 ? keys[0] : string.Empty };
                    }

                    result[item.Id] = userData;
                    var cacheKey = GetCacheKey(user.Id, item.Id);
                    _cache.AddOrUpdate(cacheKey, userData);
                }
            }

            return result;
        }

        /// <inheritdoc />
        public VersionResumeData? GetResumeUserData(User user, BaseItem item)
        {
            return GetResumeUserDataBatch([item], user).GetValueOrDefault(item.Id);
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<Guid, VersionResumeData> GetResumeUserDataBatch(IReadOnlyList<BaseItem> items, User user)
        {
            ArgumentNullException.ThrowIfNull(user);

            var result = new Dictionary<Guid, VersionResumeData>();

            // Candidate primaries: a directly queried version (PrimaryVersionId set) keeps its own data.
            // Linked alternates are already known in memory; only the local-alternate existence check
            // would otherwise hit the database (one query per item via Video.HasLocalAlternateVersions),
            // so collect those ids and resolve them all in a single query below.
            List<Video>? candidates = null;
            List<Guid>? localProbeIds = null;
            foreach (var item in items)
            {
                if (item is not Video video || video.PrimaryVersionId.HasValue)
                {
                    continue;
                }

                (candidates ??= []).Add(video);

                if (video.LinkedAlternateVersions.Length == 0)
                {
                    (localProbeIds ??= []).Add(video.Id);
                }
            }

            if (candidates is null)
            {
                return result;
            }

            HashSet<Guid>? withLocalAlternates = null;
            if (localProbeIds is not null)
            {
                using var dbContext = _repository.CreateDbContext();
                withLocalAlternates = dbContext.LinkedChildren
                    .Where(lc => lc.ChildType == Tesserafin.Data.Entities.LinkedChildType.LocalAlternateVersion
                        && localProbeIds.Contains(lc.ParentId))
                    .Select(lc => lc.ParentId)
                    .Distinct()
                    .ToHashSet();
            }

            List<(Guid PrimaryId, IReadOnlyList<Video> Versions)>? versionGroups = null;
            List<BaseItem>? allVersions = null;

            foreach (var video in candidates)
            {
                // Only items that actually have alternate versions aggregate over them.
                if (video.LinkedAlternateVersions.Length == 0
                    && (withLocalAlternates is null || !withLocalAlternates.Contains(video.Id)))
                {
                    continue;
                }

                var versions = video.GetAllVersions();
                if (versions.Count < 2)
                {
                    continue;
                }

                (versionGroups ??= []).Add((video.Id, versions));
                (allVersions ??= []).AddRange(versions);
            }

            if (versionGroups is null)
            {
                return result;
            }

            var userDataByVersion = GetUserDataBatch(allVersions!.DistinctBy(i => i.Id).ToList(), user);

            foreach (var (primaryId, versions) in versionGroups)
            {
                // Consider both in-progress and completed versions so a finished alternate still marks the primary as played.
                var resumeVersion = VersionPlaybackSelector.SelectMostRecentlyPlayed(
                    versions,
                    version => userDataByVersion.GetValueOrDefault(version.Id),
                    data => data.PlaybackPositionTicks > 0 || data.Played);

                if (resumeVersion is not null)
                {
                    result[primaryId] = new VersionResumeData(resumeVersion.Id, userDataByVersion[resumeVersion.Id]);
                }
            }

            return result;
        }

        /// <summary>
        /// Gets the internal key.
        /// </summary>
        /// <returns>System.String.</returns>
        private static string GetCacheKey(Guid userId, Guid itemId)
        {
            return userId.ToString("N", CultureInfo.InvariantCulture) + "-" + itemId.ToString("N", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc />
        public UserItemData? GetUserData(User user, BaseItem item)
        {
            return item.UserData?.Where(e => e.UserId.Equals(user.Id)).Select(Map).FirstOrDefault() ?? new UserItemData()
            {
                Key = item.GetUserDataKeys()[0],
            };
        }

        /// <inheritdoc />
        public bool IsPlayed(User user, BaseItem item, UserItemData? userData = null)
        {
            ArgumentNullException.ThrowIfNull(user);
            ArgumentNullException.ThrowIfNull(item);

            if (item is Folder)
            {
                return _items.Value.GetIsPlayed(user, item.Id, true);
            }

            userData ??= GetUserData(user, item);
            return userData is not null && userData.Played;
        }

        /// <inheritdoc />
        public bool IsFavoriteOrLiked(User user, BaseItem item, UserItemData? userData = null)
        {
            ArgumentNullException.ThrowIfNull(user);
            ArgumentNullException.ThrowIfNull(item);

            userData ??= GetUserData(user, item);
            return userData is not null && (userData.IsFavorite || (userData.Likes ?? false));
        }

        /// <inheritdoc />
        public UserItemDataDto? GetUserDataDto(BaseItem item, User user)
            => GetUserDataDto(item, null, user, new DtoOptions());

        /// <inheritdoc />
        public UserItemDataDto? GetUserDataDto(BaseItem item, BaseItemDto? itemDto, User user, DtoOptions options)
        {
            var userData = GetUserData(user, item);
            if (userData is null)
            {
                return null;
            }

            var dto = GetUserItemDataDto(userData, item.Id);

            item.FillUserDataDtoValues(dto, userData, itemDto, user, options, _itemCountService);

            // For an item with alternate versions, surface the most recently played version's resume point.
            GetResumeUserData(user, item)?.ApplyTo(dto);

            return dto;
        }

        /// <summary>
        /// Converts a UserItemData to a DTOUserItemData.
        /// </summary>
        /// <param name="data">The data.</param>
        /// <param name="itemId">The reference key to an Item.</param>
        /// <returns>DtoUserItemData.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is <c>null</c>.</exception>
        private UserItemDataDto GetUserItemDataDto(UserItemData data, Guid itemId)
        {
            ArgumentNullException.ThrowIfNull(data);

            return new UserItemDataDto
            {
                IsFavorite = data.IsFavorite,
                IsInWatchlist = data.IsInWatchlist,
                IsResumeDismissed = data.ResumeDismissedAt is { } dismissed
                    && (data.LastPlayedDate is null || data.LastPlayedDate <= dismissed),
                Likes = data.Likes,
                PlaybackPositionTicks = data.PlaybackPositionTicks,
                PlayCount = data.PlayCount,
                Rating = data.Rating,
                Played = data.Played,
                LastPlayedDate = data.LastPlayedDate,
                ItemId = itemId,
                Key = data.Key
            };
        }

        /// <inheritdoc />
        public bool UpdatePlayState(BaseItem item, UserItemData data, long? reportedPositionTicks)
        {
            var playedToCompletion = false;

            var runtimeTicks = item.GetRunTimeTicksForPlayState();

            var positionTicks = reportedPositionTicks ?? runtimeTicks;
            var hasRuntime = runtimeTicks > 0;

            // If a position has been reported, and if we know the duration
            if (positionTicks > 0 && hasRuntime && item is not AudioBook && item is not Book)
            {
                var pctIn = decimal.Divide(positionTicks, runtimeTicks) * 100;

                if (pctIn < _config.Configuration.MinResumePct)
                {
                    // ignore progress during the beginning
                    positionTicks = 0;
                }
                else if (pctIn > _config.Configuration.MaxResumePct || positionTicks >= (runtimeTicks - TimeSpan.TicksPerSecond))
                {
                    // mark as completed close to the end
                    positionTicks = 0;
                    data.Played = playedToCompletion = true;
                }
                else
                {
                    // Enforce MinResumeDuration
                    var durationSeconds = TimeSpan.FromTicks(runtimeTicks).TotalSeconds;
                    if (durationSeconds < _config.Configuration.MinResumeDurationSeconds)
                    {
                        positionTicks = 0;
                        data.Played = playedToCompletion = true;
                    }
                }
            }
            else if (positionTicks > 0 && hasRuntime && item is AudioBook)
            {
                var playbackPositionInMinutes = TimeSpan.FromTicks(positionTicks).TotalMinutes;
                var remainingTimeInMinutes = TimeSpan.FromTicks(runtimeTicks - positionTicks).TotalMinutes;

                if (playbackPositionInMinutes < _config.Configuration.MinAudiobookResume)
                {
                    // ignore progress during the beginning
                    positionTicks = 0;
                }
                else if (remainingTimeInMinutes < _config.Configuration.MaxAudiobookResume || positionTicks >= runtimeTicks)
                {
                    // mark as completed close to the end
                    positionTicks = 0;
                    data.Played = playedToCompletion = true;
                }
            }
            else if (!hasRuntime)
            {
                // If we don't know the runtime we'll just have to assume it was fully played
                data.Played = playedToCompletion = true;
                positionTicks = 0;
            }

            if (!item.SupportsPlayedStatus)
            {
                positionTicks = 0;
                data.Played = false;
            }

            if (!item.SupportsPositionTicksResume)
            {
                positionTicks = 0;
            }

            data.PlaybackPositionTicks = positionTicks;

            if (positionTicks > 0 || playedToCompletion)
            {
                data.LastPlayedDate = DateTime.UtcNow;
            }

            return playedToCompletion;
        }

        /// <inheritdoc />
        public void ResetPlaybackStreamSelections(User user, BaseItem item)
        {
            ArgumentNullException.ThrowIfNull(user);
            ArgumentNullException.ThrowIfNull(item);

            using var dbContext = _repository.CreateDbContext();
            var rows = dbContext.UserData
                .Where(e => e.ItemId == item.Id && e.UserId == user.Id
                            && (e.AudioStreamIndex != null || e.SubtitleStreamIndex != null))
                .ToList();

            if (rows.Count == 0)
            {
                return;
            }

            foreach (var row in rows)
            {
                row.AudioStreamIndex = null;
                row.SubtitleStreamIndex = null;
            }

            dbContext.SaveChanges();

            var cacheKey = GetCacheKey(user.Id, item.Id);
            if (_cache.TryGet(cacheKey, out var cached))
            {
                cached.AudioStreamIndex = null;
                cached.SubtitleStreamIndex = null;
                _cache.AddOrUpdate(cacheKey, cached);
            }

            item.UserData = dbContext.UserData.Where(e => e.ItemId == item.Id).AsNoTracking().ToArray();
        }

        /// <inheritdoc />
        public void ForgetCachedUserData(Guid userId, BaseItem item)
        {
            ArgumentNullException.ThrowIfNull(item);

            _cache.TryRemove(GetCacheKey(userId, item.Id));
            using var dbContext = _repository.CreateDbContext();
            item.UserData = dbContext.UserData.Where(e => e.ItemId == item.Id).AsNoTracking().ToArray();
        }

        /// <inheritdoc />
        public void ForgetCachedUserData(BaseItem item)
        {
            ArgumentNullException.ThrowIfNull(item);

            foreach (var userId in (item.UserData ?? []).Select(data => data.UserId).Distinct())
            {
                _cache.TryRemove(GetCacheKey(userId, item.Id));
            }
        }
    }
}
