using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>Scopes each track choice to the lifetime of the viewer and of what the choice is for.</summary>
public sealed class TrackPreferenceConfiguration : IEntityTypeConfiguration<TrackPreference>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<TrackPreference> builder)
    {
        builder.HasKey(p => new { p.UserId, p.GroupId, p.IsSubtitle });
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<BaseItemEntity>().WithMany().HasForeignKey(p => p.GroupId).OnDelete(DeleteBehavior.Cascade);
    }
}
