using System;
using System.ComponentModel.DataAnnotations;

namespace Tesserafin.Data.Entities;

/// <summary>
/// An address of another application, told what happens on the server.
/// </summary>
/// <param name="name">What the administrator calls the application.</param>
/// <param name="url">The address.</param>
/// <param name="secret">The key that signs what is sent.</param>
public class Webhook(string name, string url, string secret)
{
    /// <summary>
    /// The longest name.
    /// </summary>
    public const int NameLength = 64;

    /// <summary>
    /// The longest address.
    /// </summary>
    public const int UrlLength = 2048;

    /// <summary>
    /// Gets the id.
    /// </summary>
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>
    /// Gets what the administrator calls the application.
    /// </summary>
    [MaxLength(NameLength)]
    public string Name { get; private set; } = name;

    /// <summary>
    /// Gets the address.
    /// </summary>
    [MaxLength(UrlLength)]
    public string Url { get; private set; } = url;

    /// <summary>
    /// Gets the key that signs what is sent. It is kept as it is, since every message needs it.
    /// </summary>
    [MaxLength(128)]
    public string Secret { get; private set; } = secret;

    /// <summary>
    /// Gets the day it was added.
    /// </summary>
    public DateTime DateCreated { get; private set; } = DateTime.UtcNow;
}
