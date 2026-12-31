using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tesserafin.Data.Entities;

namespace Tesserafin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the <see cref="Webhook"/> entity.
/// </summary>
public class WebhookConfiguration : IEntityTypeConfiguration<Webhook>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Webhook> builder)
        => builder.Property(webhook => webhook.Id).ValueGeneratedNever();
}
