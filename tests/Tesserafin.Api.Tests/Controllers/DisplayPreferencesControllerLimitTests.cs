using System;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Api.Constants;
using Tesserafin.Api.Controllers;
using Tesserafin.Controller;
using Tesserafin.Data.Entities;
using Tesserafin.Model.Dto;
using Xunit;

namespace Tesserafin.Api.Tests.Controllers;

/// <summary>
/// Pins the size limits on custom display preferences, where clients such as the Theme Studio
/// store whole documents.
/// </summary>
public sealed class DisplayPreferencesControllerLimitTests
{
    private const string Client = "tesserafin";

    [Fact]
    public void Update_ValueAtTheLimit_IsStored()
    {
        var (result, manager) = Update(dto => dto.CustomPrefs["studio"] = new string('a', DisplayPreferencesController.MaxCustomPrefValueLength));

        Assert.IsType<NoContentResult>(result);
        manager.Verify(x => x.UpdateDisplayPreferences(It.IsAny<DisplayPreferences>()), Times.Once);
    }

    [Fact]
    public void Update_ValueOverTheLimit_IsRefusedAndNothingIsStored()
    {
        var (result, manager) = Update(dto => dto.CustomPrefs["studio"] = new string('a', DisplayPreferencesController.MaxCustomPrefValueLength + 1));

        Assert.IsType<BadRequestObjectResult>(result);
        AssertNothingStored(manager);
    }

    [Fact]
    public void Update_KeyOverTheLimit_IsRefused()
    {
        var (result, manager) = Update(dto => dto.CustomPrefs[new string('k', DisplayPreferencesController.MaxCustomPrefKeyLength + 1)] = "x");

        Assert.IsType<BadRequestObjectResult>(result);
        AssertNothingStored(manager);
    }

    [Fact]
    public void Update_TooManyEntries_IsRefused()
    {
        var (result, manager) = Update(dto =>
        {
            for (var i = 0; i <= DisplayPreferencesController.MaxCustomPrefs; i++)
            {
                dto.CustomPrefs["pref" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = "x";
            }
        });

        Assert.IsType<BadRequestObjectResult>(result);
        AssertNothingStored(manager);
    }

    private static void AssertNothingStored(Mock<IDisplayPreferencesManager> manager)
    {
        manager.Verify(x => x.UpdateDisplayPreferences(It.IsAny<DisplayPreferences>()), Times.Never);
        manager.Verify(x => x.UpdateItemDisplayPreferences(It.IsAny<ItemDisplayPreferences>()), Times.Never);
        manager.Verify(
            x => x.SetCustomItemDisplayPreferences(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<System.Collections.Generic.Dictionary<string, string?>>()),
            Times.Never);
    }

    private static (ActionResult Result, Mock<IDisplayPreferencesManager> Manager) Update(Action<DisplayPreferencesDto> fill)
    {
        var userId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        var manager = new Mock<IDisplayPreferencesManager>();
        manager
            .Setup(x => x.GetDisplayPreferences(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>()))
            .Returns(new DisplayPreferences(userId, itemId, Client));
        manager
            .Setup(x => x.GetItemDisplayPreferences(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>()))
            .Returns(new ItemDisplayPreferences(userId, itemId, Client));

        var controller = new DisplayPreferencesController(manager.Object, NullLogger<DisplayPreferencesController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        new[] { new Claim(InternalClaimTypes.UserId, userId.ToString("N")) },
                        authenticationType: "Test"))
                }
            }
        };

        var dto = new DisplayPreferencesDto();
        fill(dto);

        return (controller.UpdateDisplayPreferences("theme", userId, Client, dto), manager);
    }
}
