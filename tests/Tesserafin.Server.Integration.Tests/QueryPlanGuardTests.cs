using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Database.Implementations;
using Tesserafin.Server.Integration.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// The guard sees the statements of a server, and recognises one that is slow in a large library.
/// </summary>
public sealed class QueryPlanGuardTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    [Fact]
    public async Task StatementOfAServer_IsChecked()
    {
        await using var context = await factory.Services.GetRequiredService<IDbContextFactory<TesserafinDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);

        await context.BaseItems.CountAsync(item => item.Tagline == "only here", TestContext.Current.CancellationToken);

        Assert.Contains(QueryPlanGuard.Plans.Reads, read => read.Contains("only here", StringComparison.Ordinal));
    }

    [Fact]
    public void TableReadAgainForEachRow_IsReported()
    {
        using var database = new MigratedSqliteDatabase();
        var plans = new QueryPlans();
        using var context = database.CreateDbContext(plans);

        _ = context.BaseItems.Count(item => context.BaseItems.Any(other => other.Tagline == item.Name));

        Assert.NotEmpty(plans.RepeatedReads);
    }
}
