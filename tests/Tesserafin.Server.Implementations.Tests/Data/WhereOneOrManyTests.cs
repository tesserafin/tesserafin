using System;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Server.Integration.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Data;

/// <summary>
/// The filter on a list of values, used by most queries on items.
/// </summary>
public sealed class WhereOneOrManyTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();
    private readonly CompiledQueries _compiled = new();
    private readonly Guid[] _ids = Enumerable.Range(0, 200).Select(_ => Guid.NewGuid()).ToArray();

    public WhereOneOrManyTests()
    {
        using var context = _database.CreateDbContext();
        context.BaseItems.AddRange(_ids.Select((id, i) => new BaseItemEntity { Id = id, Type = "Film", Name = i % 2 == 0 ? null : $"film {i}" }));
        context.SaveChanges();
    }

    public void Dispose() => _database.Dispose();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(20)]
    [InlineData(90)]
    public void OtherValues_UseTheSameCompiledQuery(int count)
    {
        Assert.Equal(_ids.Take(count).Order(), Find(_ids.Take(count).ToArray()));
        var compiled = _compiled.Count;

        Assert.Equal(_ids.Skip(100).Take(count).Order(), Find(_ids.Skip(100).Take(count).ToArray()));

        Assert.Equal(compiled, _compiled.Count);
    }

    [Fact]
    public void NoValue_FindsNothing()
        => Assert.Empty(Find([]));

    [Fact]
    public void Text_IsComparedByValue()
    {
        using var context = _database.CreateDbContext();

        Assert.Equal(_ids[1], context.BaseItems.WhereOneOrMany(["film 1"], e => e.Name).Single().Id);
        Assert.Equal(2, context.BaseItems.WhereOneOrMany(["film 1", "film 3", "film 4"], e => e.Name).Count());
    }

    private Guid[] Find(Guid[] ids)
    {
        using var context = _database.CreateDbContext(_compiled);
        return context.BaseItems.WhereOneOrMany(ids, e => e.Id).Select(e => e.Id).AsEnumerable().Order().ToArray();
    }

    private sealed class CompiledQueries : IQueryExpressionInterceptor
    {
        private int _count;

        public int Count => _count;

        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
        {
            Interlocked.Increment(ref _count);
            return queryExpression;
        }
    }
}
