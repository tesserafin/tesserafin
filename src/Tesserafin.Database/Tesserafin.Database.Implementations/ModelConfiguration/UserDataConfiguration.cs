using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the UserData entity.
/// </summary>
public class UserDataConfiguration : IEntityTypeConfiguration<UserData>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<UserData> builder)
    {
        builder.HasKey(d => new { d.ItemId, d.UserId, d.CustomDataKey });
        builder.HasIndex(d => new { d.UserId, d.Played, d.ItemId });
        builder.HasIndex(d => new { d.UserId, d.IsFavorite, d.ItemId });
        // what a user can resume
        builder.HasIndex(d => d.UserId).HasFilter("\"PlaybackPositionTicks\" > 0");
        builder.HasOne(e => e.Item).WithMany(e => e.UserData);
    }
}
