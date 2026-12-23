using System;
using Tesserafin.Model.Dto;

namespace Tesserafin.Model.Querying
{
    /// <summary>
    /// The theme songs or videos of an item.
    /// </summary>
    public class ThemeMediaResult : QueryResult<BaseItemDto>
    {
        /// <summary>
        /// Gets or sets the owner id.
        /// </summary>
        /// <value>The owner id.</value>
        public Guid OwnerId { get; set; }
    }
}
