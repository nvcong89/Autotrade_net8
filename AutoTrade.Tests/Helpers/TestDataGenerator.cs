using AutoTrade.Models;

namespace AutoTrade.Tests.Helpers
{
    /// <summary>
    /// Generate test data for unit tests
    /// </summary>
    public static class TestDataGenerator
    {
        /// <summary>
        /// Generate bars with trend
        /// </summary>
        public static List<Bar> GenerateBars(
            int count,
            decimal startPrice = 1000m,
            TrendType trend = TrendType.Sideways,
            int barPeriodMinutes = 1)
        {
            var bars = new List<Bar>();
            var random = new Random(42); // Fixed seed for reproducibility
            var currentPrice = startPrice;
            var startTime = DateTime.Now.AddMinutes(-count * barPeriodMinutes);

            for (int i = 0; i < count; i++)
            {
                var openTime = startTime.AddMinutes(i * barPeriodMinutes);
                var closeTime = openTime.AddMinutes(barPeriodMinutes);

                // Apply trend
                var trendChange = trend switch
                {
                    TrendType.Uptrend => random.Next(1, 5),
                    TrendType.Downtrend => random.Next(-5, -1),
                    TrendType.Sideways => random.Next(-2, 3),
                    TrendType.Volatile => random.Next(-10, 11),
                    _ => 0
                };

                currentPrice += trendChange;

                var open = currentPrice;
                var high = open + random.Next(0, 10);
                var low = open - random.Next(0, 10);
                var close = low + (decimal)random.NextDouble() * (high - low);
                var volume = random.Next(100, 10000);

                bars.Add(new Bar
                {
                    OpenTime = openTime,
                    CloseTime = closeTime,
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    Volume = volume
                });

                currentPrice = close;
            }

            return bars;
        }

        /// <summary>
        /// Generate RSI oversold scenario
        /// </summary>
        public static List<Bar> GenerateRSIOversoldScenario(int count = 100)
        {
            var bars = GenerateBars(count - 20, 1000m, TrendType.Sideways);

            // Add downtrend to create oversold
            var oversoldBars = GenerateBars(20, bars.Last().Close, TrendType.Downtrend);
            bars.AddRange(oversoldBars);

            return bars;
        }

        /// <summary>
        /// Generate RSI overbought scenario
        /// </summary>
        public static List<Bar> GenerateRSIOverboughtScenario(int count = 100)
        {
            var bars = GenerateBars(count - 20, 1000m, TrendType.Sideways);

            // Add uptrend to create overbought
            var overboughtBars = GenerateBars(20, bars.Last().Close, TrendType.Uptrend);
            bars.AddRange(overboughtBars);

            return bars;
        }

        /// <summary>
        /// Generate MA crossover scenario
        /// </summary>
        public static List<Bar> GenerateMACrossoverScenario(bool goldenCross = true)
        {
            var bars = GenerateBars(50, 1000m, TrendType.Sideways);

            // Add trend to trigger crossover
            var crossoverBars = GenerateBars(30, bars.Last().Close,
                goldenCross ? TrendType.Uptrend : TrendType.Downtrend);
            bars.AddRange(crossoverBars);

            return bars;
        }

        /// <summary>
        /// Generate tick data
        /// </summary>
        public static TickData GenerateTick(
            string symbol = "VN30F2512",
            decimal price = 1000m,
            long volume = 100)
        {
            return new TickData
            {
                Symbol = symbol,
                MatchPrice = price,
                MatchVolume = volume,
                BidPrice1 = price - 0.5m,
                AskPrice1 = price + 0.5m,
                BidVolume1 = volume,
                AskVolume1 = volume,
                TotalVolume = volume * 100,
                Time = DateTime.Now
            };
        }

        public enum TrendType
        {
            Uptrend,
            Downtrend,
            Sideways,
            Volatile
        }
    }
}
