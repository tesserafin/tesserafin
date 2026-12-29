using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tesserafin.Common.Api;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Api.Controllers;

/// <summary>
/// The settings of the metadata providers that come with the server.
/// </summary>
[Route("MetadataProviders")]
[Authorize(Policy = Policies.RequiresElevation)]
public class MetadataProvidersController : BaseTesserafinApiController
{
    private readonly IMetadataProviderSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataProvidersController"/> class.
    /// </summary>
    /// <param name="settings">The settings of the providers.</param>
    public MetadataProvidersController(IMetadataProviderSettings settings)
    {
        _settings = settings;
    }

    /// <summary>
    /// Gets the settings of the metadata providers, their API keys included.
    /// </summary>
    /// <response code="200">Settings returned.</response>
    /// <returns>The settings.</returns>
    [HttpGet("Settings")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<MetadataProviderSettings> GetMetadataProviderSettings()
        => _settings.Current;

    /// <summary>
    /// Replaces the settings of the metadata providers.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <response code="204">Settings saved.</response>
    /// <returns>A <see cref="NoContentResult"/> indicating success.</returns>
    [HttpPost("Settings")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult UpdateMetadataProviderSettings([FromBody, Required] MetadataProviderSettings settings)
    {
        _settings.Save(settings);
        return NoContent();
    }
}
