using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Api.Controllers;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.IO;
using Tesserafin.Model.Providers;
using Xunit;

namespace Tesserafin.Api.Tests.Controllers;

public class ItemLookupControllerApplyTests
{
    private readonly Series _series = new() { Id = Guid.NewGuid(), Name = "Probe" };
    private readonly Mock<IProviderManager> _providers = new();
    private readonly Mock<IItemWriteCommands> _writes = new();

    [Fact]
    public async Task ApplySearchCriteria_ReplacingASeries_FillsItsArtworkAndQueuesItsEpisodes()
    {
        await Apply(replaceExistingMetadata: true);

        _providers.Verify(p => p.RefreshSingleItem(
            _series,
            It.Is<MetadataRefreshOptions>(o => o.ReplaceAllMetadata
                && !o.ReplaceAllImages
                && o.ImageRefreshMode == MetadataRefreshMode.FullRefresh),
            It.IsAny<CancellationToken>()));
        _providers.Verify(p => p.QueueRefresh(
            _series.Id,
            It.Is<MetadataRefreshOptions>(o => o.ReplaceAllMetadata && o.SearchResult == null),
            RefreshPriority.High));
    }

    [Fact]
    public async Task ApplySearchCriteria_KeepingTheMetadataOfASeries_OnlyStoresTheIds()
    {
        await Apply(replaceExistingMetadata: false);

        Assert.Equal("123", _series.ProviderIds["TvMaze"]);
        _writes.Verify(w => w.UpdateItemAsync(_series, null, ItemUpdateType.MetadataEdit, It.IsAny<CancellationToken>()));
        _providers.VerifyNoOtherCalls();
    }

    private async Task Apply(bool replaceExistingMetadata)
    {
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>())).Returns(_series);
        var controller = new ItemLookupController(
            _providers.Object,
            Mock.Of<IRemoteSearchManager>(),
            Mock.Of<IFileSystem>(),
            library.Object,
            _writes.Object,
            NullLogger<ItemLookupController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) }
            }
        };

        var match = new RemoteSearchResult { ProviderIds = new Dictionary<string, string> { ["TvMaze"] = "123" } };
        var result = await controller.ApplySearchCriteria(_series.Id, match, false, replaceExistingMetadata);

        Assert.IsType<NoContentResult>(result);
    }
}
