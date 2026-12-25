#pragma warning disable CS1591

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Model.IO;
using Tesserafin.Model.Querying;

namespace Tesserafin.Server.Core.Library;

public class ItemPeopleService : IItemPeopleService
{
    private readonly IPeopleRepository _peopleRepository;
    private readonly IItemLookupService _lookup;
    private readonly IServerConfigurationManager _configuration;
    private readonly IFileSystem _files;
    private readonly IStandaloneVisibilityService _visibility;
    private readonly ILogger<ItemPeopleService> _logger;

    public ItemPeopleService(IPeopleRepository peopleRepository, IItemLookupService lookup, IServerConfigurationManager configuration, IFileSystem files, IStandaloneVisibilityService visibility, ILogger<ItemPeopleService> logger)
    {
        _peopleRepository = peopleRepository;
        _lookup = lookup;
        _configuration = configuration;
        _files = files;
        _visibility = visibility;
        _logger = logger;
    }

    public Person? GetPerson(string name) => _lookup.GetItemById<Person>(GetId(name));

    public IReadOnlyDictionary<string, Person> GetPersons(IEnumerable<string> names)
    {
        var ids = new Dictionary<string, Guid>();
        foreach (var name in names)
        {
            try
            {
                ids.TryAdd(name, GetId(name));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving person {Name}", name);
            }
        }

        var items = _lookup.GetItemsById(ids.Values);
        var persons = new Dictionary<string, Person>(ids.Count);
        foreach (var (name, id) in ids)
        {
            if (items.GetValueOrDefault(id) is Person person)
            {
                persons.Add(name, person);
            }
        }

        return persons;
    }

    public QueryResult<BaseItem> GetPeopleItems(InternalPeopleQuery query)
    {
        var result = _peopleRepository.GetPeople(query);
        var persons = GetPersons(result.Items.Select(credit => credit.Name));
        return new QueryResult<BaseItem>(
            result.StartIndex,
            result.TotalRecordCount,
            [.. result.Items
                .Select(credit => persons.GetValueOrDefault(credit.Name))
                .OfType<Person>()
                .Where(person => query.User is null || person.IsVisible(query.User, false, _visibility))]);
    }

    public IReadOnlyList<PersonInfo> GetPeople(BaseItem item) => GetPeople([item]).GetValueOrDefault(item.Id, []);

    public IReadOnlyDictionary<Guid, IReadOnlyList<PersonInfo>> GetPeople(IEnumerable<BaseItem> items)
    {
        var ids = items.Where(item => item.SupportsPeople).Select(item => item.Id).ToArray();
        return ids.Length == 0 ? new Dictionary<Guid, IReadOnlyList<PersonInfo>>() : _peopleRepository.GetPeopleByItems(ids);
    }

    public IReadOnlyList<string> GetPeopleNames()
    {
        return _peopleRepository.GetPeopleNames();
    }

    public IReadOnlyDictionary<Guid, IReadOnlyList<string>> GetPeopleNamesByItems(IReadOnlyList<Guid> itemIds, IReadOnlyList<string> personTypes)
    {
        return _peopleRepository.GetPeopleNamesByItems(itemIds, personTypes);
    }

    private Guid GetId(string name)
        => ItemIdentity.Create(
            _configuration,
            Person.GetPath(name, _files, _configuration.ApplicationPaths.PeoplePath),
            typeof(Person),
            _configuration.Configuration.EnableNormalizedItemByNameIds);
}
