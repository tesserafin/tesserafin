#pragma warning disable CS1591

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Data.Entities;

namespace Tesserafin.Controller.Collections
{
    public interface ICollectionManager
    {
        /// <summary>
        /// Occurs when [collection created].
        /// </summary>
        event EventHandler<CollectionCreatedEventArgs>? CollectionCreated;

        /// <summary>
        /// Occurs when [items added to collection].
        /// </summary>
        event EventHandler<CollectionModifiedEventArgs>? ItemsAddedToCollection;

        /// <summary>
        /// Occurs when [items removed from collection].
        /// </summary>
        event EventHandler<CollectionModifiedEventArgs>? ItemsRemovedFromCollection;

        /// <summary>
        /// Creates the collection.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>BoxSet wrapped in an awaitable task.</returns>
        Task<BoxSet> CreateCollectionAsync(CollectionCreationOptions options);

        /// <summary>
        /// Adds to collection.
        /// </summary>
        /// <param name="collectionId">The collection identifier.</param>
        /// <param name="itemIds">The item ids.</param>
        /// <returns><see cref="Task"/> representing the asynchronous operation.</returns>
        Task AddToCollectionAsync(Guid collectionId, IEnumerable<Guid> itemIds);

        /// <summary>
        /// Removes from collection.
        /// </summary>
        /// <param name="collectionId">The collection identifier.</param>
        /// <param name="itemIds">The item ids.</param>
        /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
        Task RemoveFromCollectionAsync(Guid collectionId, IEnumerable<Guid> itemIds);

        /// <summary>
        /// Collapses the items within box sets.
        /// </summary>
        /// <param name="items">The items.</param>
        /// <param name="user">The user.</param>
        /// <returns>IEnumerable{BaseItem}.</returns>
        IEnumerable<BaseItem> CollapseItemsWithinBoxSets(IEnumerable<BaseItem> items, User user);

        /// <summary>
        /// Gets the collections accessible to the supplied user that contain the provided item.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="itemId">The item identifier.</param>
        /// <returns>The collections containing the item.</returns>
        IEnumerable<BoxSet> GetCollectionsContainingItem(User user, Guid itemId);

        /// <summary>
        /// Gets the collection of the saga a film belongs to: the one that is made from what the film says of
        /// itself, not one that a person has put together. It does not ask who may open the collection: a film
        /// names its saga to everybody who sees the film.
        /// </summary>
        /// <param name="movie">The film.</param>
        /// <returns>The collection, or null.</returns>
        BoxSet? GetSaga(Movie movie);

        /// <summary>
        /// Gets the films of a collection, in the order the collection shows them.
        /// </summary>
        /// <param name="user">The user, who gets only the films they may see.</param>
        /// <param name="collection">The collection.</param>
        /// <returns>The films.</returns>
        IReadOnlyList<Movie> GetFilms(User user, BoxSet collection);

        /// <summary>
        /// Gets the folder where collections are stored.
        /// </summary>
        /// <param name="createIfNeeded">Will create the collection folder on the storage if set to true.</param>
        /// <returns>The folder instance referencing the collection storage.</returns>
        Task<Folder?> GetCollectionsFolder(bool createIfNeeded);
    }
}
