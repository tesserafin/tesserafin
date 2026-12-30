using Tesserafin.Controller.Entities;

namespace Tesserafin.Controller.BaseItemManager
{
    /// <summary>
    /// The <c>BaseItem</c> manager.
    /// </summary>
    public interface IBaseItemManager
    {
        /// <summary>
        /// Tells whether metadata and images are fetched for an item. An item of a channel that is shown as a
        /// media source describes itself.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns><c>true</c> if the fetchers run for the item.</returns>
        bool UsesFetchers(BaseItem item);
    }
}
