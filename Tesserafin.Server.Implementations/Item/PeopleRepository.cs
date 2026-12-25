using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Extensions;
using Tesserafin.Model.Querying;

namespace Tesserafin.Server.Implementations.Item;
#pragma warning disable RS0030 // Do not use banned APIs
#pragma warning disable CA1304 // Specify CultureInfo
#pragma warning disable CA1311 // Specify a culture or use an invariant version
#pragma warning disable CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons

/// <summary>
/// Manager for handling people.
/// </summary>
/// <param name="dbProvider">Efcore Factory.</param>
/// <param name="itemTypeLookup">Items lookup service.</param>
/// <remarks>
/// Initializes a new instance of the <see cref="PeopleRepository"/> class.
/// </remarks>
public class PeopleRepository(IDbContextFactory<TesserafinDbContext> dbProvider, IItemTypeLookup itemTypeLookup) : IPeopleRepository
{
    private readonly IDbContextFactory<TesserafinDbContext> _dbProvider = dbProvider;

    /// <inheritdoc/>
    public QueryResult<PersonInfo> GetPeople(InternalPeopleQuery filter)
    {
        using var context = _dbProvider.CreateDbContext();

        // A person has one row for each type (e.g. as Actor and GuestStar), and is listed once.
        var listed = TranslateQuery(context.Peoples.AsNoTracking(), context, filter).GroupBy(e => e.CleanName).Select(g => g.Min(e => e.Id));
        var people = context.Peoples.AsNoTracking().Where(p => listed.Contains(p.Id)).OrderBy(e => e.CleanName);

        var start = Math.Max(filter.StartIndex ?? 0, 0);
        var page = start > 0 ? people.Skip(start) : people;
        if (filter.Limit > 0)
        {
            page = page.Take(filter.Limit);
        }

        var items = page.AsEnumerable().Select(person => Map(person, null)).ToArray();
        return new QueryResult<PersonInfo>
        {
            StartIndex = start,
            TotalRecordCount = start > 0 || filter.Limit > 0 ? people.Count() : items.Length,
            Items = items,
        };
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<Guid, IReadOnlyList<PersonInfo>> GetPeopleByItems(IReadOnlyCollection<Guid> itemIds)
    {
        using var context = _dbProvider.CreateDbContext();
        return context.PeopleBaseItemMap
            .AsNoTracking()
            .WhereOneOrMany([.. itemIds], credit => credit.ItemId)
            .OrderBy(credit => credit.ListOrder)
            .Select(credit => new { Credit = credit, Person = credit.People })
            .AsEnumerable()
            .GroupBy(e => e.Credit.ItemId)
            .ToDictionary(credits => credits.Key, credits => (IReadOnlyList<PersonInfo>)[.. credits.Select(e => Map(e.Person, e.Credit))]);
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> GetPeopleNames()
    {
        using var context = _dbProvider.CreateDbContext();
        return context.Peoples.Select(e => e.Name).Distinct().ToArray();
    }

    /// <inheritdoc />
    public void UpdatePeople(Guid itemId, IReadOnlyList<PersonInfo> people)
    {
        foreach (var person in people)
        {
            person.Name = person.Name.Trim();
            person.Role = person.Role?.Trim() ?? string.Empty;
        }

        var names = people.Select(person => person.Name.GetCleanValue()).Distinct().ToArray();

        using var context = _dbProvider.CreateDbContext();
        using var transaction = context.Database.BeginTransaction();
        var stored = context.Peoples.WhereOneOrMany(names, person => person.CleanName).ToDictionary(person => (person.CleanName, person.PersonType));
        var credits = context.PeopleBaseItemMap.Where(credit => credit.ItemId == itemId).ToDictionary(credit => credit.PeopleId);
        var credited = new HashSet<Guid>();

        foreach (var person in people)
        {
            var cleanName = person.Name.GetCleanValue();
            var personType = person.Type.ToString();
            if (!stored.TryGetValue((cleanName, personType), out var row))
            {
                row = new People { Id = Guid.NewGuid(), Name = person.Name, CleanName = cleanName, PersonType = personType };
                stored.Add((cleanName, personType), row);
                context.Peoples.Add(row);
            }

            // One spelling for everyone: the caller goes on with the name that is stored.
            person.Name = row.Name;

            // Several metadata providers can name the same person: the first one gives the role.
            if (!credited.Add(row.Id))
            {
                continue;
            }

            if (!credits.Remove(row.Id, out var credit))
            {
                credit = new PeopleBaseItemMap { Item = null!, ItemId = itemId, People = null!, PeopleId = row.Id, Role = person.Role };
                context.PeopleBaseItemMap.Add(credit);
            }

            credit.Role = person.Role;
            credit.ListOrder = credited.Count - 1;
            credit.SortOrder = person.SortOrder;
        }

        context.PeopleBaseItemMap.RemoveRange(credits.Values);
        context.SaveChanges();
        transaction.Commit();
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<Guid, IReadOnlyList<string>> GetPeopleNamesByItems(IReadOnlyList<Guid> itemIds, IReadOnlyList<string> personTypes)
    {
        using var context = _dbProvider.CreateDbContext();
        var query = context.PeopleBaseItemMap
            .AsNoTracking()
            .Where(m => itemIds.Contains(m.ItemId));

        if (personTypes.Count > 0)
        {
            query = query.Where(m => personTypes.Contains(m.People.PersonType));
        }

        var rows = query
            .OrderBy(m => m.ListOrder)
            .Select(m => new { m.ItemId, m.People.Name })
            .ToList();

        var result = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var group in rows.GroupBy(r => r.ItemId))
        {
            var names = group
                .Select(r => r.Name)
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct()
                .ToArray();

            if (names.Length > 0)
            {
                result[group.Key] = names;
            }
        }

        return result;
    }

    private static PersonInfo Map(People person, PeopleBaseItemMap? credit)
    {
        var personInfo = new PersonInfo
        {
            Id = person.Id,
            Name = person.Name,
            Role = credit?.Role,
            SortOrder = credit?.SortOrder
        };
        if (Enum.TryParse<PersonKind>(person.PersonType, out var kind))
        {
            personInfo.Type = kind;
        }

        return personInfo;
    }

    private IQueryable<People> TranslateQuery(IQueryable<People> query, TesserafinDbContext context, InternalPeopleQuery filter)
    {
        if (filter.User is not null && filter.IsFavorite.HasValue)
        {
            var personType = itemTypeLookup.BaseItemKindNames[BaseItemKind.Person];
            var oldQuery = query;

            query = context.UserData
                .Where(u => u.Item!.Type == personType && u.IsFavorite == filter.IsFavorite && u.UserId.Equals(filter.User.Id))
                .Join(oldQuery, e => e.Item!.CleanName, e => e.CleanName, (item, person) => person)
                .Distinct()
                .AsNoTracking();
        }

        if (filter.ParentId != null)
        {
            query = query.Where(e => e.BaseItems!.Any(w => context.AncestorIds.Any(i => i.ParentItemId == filter.ParentId && i.ItemId == w.ItemId)));
        }

        if (!filter.AppearsInItemId.IsEmpty())
        {
            query = query.Where(e => e.BaseItems!.Any(w => w.ItemId.Equals(filter.AppearsInItemId)));
        }

        var queryPersonTypes = filter.PersonTypes.Where(IsValidPersonType).ToList();
        if (queryPersonTypes.Count > 0)
        {
            query = query.Where(e => queryPersonTypes.Contains(e.PersonType));
        }

        var queryExcludePersonTypes = filter.ExcludePersonTypes.Where(IsValidPersonType).ToList();

        if (queryExcludePersonTypes.Count > 0)
        {
            query = query.Where(e => !queryExcludePersonTypes.Contains(e.PersonType));
        }

        if (!string.IsNullOrWhiteSpace(filter.NameContains))
        {
            var name = filter.NameContains.GetCleanValue();
            query = query.Where(e => e.CleanName.Contains(name));
        }

        if (!string.IsNullOrWhiteSpace(filter.NameStartsWith))
        {
            var name = filter.NameStartsWith.GetCleanValue();
            query = query.Where(e => e.CleanName.StartsWith(name));
        }

        if (!string.IsNullOrWhiteSpace(filter.NameLessThan))
        {
            var name = filter.NameLessThan.GetCleanValue();
            query = query.Where(e => e.CleanName.CompareTo(name) < 0);
        }

        if (!string.IsNullOrWhiteSpace(filter.NameStartsWithOrGreater))
        {
            var name = filter.NameStartsWithOrGreater.GetCleanValue();
            query = query.Where(e => e.CleanName.CompareTo(name) >= 0);
        }

        return query;
    }

    private bool IsAlphaNumeric(string str)
    {
        if (string.IsNullOrWhiteSpace(str))
        {
            return false;
        }

        for (int i = 0; i < str.Length; i++)
        {
            if (!char.IsLetter(str[i]) && !char.IsNumber(str[i]))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsValidPersonType(string value)
    {
        return IsAlphaNumeric(value);
    }
}
