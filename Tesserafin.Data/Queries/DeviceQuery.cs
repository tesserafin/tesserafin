using System;

namespace Tesserafin.Data.Queries
{
    /// <summary>
    /// A query to retrieve devices.
    /// </summary>
    public class DeviceQuery : PaginatedQuery
    {
        /// <summary>
        /// Gets or sets the user id of the device.
        /// </summary>
        public Guid? UserId { get; set; }

        /// <summary>
        /// Gets or sets the device id.
        /// </summary>
        public string? DeviceId { get; set; }
    }
}
