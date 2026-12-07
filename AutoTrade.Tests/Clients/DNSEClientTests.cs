using Xunit;
using FluentAssertions;
using AutoTrade.Clients;
using AutoTrade.Tests.Helpers;

namespace AutoTrade.Tests.Clients
{
    public class DNSEClientTests
    {
        [Fact]
        public void Constructor_ShouldInitializeClient()
        {
            // Arrange & Act
            var client = new DNSEClient();

            // Assert
            client.Should().NotBeNull();
        }

        [Fact]
        public async Task GetBarsAsync_WithValidParameters_ShouldReturnBars()
        {
            // Arrange
            var client = new DNSEClient
            {
                Token = "test_token" // Mock token
            };

            // Act
            var bars = await client.GetBarsAsync("VN30F2512", "1m", 1, "derivative");

            // Assert
            // This will fail without real API, but shows the test structure
            bars.Should().NotBeNull();
        }

        [Theory]
        [InlineData("1m")]
        [InlineData("5m")]
        [InlineData("15m")]
        [InlineData("1h")]
        [InlineData("1d")]
        public async Task GetBarsAsync_WithDifferentTimeframes_ShouldWork(string timeframe)
        {
            // Arrange
            var client = new DNSEClient
            {
                Token = "test_token"
            };

            // Act
            var bars = await client.GetBarsAsync("VN30F2512", timeframe, 1, "derivative");

            // Assert
            // Test structure
            bars.Should().NotBeNull();
        }
    }
}
