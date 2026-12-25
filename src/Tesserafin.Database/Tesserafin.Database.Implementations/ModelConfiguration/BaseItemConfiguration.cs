using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>
/// Configuration for BaseItem.
/// </summary>
public class BaseItemConfiguration : IEntityTypeConfiguration<BaseItemEntity>
{
    // SQLite uses a partial index only for a query that has the same condition, written in the same way.
    private const string Listed = "\"PrimaryVersionId\" IS NULL AND (\"OwnerId\" IS NULL OR \"ExtraType\" IS NOT NULL)";

    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<BaseItemEntity> builder)
    {
        builder.HasKey(e => e.Id);
        // TODO: See rant in entity file.
        // builder.HasOne(e => e.Parent).WithMany(e => e.DirectChildren).HasForeignKey(e => e.ParentId);
        // builder.HasOne(e => e.TopParent).WithMany(e => e.AllChildren).HasForeignKey(e => e.TopParentId);
        // builder.HasOne(e => e.Season).WithMany(e => e.SeasonEpisodes).HasForeignKey(e => e.SeasonId);
        // builder.HasOne(e => e.Series).WithMany(e => e.SeriesEpisodes).HasForeignKey(e => e.SeriesId);
        builder.HasMany(e => e.Peoples);
        builder.HasMany(e => e.UserData);
        builder.HasMany(e => e.ItemValues);
        builder.HasMany(e => e.MediaStreams);
        builder.HasMany(e => e.Chapters);
        builder.HasMany(e => e.Provider);
        builder.HasMany(e => e.Parents);
        builder.HasMany(e => e.Children);
        builder.HasMany(e => e.DirectChildren).WithOne(e => e.DirectParent).HasForeignKey(e => e.ParentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(e => e.Extras).WithOne(e => e.Owner).HasForeignKey(e => e.OwnerId).OnDelete(DeleteBehavior.NoAction);
        builder.HasMany(e => e.LockedFields);
        builder.HasMany(e => e.TrailerTypes);
        builder.HasMany(e => e.Images);

        // Each index is written again at each save of an item. Add one only for a query that is slow without it.
        builder.HasIndex(e => e.Path);
        builder.HasIndex(e => e.ParentId);
        builder.HasIndex(e => e.SeriesId);
        // the extras of an item
        builder.HasIndex(e => new { e.OwnerId, e.ExtraType }).HasFilter("\"OwnerId\" IS NOT NULL");
        // the other versions of a film
        builder.HasIndex(e => e.PrimaryVersionId).HasFilter("\"PrimaryVersionId\" IS NOT NULL");
        // a page of the titles of a library, by name, and their number: the lists leave out the other versions of a title
        builder.HasIndex(e => new { e.Type, e.TopParentId, e.SortName }).HasFilter(Listed);
        // what a library holds, whatever its kind: the latest media. Also its missing episodes
        builder.HasIndex(e => new { e.TopParentId, e.Type, e.IsVirtualItem }).HasFilter(Listed);
        // the episodes of a series, in order
        builder.HasIndex(e => new { e.Type, e.SeriesPresentationUniqueKey, e.ParentIndexNumber, e.IndexNumber });
        // the page of a person, a genre or a studio
        builder.HasIndex(e => new { e.Type, e.CleanName });
        // the TV guide: one channel, and what is on now
        builder.HasIndex(e => new { e.Type, e.ChannelId, e.StartDate }).HasFilter("\"ChannelId\" IS NOT NULL");
        builder.HasIndex(e => new { e.Type, e.TopParentId, e.StartDate }).HasFilter("\"StartDate\" IS NOT NULL");

        builder.HasData(new BaseItemEntity()
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            Type = "PLACEHOLDER",
            Name = "This is a placeholder item for UserData that has been detached from its original item",
        });
    }
}
