using System.ComponentModel.DataAnnotations;
using Tesserafin.Data.Entities;

namespace Tesserafin.Api.Models.WebhookDtos;

/// <summary>
/// An application to tell what happens on the server.
/// </summary>
public class CreateWebhookDto
{
    /// <summary>
    /// Gets or sets what to call it.
    /// </summary>
    [Required]
    [StringLength(Webhook.NameLength)]
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets its address, which starts with <c>http://</c> or <c>https://</c>.
    /// </summary>
    [Required]
    [StringLength(Webhook.UrlLength)]
    public required string Url { get; set; }
}
