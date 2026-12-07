using System;
using System.Text.Json.Serialization;

namespace AutoTrade.Models
{
    /// <summary>
    /// OHLC (Open, High, Low, Close) data from MQTT
    /// Topic: plaintext/quotes/krx/mdds/v2/ohlc/stock/{resolution}/{symbol}
    /// </summary>
    public class OHLCData
    {
        // ═══════════════════════════════════════════════════════
        // BASIC INFO
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("symbol")]
        public string Symbol { get; set; } = string.Empty;

        [JsonPropertyName("resolution")]
        public string Resolution { get; set; } = string.Empty; // 1m, 5m, 15m, 1h, 1d

        [JsonPropertyName("timestamp")]
        public long TimestampUnix { get; set; }

        [JsonIgnore]
        public DateTime Timestamp => DateTimeOffset.FromUnixTimeMilliseconds(TimestampUnix).LocalDateTime;

        [JsonIgnore]
        public DateTime ReceivedTime { get; set; }

        // ═══════════════════════════════════════════════════════
        // OHLC VALUES
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("open")]
        public decimal Open { get; set; }

        [JsonPropertyName("high")]
        public decimal High { get; set; }

        [JsonPropertyName("low")]
        public decimal Low { get; set; }

        [JsonPropertyName("close")]
        public decimal Close { get; set; }

        [JsonPropertyName("volume")]
        public long Volume { get; set; }

        // ═══════════════════════════════════════════════════════
        // OPTIONAL FIELDS
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("value")]
        public decimal? Value { get; set; } // Trading value

        [JsonPropertyName("trades")]
        public int? TradeCount { get; set; } // Number of trades

        // ═══════════════════════════════════════════════════════
        // VALIDATION
        // ═══════════════════════════════════════════════════════

        [JsonIgnore]
        public bool IsValid =>
            !string.IsNullOrEmpty(Symbol) &&
            Open > 0 &&
            High > 0 &&
            Low > 0 &&
            Close > 0 &&
            High >= Low &&
            High >= Open &&
            High >= Close &&
            Low <= Open &&
            Low <= Close;

        // ═══════════════════════════════════════════════════════
        // CONVERSION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Convert to Bar model
        /// </summary>
        public Bar ToBar()
        {
            return new Bar
            {
                //Symbol = Symbol,
                OpenTime = Timestamp,
                Open = Open,
                High = High,
                Low = Low,
                Close = Close,
                Volume = Volume
            };
        }

        // ═══════════════════════════════════════════════════════
        // DISPLAY
        // ═══════════════════════════════════════════════════════

        public override string ToString()
        {
            return $"{Symbol} [{Resolution}] @ {Timestamp:HH:mm:ss} | " +
                   $"O:{Open:F2} H:{High:F2} L:{Low:F2} C:{Close:F2} V:{Volume:N0}";
        }
    }
}
