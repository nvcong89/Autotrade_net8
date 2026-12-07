using Moq;
using AutoTrade.Clients;
using AutoTrade.Utils;
using AutoTrade.Models;

namespace AutoTrade.Tests.Helpers
{
    /// <summary>
    /// Factory for creating mock objects
    /// </summary>
    public static class MockFactory
    {
        /// <summary>
        /// Create mock DNSE client
        /// </summary>
        public static Mock<DNSEClient> CreateMockDNSEClient()
        {
            var mock = new Mock<DNSEClient>();

            // Setup common methods
            mock.Setup(x => x.ValidateTokenAsync())
                .ReturnsAsync(true);

            mock.Setup(x => x.GetBarsAsync(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<int>(),
                    It.IsAny<string>()))
                .ReturnsAsync(TestDataGenerator.GenerateBars(100));

            mock.Setup(x => x.OrderAsync(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<decimal>(),
                    It.IsAny<int>(),
                    It.IsAny<string>()))
                .ReturnsAsync(new Order
                {
                    OrderId = "TEST_ORDER_001",
                    Symbol = "VN30F2512",
                    Side = "BUY",
                    Price = 1000m,
                    Volume = 1,
                    Status = "FILLED"
                });

            return mock;
        }

        /// <summary>
        /// Create mock Entrade client
        /// </summary>
        public static Mock<EntradeClient> CreateMockEntradeClient()
        {
            var mock = new Mock<EntradeClient>();

            mock.Setup(x => x.ValidateTokenAsync())
                .ReturnsAsync(true);

            mock.Setup(x => x.PlaceOrderAsync(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<decimal>(),
                    It.IsAny<int>(),
                    It.IsAny<string>(),
                    It.IsAny<bool>()))
                .ReturnsAsync(new Order
                {
                    OrderId = "TEST_ORDER_002",
                    Symbol = "VN30F2512",
                    Side = "SELL",
                    Price = 1000m,
                    Volume = 1,
                    Status = "FILLED"
                });

            return mock;
        }

        /// <summary>
        /// Create mock SoundManager
        /// </summary>
        public static Mock<SoundManager> CreateMockSoundManager()
        {
            var mock = new Mock<SoundManager>();

            mock.Setup(x => x.PlaySound(It.IsAny<string>()));
            mock.Setup(x => x.PlayAlert());

            return mock;
        }
    }
}
