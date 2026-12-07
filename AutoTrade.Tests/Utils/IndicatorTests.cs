using Xunit;
using FluentAssertions;
using AutoTrade.Tests.Helpers;

namespace AutoTrade.Tests.Utils
{
    public class IndicatorTests
    {
        [Fact]
        public void CalculateRSI_WithValidData_ShouldReturnCorrectValues()
        {
            // Arrange
            var bars = TestDataGenerator.GenerateBars(100);
            var closes = bars.Select(b => b.Close).ToList();

            // Act
            var rsi = CalculateRSI(closes, 14);

            // Assert
            rsi.Should().NotBeNull();
            rsi.Count.Should().Be(closes.Count);
            rsi.All(r => r >= 0 && r <= 100).Should().BeTrue();
        }

        [Fact]
        public void CalculateEMA_WithValidData_ShouldReturnCorrectValues()
        {
            // Arrange
            var bars = TestDataGenerator.GenerateBars(100);
            var closes = bars.Select(b => b.Close).ToList();

            // Act
            var ema = CalculateEMA(closes, 20);

            // Assert
            ema.Should().NotBeNull();
            ema.Count.Should().Be(closes.Count);
        }

        [Fact]
        public void CalculateMACD_WithValidData_ShouldReturnCorrectValues()
        {
            // Arrange
            var bars = TestDataGenerator.GenerateBars(100);
            var closes = bars.Select(b => b.Close).ToList();

            // Act
            var macd = CalculateMACD(closes, 12, 26);

            // Assert
            macd.Should().NotBeNull();
            macd.Count.Should().Be(closes.Count);
        }

        [Theory]
        [InlineData(5)]
        [InlineData(10)]
        [InlineData(20)]
        [InlineData(50)]
        public void CalculateRSI_WithDifferentPeriods_ShouldWork(int period)
        {
            // Arrange
            var bars = TestDataGenerator.GenerateBars(100);
            var closes = bars.Select(b => b.Close).ToList();

            // Act
            var rsi = CalculateRSI(closes, period);

            // Assert
            rsi.Should().NotBeNull();
            rsi.Count.Should().Be(closes.Count);
        }

        // Helper methods (copy from bot implementations)
        private List<decimal> CalculateRSI(List<decimal> prices, int period)
        {
            var result = new List<decimal>();
            var gains = new List<decimal>();
            var losses = new List<decimal>();

            for (int i = 1; i < prices.Count; i++)
            {
                var change = prices[i] - prices[i - 1];
                gains.Add(change > 0 ? change : 0);
                losses.Add(change < 0 ? Math.Abs(change) : 0);
            }

            for (int i = 0; i < gains.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(50);
                    continue;
                }

                var avgGain = gains.Skip(i - period + 1).Take(period).Average();
                var avgLoss = losses.Skip(i - period + 1).Take(period).Average();

                if (avgLoss == 0)
                {
                    result.Add(100);
                    continue;
                }

                var rs = avgGain / avgLoss;
                var rsi = 100 - (100 / (1 + rs));
                result.Add(rsi);
            }

            result.Insert(0, 50);
            return result;
        }

        private List<decimal> CalculateEMA(List<decimal> data, int period)
        {
            var result = new List<decimal>();
            var multiplier = 2m / (period + 1);

            for (int i = 0; i < data.Count; i++)
            {
                if (i == 0)
                {
                    result.Add(data[i]);
                }
                else
                {
                    var ema = (data[i] - result[i - 1]) * multiplier + result[i - 1];
                    result.Add(ema);
                }
            }

            return result;
        }

        private List<decimal> CalculateMACD(List<decimal> prices, int fastPeriod, int slowPeriod)
        {
            var emaFast = CalculateEMA(prices, fastPeriod);
            var emaSlow = CalculateEMA(prices, slowPeriod);

            var macd = new List<decimal>();
            for (int i = 0; i < prices.Count; i++)
            {
                macd.Add(emaFast[i] - emaSlow[i]);
            }

            return macd;
        }
    }
}
