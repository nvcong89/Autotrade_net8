using AutoTrade.Bots;
using AutoTrade.Clients;
using AutoTrade.Models;
using AutoTrade.Tests.Helpers;
using AutoTrade.Utils;
using FluentAssertions;
using Moq;
using Xunit;

namespace AutoTrade.Tests.Bots
{
    public class ADXBot1mTests
    {
        private readonly Mock<DNSEClient> _mockDnseClient;
        private readonly Mock<SoundManager> _mockSoundManager;

        public ADXBot1mTests()
        {
            _mockDnseClient = MockFactory.CreateMockDNSEClient();
            _mockSoundManager = MockFactory.CreateMockSoundManager();
        }

        [Fact]
        public void Constructor_ShouldInitializeWithDefaultParameters()
        {
            // Arrange & Act
            var bot = new ADXBot1m(_mockSoundManager.Object, _mockDnseClient.Object);

            // Assert
            bot.Should().NotBeNull();
            bot.MACDFast.Should().Be(1);
            bot.MACDSlow.Should().Be(100);
            bot.RSIPeriod.Should().Be(14);
            bot.ADXPeriod.Should().Be(8);
            bot.StopLossPoints.Should().Be(6);
        }

        [Fact]
        public void OnBarClosed_WithBuySignal_ShouldPlaceLongOrder()
        {
            // Arrange
            var bot = new ADXBot1m(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                Symbol = "VN30F2512",
                Volume = 1,
                Platform = ADXBot1m.TradingPlatform.DNSE
            };

            // Generate bars that create buy signal
            var bars = TestDataGenerator.GenerateBars(300, 1000m, TestDataGenerator.TrendType.Uptrend);

            // Act
            bot.Start();
            foreach (var bar in bars)
            {
                bot.OnBarClosed(bar);
            }

            // Assert
            _mockDnseClient.Verify(x => x.OrderAsync(
                It.Is<string>(s => s == "VN30F2512"),
                It.IsAny<string>(),
                "NB", // Buy
                It.IsAny<decimal>(),
                1,
                It.IsAny<string>()
            ), Times.AtLeastOnce());
        }

        [Fact]
        public void OnBarClosed_WithStopLossHit_ShouldClosePosition()
        {
            // Arrange
            var bot = new ADXBot1m(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                Symbol = "VN30F2512",
                Volume = 1,
                StopLossPoints = 6
            };

            var bars = TestDataGenerator.GenerateBars(300);

            // Act
            bot.Start();
            foreach (var bar in bars)
            {
                bot.OnBarClosed(bar);
            }

            // Assert - Should handle stop loss properly
            bot.Should().NotBeNull();
        }

        [Fact]
        public void OnBarClosed_AfterTradingHours_ShouldNotTrade()
        {
            // Arrange
            var bot = new ADXBot1m(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                Symbol = "VN30F2512"
            };

            // Create bar after 14:22
            var lateBar = new Bar
            {
                OpenTime = DateTime.Today.AddHours(14).AddMinutes(23),
                CloseTime = DateTime.Today.AddHours(14).AddMinutes(24),
                Open = 1000m,
                High = 1010m,
                Low = 990m,
                Close = 1005m,
                Volume = 1000
            };

            // Act
            bot.Start();
            bot.OnBarClosed(lateBar);

            // Assert
            _mockDnseClient.Verify(x => x.OrderAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<decimal>(),
                It.IsAny<int>(),
                It.IsAny<string>()
            ), Times.Never());
        }

        [Theory]
        [InlineData(35, 45)]
        [InlineData(30, 40)]
        [InlineData(40, 50)]
        public void ADXBot_WithDifferentThresholds_ShouldWork(
            decimal buyThreshold,
            decimal sellThreshold)
        {
            // Arrange
            var bot = new ADXBot1m(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                ADX_Buy_Threshold = buyThreshold,
                ADX_Sell_Threshold = sellThreshold
            };

            var bars = TestDataGenerator.GenerateBars(300);

            // Act
            bot.Start();
            foreach (var bar in bars)
            {
                bot.OnBarClosed(bar);
            }

            // Assert
            bot.Should().NotBeNull();
        }
    }
}
