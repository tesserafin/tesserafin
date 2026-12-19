using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the AdoptionSession entity.
/// </summary>
public class AdoptionSessionConfiguration : IEntityTypeConfiguration<AdoptionSession>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<AdoptionSession> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.SourceUrl).HasMaxLength(2048);
        builder.Property(e => e.SourceServerId).HasMaxLength(128);
        builder.Property(e => e.SourceServerName).HasMaxLength(256);
        builder.Property(e => e.SourceVersion).HasMaxLength(64);
        builder.Property(e => e.PlanSha256).HasMaxLength(64);
        builder.Property(e => e.AppliedPlanSha256).HasMaxLength(64);

        // Listing is newest first, and expiry deletes by age.
        builder.HasIndex(e => e.CreatedAt);
    }
}
