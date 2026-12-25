#pragma warning disable CS1591

using System;
using System.Collections.Generic;
using Tesserafin.Controller.Entities;
using Tesserafin.Model.Querying;

namespace Tesserafin.Controller.Library;

public interface IItemPeopleService
{
    /// <summary>Looks up persisted person metadata without creating directories or items.</summary>
    /// <param name="name">The credited name.</param>
    /// <returns>The existing person, or null.</returns>
    Person? GetPerson(string name);

    /// <summary>Looks up the persisted metadata of several persons in one read.</summary>
    /// <param name="names">The credited names.</param>
    /// <returns>The existing persons, by the credited name.</returns>
    IReadOnlyDictionary<string, Person> GetPersons(IEnumerable<string> names);

    /// <summary>Expands a credit page into existing visible person records, preserving repository paging metadata.</summary>
    /// <param name="query">The credit query and optional requesting user.</param>
    /// <returns>Persisted visible people and the credit query's start and total.</returns>
    QueryResult<BaseItem> GetPeopleItems(InternalPeopleQuery query);

    /// <summary>Gets the credits of an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The people, in the order of the credits.</returns>
    IReadOnlyList<PersonInfo> GetPeople(BaseItem item);

    /// <summary>Gets the credits of several items in one read.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The people of each item, by item id. Items without credits are left out.</returns>
    IReadOnlyDictionary<Guid, IReadOnlyList<PersonInfo>> GetPeople(IEnumerable<BaseItem> items);

    IReadOnlyList<string> GetPeopleNames();

    IReadOnlyDictionary<Guid, IReadOnlyList<string>> GetPeopleNamesByItems(IReadOnlyList<Guid> itemIds, IReadOnlyList<string> personTypes);
}
