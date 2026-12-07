using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoTrade.Models
{
    /// <summary>
    /// Order Level - Một mức giá trong order book
    /// </summary>
    public class OrderLevel
    {
        // ═══════════════════════════════════════════════════════
        // PRICE - Support JsonElement for flexible parsing
        // ═══════════════════════════════════════════════════════
        [JsonPropertyName("price")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? PriceRaw { get; set; }

        [JsonPropertyName("p")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? PRaw { get; set; }

        /// <summary>
        /// Giá (với fallback và type conversion)
        /// </summary>
        [JsonIgnore]
        public decimal PriceValue
        {
            get
            {
                var raw = PriceRaw ?? PRaw;
                if (raw == null || raw.Value.ValueKind == JsonValueKind.Null) return 0;

                try
                {
                    return raw.Value.ValueKind switch
                    {
                        JsonValueKind.Number => raw.Value.GetDecimal(),
                        JsonValueKind.String => decimal.TryParse(raw.Value.GetString(), out var d) ? d : 0,
                        _ => 0
                    };
                }
                catch
                {
                    return 0;
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // QUANTITY - Support JsonElement for flexible parsing
        // ═══════════════════════════════════════════════════════
        [JsonPropertyName("qtty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? QttyRaw { get; set; }

        [JsonPropertyName("q")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? QRaw { get; set; }

        /// <summary>
        /// Khối lượng (với fallback và type conversion)
        /// </summary>
        [JsonIgnore]
        public long Quantity
        {
            get
            {
                var raw = QttyRaw ?? QRaw;
                if (raw == null || raw.Value.ValueKind == JsonValueKind.Null) return 0;

                try
                {
                    return raw.Value.ValueKind switch
                    {
                        JsonValueKind.Number => raw.Value.TryGetInt64(out var l) ? l : (long)raw.Value.GetDouble(),
                        JsonValueKind.String => long.TryParse(raw.Value.GetString(), out var l) ? l : 0,
                        _ => 0
                    };
                }
                catch
                {
                    return 0;
                }
            }
        }

        public OrderLevel() { }

        public OrderLevel(decimal price, long quantity)
        {
            try
            {
                PriceRaw = JsonDocument.Parse(price.ToString()).RootElement;
                QttyRaw = JsonDocument.Parse(quantity.ToString()).RootElement;
            }
            catch
            {
                // Fallback: leave as null
            }
        }

        public override string ToString()
        {
            return $"{PriceValue:F2} x {Quantity:N0}";
        }
    }

    /// <summary>
    /// Top Price Data - Order Book từ DNSE
    /// Topic: plaintext/quotes/krx/mdds/topprice/v1/roundlot/symbol/{SYMBOL}
    /// </summary>
    public class TopPriceData
    {
        [JsonPropertyName("symbol")]
        public string Symbol { get; set; } = string.Empty;

        [JsonPropertyName("sendingTime")]
        public string? SendingTime { get; set; }

        [JsonPropertyName("time")]
        public string? Time { get; set; }

        [JsonIgnore]
        public string TimeDisplay => Time ?? SendingTime ?? string.Empty;

        [JsonPropertyName("timestamp")]
        public DateTime Timestamp { get; set; }

        // ═══════════════════════════════════════════════════════
        // BID SIDE (Mua) - với fallback aliases
        // ═══════════════════════════════════════════════════════
        [JsonPropertyName("bid")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OrderLevel>? Bid { get; set; }

        [JsonPropertyName("bids")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OrderLevel>? Bids { get; set; }

        /// <summary>
        /// Danh sách bid levels (với fallback)
        /// </summary>
        [JsonIgnore]
        public List<OrderLevel> BidLevels => Bid ?? Bids ?? new List<OrderLevel>();

        // ═══════════════════════════════════════════════════════
        // ASK SIDE (Bán) - với fallback aliases
        // ═══════════════════════════════════════════════════════
        [JsonPropertyName("offer")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OrderLevel>? Offer { get; set; }

        [JsonPropertyName("offers")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OrderLevel>? Offers { get; set; }

        [JsonPropertyName("ask")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OrderLevel>? Ask { get; set; }

        [JsonPropertyName("asks")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<OrderLevel>? Asks { get; set; }

        /// <summary>
        /// Danh sách ask levels (với fallback)
        /// </summary>
        [JsonIgnore]
        public List<OrderLevel> AskLevels => Offer ?? Offers ?? Ask ?? Asks ?? new List<OrderLevel>();

        // ═══════════════════════════════════════════════════════
        // TOTAL QUANTITIES - Using JsonElement
        // ═══════════════════════════════════════════════════════
        [JsonPropertyName("totalBidQtty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TotalBidQttyRaw { get; set; }

        [JsonPropertyName("totalBidQty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TotalBidQtyRaw { get; set; }

        [JsonPropertyName("tbq")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TbqRaw { get; set; }

        [JsonPropertyName("totalOfferQtty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TotalOfferQttyRaw { get; set; }

        [JsonPropertyName("totalAskQty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TotalAskQtyRaw { get; set; }

        [JsonPropertyName("taq")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TaqRaw { get; set; }

        /// <summary>
        /// Convert JsonElement to long
        /// </summary>
        private long ConvertToLong(JsonElement? raw)
        {
            if (raw == null || raw.Value.ValueKind == JsonValueKind.Null) return 0;

            try
            {
                return raw.Value.ValueKind switch
                {
                    JsonValueKind.Number => raw.Value.TryGetInt64(out var l) ? l : (long)raw.Value.GetDouble(),
                    JsonValueKind.String => long.TryParse(raw.Value.GetString(), out var l) ? l : 0,
                    _ => 0
                };
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Tổng khối lượng BID (với fallback)
        /// </summary>
        [JsonIgnore]
        public long TotalBidQuantity
        {
            get
            {
                // Try raw values first
                var raw = TotalBidQttyRaw ?? TotalBidQtyRaw ?? TbqRaw;
                if (raw != null)
                {
                    var converted = ConvertToLong(raw);
                    if (converted > 0) return converted;
                }

                // Fallback to calculated sum
                return BidLevels.Sum(x => x.Quantity);
            }
        }

        /// <summary>
        /// Tổng khối lượng ASK (với fallback)
        /// </summary>
        [JsonIgnore]
        public long TotalAskQuantity
        {
            get
            {
                // Try raw values first
                var raw = TotalOfferQttyRaw ?? TotalAskQtyRaw ?? TaqRaw;
                if (raw != null)
                {
                    var converted = ConvertToLong(raw);
                    if (converted > 0) return converted;
                }

                // Fallback to calculated sum
                return AskLevels.Sum(x => x.Quantity);
            }
        }

        // ═══════════════════════════════════════════════════════
        // CALCULATED PROPERTIES - BASIC
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Best bid price (giá mua cao nhất)
        /// </summary>
        [JsonIgnore]
        public decimal BestBidPrice => BidLevels.FirstOrDefault()?.PriceValue ?? 0;

        /// <summary>
        /// Best ask price (giá bán thấp nhất)
        /// </summary>
        [JsonIgnore]
        public decimal BestAskPrice => AskLevels.FirstOrDefault()?.PriceValue ?? 0;

        /// <summary>
        /// Best bid quantity
        /// </summary>
        [JsonIgnore]
        public long BestBidQuantity => BidLevels.FirstOrDefault()?.Quantity ?? 0;

        /// <summary>
        /// Best ask quantity
        /// </summary>
        [JsonIgnore]
        public long BestAskQuantity => AskLevels.FirstOrDefault()?.Quantity ?? 0;

        /// <summary>
        /// Spread giữa giá mua và bán tốt nhất
        /// </summary>
        [JsonIgnore]
        public decimal Spread => BestAskPrice - BestBidPrice;

        /// <summary>
        /// Mid price (giá giữa)
        /// </summary>
        [JsonIgnore]
        public decimal MidPrice => (BestBidPrice + BestAskPrice) / 2;

        /// <summary>
        /// Bid/Ask ratio (tỷ lệ mua/bán)
        /// </summary>
        [JsonIgnore]
        public decimal BidAskRatio => TotalAskQuantity > 0 ? (decimal)TotalBidQuantity / TotalAskQuantity : 0;

        /// <summary>
        /// Order book imbalance (mất cân bằng sổ lệnh)
        /// Giá trị > 0: Áp lực mua mạnh hơn
        /// Giá trị < 0: Áp lực bán mạnh hơn
        /// Range: -1.0 to +1.0
        /// </summary>
        [JsonIgnore]
        public decimal OrderBookImbalance
        {
            get
            {
                var totalVolume = TotalBidQuantity + TotalAskQuantity;
                return totalVolume > 0 ? (decimal)(TotalBidQuantity - TotalAskQuantity) / totalVolume : 0;
            }
        }

        /// <summary>
        /// Spread % so với mid price
        /// </summary>
        [JsonIgnore]
        public decimal SpreadPercent => MidPrice > 0 ? (Spread / MidPrice) * 100 : 0;

        /// <summary>
        /// Số lượng levels có data (bid side)
        /// </summary>
        [JsonIgnore]
        public int BidDepth => BidLevels.Count(x => x.Quantity > 0);

        /// <summary>
        /// Số lượng levels có data (ask side)
        /// </summary>
        [JsonIgnore]
        public int AskDepth => AskLevels.Count(x => x.Quantity > 0);

        // ═══════════════════════════════════════════════════════
        // CALCULATED PROPERTIES - ADVANCED
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Tổng volume tại N mức đầu tiên (BID)
        /// </summary>
        public long GetBidVolumeAtDepth(int depth)
        {
            return BidLevels.Take(Math.Min(depth, BidLevels.Count)).Sum(x => x.Quantity);
        }

        /// <summary>
        /// Tổng volume tại N mức đầu tiên (ASK)
        /// </summary>
        public long GetAskVolumeAtDepth(int depth)
        {
            return AskLevels.Take(Math.Min(depth, AskLevels.Count)).Sum(x => x.Quantity);
        }

        /// <summary>
        /// Imbalance tại N mức đầu tiên
        /// </summary>
        public decimal GetImbalanceAtDepth(int depth)
        {
            var bidVol = GetBidVolumeAtDepth(depth);
            var askVol = GetAskVolumeAtDepth(depth);
            var total = bidVol + askVol;
            return total > 0 ? (decimal)(bidVol - askVol) / total : 0;
        }

        /// <summary>
        /// Weighted average bid price (VWAP style)
        /// </summary>
        [JsonIgnore]
        public decimal WeightedBidPrice
        {
            get
            {
                //if (TotalBidQuantity == 0) return 0;
                var sumQuantity = BidLevels.Sum(x => x.Quantity);
                if (sumQuantity == 0) return 0;
                var sum = BidLevels.Sum(x => x.PriceValue * x.Quantity);
                return sum / sumQuantity;
            }
        }

        /// <summary>
        /// Weighted average ask price (VWAP style)
        /// </summary>
        [JsonIgnore]
        public decimal WeightedAskPrice
        {
            get
            {
                //if (TotalAskQuantity == 0) return 0;
                var sumQuantity = AskLevels.Sum(x => x.Quantity);
                if (sumQuantity == 0) return 0;
                var sum = AskLevels.Sum(x => x.PriceValue * x.Quantity);
                return sum / sumQuantity;
            }
        }

        /// <summary>
        /// Kiểm tra có "wall" (bức tường lệnh) ở bid side không
        /// Wall = 1 mức có volume gấp 3 lần trung bình
        /// </summary>
        [JsonIgnore]
        public bool HasBidWall
        {
            get
            {
                var volumes = BidLevels.Where(x => x.Quantity > 0).Select(x => x.Quantity).ToList();
                if (volumes.Count < 2) return false;
                var avgVolume = volumes.Average();
                return volumes.Any(v => v > avgVolume * 3);
            }
        }

        /// <summary>
        /// Kiểm tra có "wall" ở ask side không
        /// </summary>
        [JsonIgnore]
        public bool HasAskWall
        {
            get
            {
                var volumes = AskLevels.Where(x => x.Quantity > 0).Select(x => x.Quantity).ToList();
                if (volumes.Count < 2) return false;
                var avgVolume = volumes.Average();
                return volumes.Any(v => v > avgVolume * 3);
            }
        }

        /// <summary>
        /// Tìm mức có bid volume lớn nhất
        /// </summary>
        [JsonIgnore]
        public int MaxBidVolumeLevel
        {
            get
            {
                if (!BidLevels.Any()) return 0;
                var maxVolume = BidLevels.Max(x => x.Quantity);
                return BidLevels.FindIndex(x => x.Quantity == maxVolume) + 1;
            }
        }

        /// <summary>
        /// Tìm mức có ask volume lớn nhất
        /// </summary>
        [JsonIgnore]
        public int MaxAskVolumeLevel
        {
            get
            {
                if (!AskLevels.Any()) return 0;
                var maxVolume = AskLevels.Max(x => x.Quantity);
                return AskLevels.FindIndex(x => x.Quantity == maxVolume) + 1;
            }
        }

        /// <summary>
        /// Depth quality score (0-100)
        /// Điểm cao = thanh khoản tốt, spread hẹp, cân bằng
        /// </summary>
        [JsonIgnore]
        public decimal DepthQualityScore
        {
            get
            {
                // Spread score (0-40 points)
                var spreadScore = SpreadPercent < 0.05m ? 40 :
                                 SpreadPercent < 0.1m ? 30 :
                                 SpreadPercent < 0.2m ? 20 : 10;

                // Volume score (0-40 points)
                var totalVolume = TotalBidQuantity + TotalAskQuantity;
                var volumeScore = totalVolume > 10000 ? 40 :
                                 totalVolume > 5000 ? 30 :
                                 totalVolume > 2000 ? 20 : 10;

                // Balance score (0-20 points)
                var imbalance = Math.Abs(OrderBookImbalance);
                var balanceScore = imbalance < 0.1m ? 20 :
                                  imbalance < 0.3m ? 15 :
                                  imbalance < 0.5m ? 10 : 5;

                return spreadScore + volumeScore + balanceScore;
            }
        }

        // ═══════════════════════════════════════════════════════
        // DISPLAY METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Hiển thị order book đầy đủ
        /// </summary>
        public string ToDetailedString()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[{TimeDisplay}] {Symbol} Order Book");
            sb.AppendLine(new string('═', 70));
            sb.AppendLine($"{"Level",-6} {"Bid Price",12} {"Bid Qty",12} | {"Ask Price",12} {"Ask Qty",12}");
            sb.AppendLine(new string('─', 70));

            var maxLevels = Math.Max(BidLevels.Count, AskLevels.Count);
            for (int i = 0; i < maxLevels; i++)
            {
                var bidPrice = i < BidLevels.Count ? BidLevels[i].PriceValue : 0;
                var bidQty = i < BidLevels.Count ? BidLevels[i].Quantity : 0;
                var askPrice = i < AskLevels.Count ? AskLevels[i].PriceValue : 0;
                var askQty = i < AskLevels.Count ? AskLevels[i].Quantity : 0;

                sb.AppendLine($"{i + 1,-6} {bidPrice,12:F2} {bidQty,12:N0} | {askPrice,12:F2} {askQty,12:N0}");
            }

            sb.AppendLine(new string('─', 70));
            sb.AppendLine($"Total: {TotalBidQuantity,12:N0} | {TotalAskQuantity,12:N0}");
            sb.AppendLine($"Depth: {BidDepth} levels | {AskDepth} levels");
            sb.AppendLine($"\nSpread: {Spread:F2} ({SpreadPercent:F3}%)");
            sb.AppendLine($"Mid Price: {MidPrice:F2}");
            sb.AppendLine($"Imbalance: {OrderBookImbalance:F4} {GetImbalanceIndicator()}");
            sb.AppendLine($"Quality Score: {DepthQualityScore:F0}/100 {GetQualityIndicator()}");

            if (HasBidWall)
                sb.AppendLine($"🧱 BID WALL at level {MaxBidVolumeLevel}");
            if (HasAskWall)
                sb.AppendLine($"🧱 ASK WALL at level {MaxAskVolumeLevel}");

            return sb.ToString();
        }

        private string GetImbalanceIndicator()
        {
            if (OrderBookImbalance > 0.3m) return "🟢 STRONG BUY";
            if (OrderBookImbalance > 0.1m) return "🟢 BUY";
            if (OrderBookImbalance < -0.3m) return "🔴 STRONG SELL";
            if (OrderBookImbalance < -0.1m) return "🔴 SELL";
            return "⚪ BALANCED";
        }

        private string GetQualityIndicator()
        {
            if (DepthQualityScore >= 80) return "🟢 EXCELLENT";
            if (DepthQualityScore >= 60) return "🟡 GOOD";
            if (DepthQualityScore >= 40) return "🟠 FAIR";
            return "🔴 POOR";
        }

        public override string ToString()
        {
            return $"[{TimeDisplay}] {Symbol} | Bid: {BestBidPrice:F2}({BestBidQuantity:N0}) | " +
                   $"Ask: {BestAskPrice:F2}({BestAskQuantity:N0}) | " +
                   $"Spread: {Spread:F2} | Imbalance: {OrderBookImbalance:F4} | " +
                   $"Quality: {DepthQualityScore:F0} | Depth: {BidDepth}/{AskDepth}";
        }
    }
}
