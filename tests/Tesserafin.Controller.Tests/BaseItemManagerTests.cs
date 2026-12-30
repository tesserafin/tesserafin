using System;
using Moq;
using Tesserafin.Controller.Channels;
using Tesserafin.Controller.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests
{
    public class BaseItemManagerTests
    {
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void ChannelItem_FetchersFollowTheInjectedChannelManager(bool displaysMediaSources, bool expected)
        {
            var item = new Book { ChannelId = Guid.NewGuid() };
            var channelManager = new Mock<IChannelManager>(MockBehavior.Strict);
            channelManager.Setup(c => c.EnableMediaSourceDisplay(item)).Returns(displaysMediaSources);

            var baseItemManager = new Tesserafin.Controller.BaseItemManager.BaseItemManager(new Lazy<IChannelManager>(() => channelManager.Object));

            Assert.Equal(expected, baseItemManager.UsesFetchers(item));
        }

        [Fact]
        public void LibraryItem_NeverResolvesTheChannelManager()
        {
            var channelManager = new Lazy<IChannelManager>(() => throw new InvalidOperationException("resolved"));

            Assert.True(new Tesserafin.Controller.BaseItemManager.BaseItemManager(channelManager).UsesFetchers(new Book()));
            Assert.False(channelManager.IsValueCreated);
        }
    }
}
