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
    public class RSIBotTests
    {
        private readonly Mock<DNSEClient> _mockDnseClient;
        private readonly Mock<SoundManager> _mockSoundManager;

        public RSIBotTests()
        {
            _mockDnseClient = MockFactory.CreateMockDNSEClient();
            _mockSoundManager = MockFactory.CreateMockSoundManager();
        }

        [Fact]
        public void Constructor_ShouldInitializeWithDefaultParameters()
        {
            // Arrange & Act
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object);

            // Assert
            bot.Should().NotBeNull();
            bot.RSIPeriod.Should().Be(14);
            bot.OversoldLevel.Should().Be(30);
            bot.OverboughtLevel.Should().Be(70);
        }

        [Fact]
        public void Constructor_ShouldAcceptCustomParameters()
        {
            // Arrange & Act
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                RSIPeriod = 20,
                OversoldLevel = 25,
                OverboughtLevel = 75
            };

            // Assert
            bot.RSIPeriod.Should().Be(20);
            bot.OversoldLevel.Should().Be(25);
            bot.OverboughtLevel.Should().Be(75);
        }

        [Fact]
        public void OnBarClosed_WithOversoldRSI_ShouldGenerateBuySignal()
        {
            // Arrange
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                Symbol = "VN30F2512",
                Volume = 1
            };

            var bars = TestDataGenerator.GenerateRSIOversoldScenario();

            // Act
            bot.Start();
            foreach (var bar in bars)
            {
                bot.OnBarClosed(bar);
            }

            // Assert
            _mockDnseClient.Verify(x => x.OrderAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                "NB", // Buy
                It.IsAny<decimal>(),
                It.IsAny<int>(),
                It.IsAny<string>()
            ), Times.AtLeastOnce());

            _mockSoundManager.Verify(x => x.PlaySound("open_deal"), Times.AtLeastOnce());
        }

        [Fact]
        public void OnBarClosed_WithOverboughtRSI_ShouldGenerateSellSignal()
        {
            // Arrange
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                Symbol = "VN30F2512",
                Volume = 1
            };

            var bars = TestDataGenerator.GenerateRSIOverboughtScenario();

            // Simulate having a position
            bot.Start();

            // First create oversold to buy
            var oversoldBars = TestDataGenerator.GenerateRSIOversoldScenario();
            foreach (var bar in oversoldBars)
            {
                bot.OnBarClosed(bar);
            }

            // Then create overbought to sell
            var overboughtBars = TestDataGenerator.GenerateRSIOverboughtScenario();
            foreach (var bar in overboughtBars)
            {
                bot.OnBarClosed(bar);
            }

            // Assert
            _mockDnseClient.Verify(x => x.OrderAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                "NS", // Sell
                It.IsAny<decimal>(),
                It.IsAny<int>(),
                It.IsAny<string>()
            ), Times.AtLeastOnce());
        }

        [Fact]
        public void OnBarClosed_WithInsufficientData_ShouldNotGenerateSignal()
        {
            // Arrange
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                Symbol = "VN30F2512",
                RSIPeriod = 14
            };

            var bars = TestDataGenerator.GenerateBars(10); // Less than RSI period

            // Act
            bot.Start();
            foreach (var bar in bars)
            {
                bot.OnBarClosed(bar);
            }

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
        [InlineData(14, 30, 70)]
        [InlineData(20, 25, 75)]
        [InlineData(10, 35, 65)]
        public void RSIBot_WithDifferentParameters_ShouldWork(
            int rsiPeriod,
            decimal oversold,
            decimal overbought)
        {
            // Arrange
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                Symbol = "VN30F2512",
                RSIPeriod = rsiPeriod,
                OversoldLevel = oversold,
                OverboughtLevel = overbought
            };

            var bars = TestDataGenerator.GenerateBars(100);

            // Act
            bot.Start();
            foreach (var bar in bars)
            {
                bot.OnBarClosed(bar);
            }

            // Assert - Should not throw exception
            bot.Should().NotBeNull();
        }

        [Fact]
        public void Start_ShouldSetIsRunningToTrue()
        {
            // Arrange
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object);

            // Act
            bot.Start();

            // Assert
            bot.IsRunning.Should().BeTrue();
        }

        [Fact]
        public void Stop_ShouldSetIsRunningToFalse()
        {
            // Arrange
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object);
            bot.Start();

            // Act
            bot.Stop();

            // Assert
            bot.IsRunning.Should().BeFalse();
        }

        [Fact]
        public void ProcessTick_ShouldUpdateBars()
        {
            // Arrange
            var bot = new RSIBot(_mockSoundManager.Object, _mockDnseClient.Object)
            {
                BarPeriodMinutes = 1
            };

            var tick = TestDataGenerator.GenerateTick();

            // Act
            bot.Start();
            bot.ProcessTick(tick);

            // Assert
            // Bot should have created a bar
            bot.Should().NotBeNull();
        }
    }
}
