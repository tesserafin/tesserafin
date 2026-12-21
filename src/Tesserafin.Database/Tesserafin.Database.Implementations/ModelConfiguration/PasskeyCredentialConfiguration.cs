using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>Ties each passkey to the lifetime of its owner and keeps credential ids unique.</summary>
public sealed class PasskeyCredentialConfiguration : IEntityTypeConfiguration<PasskeyCredential>
{
    /// <summary>The longest passkey name accepted.</summary>
    public const int NameMaxLength = 64;

    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PasskeyCredential> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.CredentialId).IsUnique();
        builder.HasIndex(p => p.UserId);
        builder.Property(p => p.Name).HasMaxLength(NameMaxLength);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
