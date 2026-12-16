using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>Scopes each track choice to the lifetime of the viewer and series.</summary>
public sealed class SeriesTrackPreferenceConfiguration : IEntityTypeConfiguration<SeriesTrackPreference>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SeriesTrackPreference> builder)
    {
        builder.HasKey(p => new { p.UserId, p.SeriesId, p.IsSubtitle });
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<BaseItemEntity>().WithMany().HasForeignKey(p => p.SeriesId).OnDelete(DeleteBehavior.Cascade);
    }
}
