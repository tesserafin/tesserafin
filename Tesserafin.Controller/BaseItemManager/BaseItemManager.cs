using System;
using Tesserafin.Controller.Channels;
using Tesserafin.Controller.Entities;

namespace Tesserafin.Controller.BaseItemManager
{
    /// <inheritdoc />
    public class BaseItemManager : IBaseItemManager
    {
        private readonly Lazy<IChannelManager> _channelManager;

        /// <summary>
        /// Initializes a new instance of the <see cref="BaseItemManager"/> class.
        /// </summary>
        /// <param name="channelManager">The channel manager, deferred: <see cref="IChannelManager"/> reaches this manager
        /// through <c>IDtoService -&gt; IProviderManager</c>.</param>
        public BaseItemManager(Lazy<IChannelManager> channelManager)
        {
            _channelManager = channelManager;
        }

        /// <inheritdoc />
        public bool UsesFetchers(BaseItem item)
            => item is Channel
                || item.SourceType != SourceType.Channel
                || !item.GetEnableMediaSourceDisplay(_channelManager.Value);
    }
}
