using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the AdoptionCreatedAccount entity.
/// </summary>
public class AdoptionCreatedAccountConfiguration : IEntityTypeConfiguration<AdoptionCreatedAccount>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<AdoptionCreatedAccount> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.SourceUserId).HasMaxLength(64);
        builder.Property(e => e.Name).HasMaxLength(64);
        builder.HasIndex(e => new { e.SessionId, e.SourceUserId }).IsUnique();
        builder.HasOne<AdoptionSession>().WithMany().HasForeignKey(e => e.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}
