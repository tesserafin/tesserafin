using System;
using System.Linq;
using Tesserafin.Controller.Collections;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Controller.TV;
using Tesserafin.Server.Core.Library;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

/// <summary>
/// Keeps the construction cycle between the library and the user views open: neither
/// <c>LibraryManager</c> nor <see cref="UserViewManager"/> takes back the dependency that used to close it.
/// </summary>
/// <remarks>
/// <see cref="UserViewManager"/> still depends on <c>ILibraryManager</c> and <c>IChannelManager</c>, one way.
/// </remarks>
public class LibraryConstructionCycleTests
{
    [Fact]
    public void LibraryManager_DoesNotTakeTheUserViewManager_PlainOrLazy()
    {
        var parameterTypes = ConstructorParameters(typeof(Tesserafin.Server.Core.Library.LibraryManager));

        Assert.DoesNotContain(typeof(IUserViewManager), parameterTypes);
        Assert.DoesNotContain(typeof(Lazy<IUserViewManager>), parameterTypes);
    }

    [Fact]
    public void UserViewManager_TakesNoneOfTheManagersItsCatalogReplaced()
    {
        var parameterTypes = ConstructorParameters(typeof(UserViewManager));

        Assert.DoesNotContain(typeof(ILiveTvManager), parameterTypes);
        Assert.DoesNotContain(typeof(ICollectionManager), parameterTypes);
        Assert.DoesNotContain(typeof(ITVSeriesManager), parameterTypes);
    }

    private static Type[] ConstructorParameters(Type type)
        => type.GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToArray();
}
