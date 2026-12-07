using System;
using System.Text.Json.Serialization;

namespace AutoTrade.Models
{
    /// <summary>
    /// Tick Data - Dữ liệu khớp lệnh từ DNSE
    /// Topic: plaintext/quotes/krx/mdds/tick/v1/roundlot/symbol/{SYMBOL}
    /// </summary>
    public class TickData
    {
        // ═══════════════════════════════════════════════════════
        // CORE FIELDS - ✅ FIXED: All fields match actual API format
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Mã chứng khoán (ex: VN30F2401)
        /// </summary>
        [JsonPropertyName("symbol")]
        public string Symbol { get; set; } = string.Empty;

        /// <summary>
        /// Giá khớp
        /// </summary>
        [JsonPropertyName("matchPrice")]
        public decimal matchPrice { get; set; }

        /// <summary>
        /// Khối lượng khớp - API trả về decimal (3.0)
        /// </summary>
        [JsonPropertyName("matchQtty")]
        public decimal MatchQttyRaw { get; set; }

        /// <summary>
        /// Khối lượng khớp (convert sang long để dễ xử lý)
        /// </summary>
        [JsonIgnore]
        public long matchVolume => (long)MatchQttyRaw;

        /// <summary>
        /// Mua/Bán chủ động - API trả về string ("SIDE_BUY", "SIDE_SELL")
        /// </summary>
        [JsonPropertyName("side")]
        public string SideRaw { get; set; } = string.Empty;

        /// <summary>
        /// Side as int (1=Buy, 2=Sell, 0=Unknown)
        /// </summary>
        [JsonIgnore]
        public int Side => SideRaw switch
        {
            "SIDE_BUY" => 1,
            "SIDE_SELL" => 2,
            _ => 0
        };

        // ═══════════════════════════════════════════════════════
        // ADDITIONAL FIELDS (optional, không dùng trong bot đơn giản)
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("isin")]
        public string? Isin { get; set; }

        [JsonPropertyName("marketId")]
        public string? MarketId { get; set; }

        [JsonPropertyName("boardId")]
        public string? BoardId { get; set; }

        [JsonPropertyName("boardIdOriginal")]
        public string? BoardIdOriginal { get; set; }

        [JsonPropertyName("tradingSessionId")]
        public string? TradingSessionId { get; set; }

        /// <summary>
        /// Tổng khối lượng giao dịch - API trả về string
        /// </summary>
        [JsonPropertyName("totalVolumeTraded")]
        public string? TotalVolumeTradedRaw { get; set; }

        [JsonIgnore]
        public long TotalVolumeTraded
        {
            get
            {
                if (long.TryParse(TotalVolumeTradedRaw, out long result))
                    return result;
                return 0;
            }
        }

        /// <summary>
        /// Tổng giá trị giao dịch
        /// </summary>
        [JsonPropertyName("grossTradeAmount")]
        public decimal GrossTradeAmount { get; set; }

        // ═══════════════════════════════════════════════════════
        // TIMESTAMP
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Timestamp từ server - API trả về ISO 8601 format
        /// </summary>
        [JsonPropertyName("sendingTime")]
        public DateTime? SendingTime { get; set; }

        /// <summary>
        /// Timestamp khi nhận message (set by MqttService)
        /// </summary>
        [JsonIgnore]
        public DateTime? ReceivedTime { get; set; }

        /// <summary>
        /// Timestamp chính (ưu tiên SendingTime, fallback ReceivedTime)
        /// </summary>
        [JsonIgnore]
        public DateTime timestamp
        {
            get => SendingTime ?? ReceivedTime ?? DateTime.Now;
            set => ReceivedTime = value;
        }

        // ═══════════════════════════════════════════════════════
        // HELPER PROPERTIES
        // ═══════════════════════════════════════════════════════

        [JsonIgnore]
        public string SideName => Side switch
        {
            1 => "BUY",
            2 => "SELL",
            _ => "UNKNOWN"
        };

        [JsonIgnore]
        public string SideIndicator => Side switch
        {
            1 => "🟢",
            2 => "🔴",
            _ => "⚪"
        };

        [JsonIgnore]
        public decimal MatchValue => matchPrice * matchVolume;

        [JsonIgnore]
        public bool IsValid =>
            !string.IsNullOrEmpty(Symbol) &&
            matchPrice > 0 &&
            matchVolume > 0;

        /// <summary>
        /// Giá trung bình tích lũy trong ngày
        /// </summary>
        [JsonIgnore]
        public decimal AveragePrice => TotalVolumeTraded > 0
            ? GrossTradeAmount / TotalVolumeTraded
            : 0;

        // ═══════════════════════════════════════════════════════
        // READABLE NAMES
        // ═══════════════════════════════════════════════════════

        [JsonIgnore]
        public string MarketName => MarketId switch
        {
            "MARKET_ID_DVX" => "DVX (Derivative)",
            "MARKET_ID_STO" => "STO (HoSE Stock)",
            "MARKET_ID_STX" => "STX (HNX Listed)",
            "MARKET_ID_UPX" => "UPX (HNX UpCoM)",
            _ => MarketId ?? "Unknown"
        };

        [JsonIgnore]
        public string BoardName => BoardId switch
        {
            "BOARD_ID_G1" => "G1 (Lô chẵn)",
            "BOARD_ID_G4" => "G4 (Lô lẻ)",
            "BOARD_ID_T1" => "T1 (TT lô chẵn)",
            "BOARD_ID_T4" => "T4 (TT lô lẻ)",
            _ => BoardId ?? "Unknown"
        };

        [JsonIgnore]
        public string TradingSessionName => TradingSessionId switch
        {
            "TRADING_SESSION_ID_30" => "Continuous",
            "TRADING_SESSION_ID_10" => "ATO (Opening)",
            "TRADING_SESSION_ID_40" => "ATC (Closing)",
            _ => TradingSessionId ?? "Unknown"
        };

        // ═══════════════════════════════════════════════════════
        // DISPLAY METHODS
        // ═══════════════════════════════════════════════════════

        public override string ToString()
        {
            return $"[{timestamp:HH:mm:ss.fff}] {Symbol} | " +
                   $"{SideIndicator} {matchPrice:F2} x {matchVolume:N0} | " +
                   $"Value: {MatchValue:N0}";
        }

        public string ToDetailedString()
        {
            return $"Symbol: {Symbol} ({Isin ?? "N/A"})\n" +
                   $"Market: {MarketName}\n" +
                   $"Board: {BoardName}\n" +
                   $"Session: {TradingSessionName}\n" +
                   $"Time: {timestamp:yyyy-MM-dd HH:mm:ss.fff}\n" +
                   $"Match: {matchPrice:F2} x {matchVolume:N0} ({SideName})\n" +
                   $"Value: {MatchValue:N0}\n" +
                   $"Total Volume Today: {TotalVolumeTraded:N0}\n" +
                   $"Average Price: {AveragePrice:F2}";
        }

        public string ToCsvLine(bool includeHeader = false)
        {
            if (includeHeader)
            {
                return "Timestamp,Symbol,MatchPrice,MatchVolume,Side,MatchValue";
            }

            return $"{timestamp:yyyy-MM-dd HH:mm:ss.fff}," +
                   $"{Symbol}," +
                   $"{matchPrice}," +
                   $"{matchVolume}," +
                   $"{SideName}," +
                   $"{MatchValue}";
        }
    }

}
