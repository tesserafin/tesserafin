using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>
/// Configuration of the segments of a media: its intro, its credits and so on.
/// </summary>
public class MediaSegmentConfiguration : IEntityTypeConfiguration<MediaSegment>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<MediaSegment> builder)
    {
        builder.HasIndex(e => e.ItemId);
    }
}
