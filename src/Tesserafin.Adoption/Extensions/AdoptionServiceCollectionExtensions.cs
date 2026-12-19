using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tesserafin.Controller.Adoption;

namespace Tesserafin.Adoption.Extensions;

/// <summary>
/// Jellyfin import extensions for <see cref="IServiceCollection"/>.
/// </summary>
public static class AdoptionServiceCollectionExtensions
{
    /// <summary>
    /// Adds the Jellyfin import service. The <c>Adoption</c> named HTTP client is registered by the host.
    /// </summary>
    /// <param name="services">The service collection.</param>
    public static void AddAdoptionServices(this IServiceCollection services)
    {
        services.TryAddSingleton(System.TimeProvider.System);
        services.AddSingleton<IJellyfinAdoptionService, JellyfinAdoptionService>();
    }
}
