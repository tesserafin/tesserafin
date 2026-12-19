using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the AdoptionJournalRecord entity.
/// </summary>
public class AdoptionJournalRecordConfiguration : IEntityTypeConfiguration<AdoptionJournalRecord>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<AdoptionJournalRecord> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.SourceUserId).HasMaxLength(64);
        builder.Property(e => e.SourceItemId).HasMaxLength(64);

        // One row per record and session: a resumed apply skips what is journaled.
        builder.HasIndex(e => new { e.SessionId, e.SourceUserId, e.SourceItemId }).IsUnique();
        builder.HasOne<AdoptionSession>().WithMany().HasForeignKey(e => e.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}
