using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoTrade.Models
{
    /// <summary>
    /// Stock Info Data - Thông tin giao dịch nước ngoài và thông tin thị trường
    /// Topic: plaintext/quotes/krx/mdds/stockinfo/v1/roundlot/symbol/{SYMBOL}
    /// </summary>
    public class StockInfoData
    {
        [JsonPropertyName("symbol")]
        public string Symbol { get; set; } = string.Empty;

        [JsonPropertyName("time")]
        public string? Time { get; set; }

        [JsonPropertyName("tradingTime")]
        public string? TradingTime { get; set; }

        [JsonIgnore]
        public string TimeDisplay => Time ?? TradingTime ?? string.Empty;

        [JsonPropertyName("timestamp")]
        public DateTime Timestamp { get; set; }

        // ═══════════════════════════════════════════════════════
        // FOREIGN TRADING - Using JsonElement
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("buyForeignQuantity")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? BuyForeignQuantityRaw { get; set; }

        [JsonPropertyName("frBuy")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? FrBuyRaw { get; set; }

        [JsonPropertyName("sellForeignQuantity")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? SellForeignQuantityRaw { get; set; }

        [JsonPropertyName("frSell")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? FrSellRaw { get; set; }

        [JsonPropertyName("room")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? RoomRaw { get; set; }

        [JsonPropertyName("buyForeignValue")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? BuyForeignValueRaw { get; set; }

        [JsonPropertyName("sellForeignValue")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? SellForeignValueRaw { get; set; }

        // ═══════════════════════════════════════════════════════
        // CONVERSION HELPERS
        // ═══════════════════════════════════════════════════════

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
        /// Convert JsonElement to nullable long
        /// </summary>
        private long? ConvertToNullableLong(JsonElement? raw)
        {
            if (raw == null || raw.Value.ValueKind == JsonValueKind.Null) return null;

            try
            {
                return raw.Value.ValueKind switch
                {
                    JsonValueKind.Number => raw.Value.TryGetInt64(out var l) ? l : (long)raw.Value.GetDouble(),
                    JsonValueKind.String => long.TryParse(raw.Value.GetString(), out var l) ? l : (long?)null,
                    _ => null
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Convert JsonElement to decimal
        /// </summary>
        private decimal ConvertToDecimal(JsonElement? raw)
        {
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

        /// <summary>
        /// Convert JsonElement to nullable decimal
        /// </summary>
        private decimal? ConvertToNullableDecimal(JsonElement? raw)
        {
            if (raw == null || raw.Value.ValueKind == JsonValueKind.Null) return null;

            try
            {
                return raw.Value.ValueKind switch
                {
                    JsonValueKind.Number => raw.Value.GetDecimal(),
                    JsonValueKind.String => decimal.TryParse(raw.Value.GetString(), out var d) ? d : (decimal?)null,
                    _ => null
                };
            }
            catch
            {
                return null;
            }
        }

        // ═══════════════════════════════════════════════════════
        // FOREIGN TRADING PROPERTIES
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Foreign Buy (với fallback và type conversion)
        /// </summary>
        [JsonIgnore]
        public long ForeignBuy => ConvertToLong(BuyForeignQuantityRaw ?? FrBuyRaw);

        /// <summary>
        /// Foreign Sell (với fallback và type conversion)
        /// </summary>
        [JsonIgnore]
        public long ForeignSell => ConvertToLong(SellForeignQuantityRaw ?? FrSellRaw);

        /// <summary>
        /// Room còn lại cho nhà đầu tư nước ngoài
        /// </summary>
        [JsonIgnore]
        public long? Room => ConvertToNullableLong(RoomRaw);

        /// <summary>
        /// Foreign Buy Value (giá trị mua)
        /// </summary>
        [JsonIgnore]
        public decimal? ForeignBuyValue => ConvertToNullableDecimal(BuyForeignValueRaw);

        /// <summary>
        /// Foreign Sell Value (giá trị bán)
        /// </summary>
        [JsonIgnore]
        public decimal? ForeignSellValue => ConvertToNullableDecimal(SellForeignValueRaw);

        // ═══════════════════════════════════════════════════════
        // PRICE INFO - Using JsonElement
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("lastPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? LastPriceRaw { get; set; }

        [JsonPropertyName("matchPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? MatchPriceRaw { get; set; }

        [JsonIgnore]
        public decimal? LastPrice => ConvertToNullableDecimal(LastPriceRaw);

        [JsonIgnore]
        public decimal? MatchPrice => ConvertToNullableDecimal(MatchPriceRaw);

        [JsonIgnore]
        public decimal? CurrentPrice => LastPrice ?? MatchPrice;

        [JsonPropertyName("openPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? OpenPriceRaw { get; set; }

        [JsonIgnore]
        public decimal? OpenPrice => ConvertToNullableDecimal(OpenPriceRaw);

        [JsonPropertyName("highPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? HighPriceRaw { get; set; }

        [JsonPropertyName("highestPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? HighestPriceRaw { get; set; }

        [JsonIgnore]
        public decimal? HighPrice => ConvertToNullableDecimal(HighPriceRaw ?? HighestPriceRaw);

        [JsonPropertyName("lowPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? LowPriceRaw { get; set; }

        [JsonPropertyName("lowestPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? LowestPriceRaw { get; set; }

        [JsonIgnore]
        public decimal? LowPrice => ConvertToNullableDecimal(LowPriceRaw ?? LowestPriceRaw);

        [JsonPropertyName("closePrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? ClosePriceRaw { get; set; }

        [JsonIgnore]
        public decimal? ClosePrice => ConvertToNullableDecimal(ClosePriceRaw);

        [JsonPropertyName("referencePrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? ReferencePriceRaw { get; set; }

        [JsonIgnore]
        public decimal? ReferencePrice => ConvertToNullableDecimal(ReferencePriceRaw);

        [JsonPropertyName("ceilingPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? CeilingPriceRaw { get; set; }

        [JsonPropertyName("highLimitPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? HighLimitPriceRaw { get; set; }

        [JsonIgnore]
        public decimal? CeilingPrice => ConvertToNullableDecimal(CeilingPriceRaw ?? HighLimitPriceRaw);

        [JsonPropertyName("floorPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? FloorPriceRaw { get; set; }

        [JsonPropertyName("lowLimitPrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? LowLimitPriceRaw { get; set; }

        [JsonIgnore]
        public decimal? FloorPrice => ConvertToNullableDecimal(FloorPriceRaw ?? LowLimitPriceRaw);

        // ═══════════════════════════════════════════════════════
        // CHANGE INFO - Using JsonElement
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("change")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? ChangeRaw { get; set; }

        [JsonPropertyName("changedValue")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? ChangedValueRaw { get; set; }

        [JsonIgnore]
        public decimal? Change => ConvertToNullableDecimal(ChangeRaw ?? ChangedValueRaw);

        [JsonPropertyName("changePercent")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? ChangePercentRaw { get; set; }

        [JsonPropertyName("changedRatio")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? ChangedRatioRaw { get; set; }

        [JsonIgnore]
        public decimal? ChangePercent => ConvertToNullableDecimal(ChangePercentRaw ?? ChangedRatioRaw);

        // ═══════════════════════════════════════════════════════
        // VOLUME INFO - Using JsonElement
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("totalVolume")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TotalVolumeRaw { get; set; }

        [JsonPropertyName("totalVolumeTraded")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TotalVolumeTradedRaw { get; set; }

        [JsonIgnore]
        public long? TotalVolume => ConvertToNullableLong(TotalVolumeRaw ?? TotalVolumeTradedRaw);

        [JsonPropertyName("matchQuantity")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? MatchQuantityRaw { get; set; }

        [JsonIgnore]
        public long? MatchQuantity => ConvertToNullableLong(MatchQuantityRaw);

        [JsonPropertyName("totalValue")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? TotalValueRaw { get; set; }

        [JsonPropertyName("grossTradeAmount")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? GrossTradeAmountRaw { get; set; }

        [JsonIgnore]
        public decimal? TotalValue => ConvertToNullableDecimal(TotalValueRaw ?? GrossTradeAmountRaw);

        [JsonPropertyName("matchValue")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? MatchValueRaw { get; set; }

        [JsonIgnore]
        public decimal? MatchValue => ConvertToNullableDecimal(MatchValueRaw);

        [JsonPropertyName("averagePrice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? AveragePriceRaw { get; set; }

        [JsonIgnore]
        public decimal? AveragePrice => ConvertToNullableDecimal(AveragePriceRaw);

        // ═══════════════════════════════════════════════════════
        // OPEN INTEREST - Using JsonElement
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("openInterest")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? OpenInterestRaw { get; set; }

        [JsonPropertyName("openInterestQuantity")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? OpenInterestQuantityRaw { get; set; }

        [JsonIgnore]
        public long? OpenInterest => ConvertToNullableLong(OpenInterestRaw ?? OpenInterestQuantityRaw);

        [JsonPropertyName("openInterestChange")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? OpenInterestChangeRaw { get; set; }

        [JsonIgnore]
        public long? OpenInterestChange => ConvertToNullableLong(OpenInterestChangeRaw);

        // ═══════════════════════════════════════════════════════
        // SESSION INFO
        // ═══════════════════════════════════════════════════════

        [JsonPropertyName("tradingSession")]
        public string? TradingSession { get; set; }

        [JsonPropertyName("tradingSessionId")]
        public string? TradingSessionId { get; set; }

        [JsonIgnore]
        public string TradingSessionValue => TradingSession ?? TradingSessionId ?? string.Empty;

        [JsonPropertyName("tradingStatus")]
        public string? TradingStatus { get; set; }

        [JsonPropertyName("securityStatus")]
        public string? SecurityStatus { get; set; }

        [JsonIgnore]
        public string TradingStatusValue => TradingStatus ?? SecurityStatus ?? string.Empty;

        [JsonPropertyName("lastTradingDate")]
        public string? LastTradingDate { get; set; }

        [JsonPropertyName("maturityDate")]
        public string? MaturityDate { get; set; }

        [JsonPropertyName("symbolType")]
        public string? SymbolType { get; set; }

        [JsonPropertyName("productId")]
        public string? ProductId { get; set; }

        [JsonPropertyName("isin")]
        public string? Isin { get; set; }

        [JsonPropertyName("marketId")]
        public string? MarketId { get; set; }

        [JsonPropertyName("boardId")]
        public string? BoardId { get; set; }

        // ═══════════════════════════════════════════════════════
        // CALCULATED PROPERTIES - FOREIGN TRADING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Foreign Net (Mua ròng = Mua - Bán)
        /// Giá trị > 0: Mua ròng
        /// Giá trị < 0: Bán ròng
        /// </summary>
        [JsonIgnore]
        public long ForeignNet => ForeignBuy - ForeignSell;

        /// <summary>
        /// Foreign Net % (so với tổng giao dịch)
        /// </summary>
        [JsonIgnore]
        public decimal ForeignNetPercent
        {
            get
            {
                var total = ForeignBuy + ForeignSell;
                return total > 0 ? ((decimal)ForeignNet / total) * 100 : 0;
            }
        }

        /// <summary>
        /// Foreign Net Value (giá trị mua ròng)
        /// </summary>
        [JsonIgnore]
        public decimal? ForeignNetValue
        {
            get
            {
                if (ForeignBuyValue == null || ForeignSellValue == null) return null;
                return ForeignBuyValue.Value - ForeignSellValue.Value;
            }
        }

        /// <summary>
        /// Kiểm tra có mua ròng không
        /// </summary>
        [JsonIgnore]
        public bool IsForeignBuying => ForeignNet > 0;

        /// <summary>
        /// Kiểm tra có bán ròng không
        /// </summary>
        [JsonIgnore]
        public bool IsForeignSelling => ForeignNet < 0;

        /// <summary>
        /// Room % (so với tổng room ban đầu - giả định)
        /// </summary>
        [JsonIgnore]
        public decimal? RoomPercent
        {
            get
            {
                if (Room == null || Room <= 0) return null;
                // Giả định room max = room hiện tại + foreign buy
                var estimatedMaxRoom = Room.Value + ForeignBuy;
                return estimatedMaxRoom > 0 ? ((decimal)Room.Value / estimatedMaxRoom) * 100 : null;
            }
        }

        /// <summary>
        /// Kiểm tra room còn nhiều (> 50%)
        /// </summary>
        [JsonIgnore]
        public bool HasGoodRoom => RoomPercent > 50;

        /// <summary>
        /// Kiểm tra room sắp hết (< 20%)
        /// </summary>
        [JsonIgnore]
        public bool IsRoomLow => RoomPercent < 20;

        // ═══════════════════════════════════════════════════════
        // CALCULATED PROPERTIES - PRICE
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Phạm vi giao dịch trong ngày (High - Low)
        /// </summary>
        [JsonIgnore]
        public decimal? DayRange => (HighPrice != null && LowPrice != null) ? HighPrice - LowPrice : null;

        /// <summary>
        /// % phạm vi so với reference
        /// </summary>
        [JsonIgnore]
        public decimal? DayRangePercent
        {
            get
            {
                if (DayRange == null || ReferencePrice == null || ReferencePrice == 0) return null;
                return (DayRange.Value / ReferencePrice.Value) * 100;
            }
        }

        /// <summary>
        /// Vị trí giá hiện tại trong range (0-100%)
        /// </summary>
        [JsonIgnore]
        public decimal? PricePositionInRange
        {
            get
            {
                if (CurrentPrice == null || HighPrice == null || LowPrice == null) return null;
                if (DayRange == 0) return 50;
                return ((CurrentPrice.Value - LowPrice.Value) / DayRange.Value) * 100;
            }
        }

        /// <summary>
        /// Khoảng cách đến trần (%)
        /// </summary>
        [JsonIgnore]
        public decimal? DistanceToCeiling
        {
            get
            {
                if (CeilingPrice == null || CurrentPrice == null || CurrentPrice == 0) return null;
                return ((CeilingPrice.Value - CurrentPrice.Value) / CurrentPrice.Value) * 100;
            }
        }

        /// <summary>
        /// Khoảng cách đến sàn (%)
        /// </summary>
        [JsonIgnore]
        public decimal? DistanceToFloor
        {
            get
            {
                if (FloorPrice == null || CurrentPrice == null || CurrentPrice == 0) return null;
                return ((CurrentPrice.Value - FloorPrice.Value) / CurrentPrice.Value) * 100;
            }
        }

        /// <summary>
        /// Kiểm tra có gần trần không (< 1%)
        /// </summary>
        [JsonIgnore]
        public bool IsNearCeiling => DistanceToCeiling < 1;

        /// <summary>
        /// Kiểm tra có gần sàn không (< 1%)
        /// </summary>
        [JsonIgnore]
        public bool IsNearFloor => DistanceToFloor < 1;

        // ═══════════════════════════════════════════════════════
        // DISPLAY METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Hiển thị thông tin chi tiết
        /// </summary>
        public string ToDetailedString()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[{TimeDisplay}] {Symbol} Stock Info");
            sb.AppendLine(new string('═', 70));

            // Foreign Trading
            sb.AppendLine($"\n🌍 FOREIGN TRADING:");
            sb.AppendLine($"   Buy:       {ForeignBuy,12:N0}");
            sb.AppendLine($"   Sell:      {ForeignSell,12:N0}");
            sb.AppendLine($"   Net:       {ForeignNet,12:N0} ({ForeignNetPercent:+0.00;-0.00}%) {GetForeignIndicator()}");

            if (ForeignBuyValue.HasValue && ForeignSellValue.HasValue)
            {
                sb.AppendLine($"   Buy Value: {ForeignBuyValue.Value,12:N2}");
                sb.AppendLine($"   Sell Value:{ForeignSellValue.Value,12:N2}");
                if (ForeignNetValue.HasValue)
                {
                    sb.AppendLine($"   Net Value: {ForeignNetValue.Value,12:N2}");
                }
            }

            if (Room.HasValue)
            {
                sb.AppendLine($"   Room:      {Room.Value,12:N0} {(RoomPercent.HasValue ? $"({RoomPercent.Value:F1}%)" : "")} {GetRoomIndicator()}");
            }

            // Price Info (if available)
            if (CurrentPrice.HasValue)
            {
                sb.AppendLine($"\n💰 PRICE:");
                sb.AppendLine($"   Current:   {CurrentPrice.Value,12:F2}");
                if (Change.HasValue && ChangePercent.HasValue)
                {
                    sb.AppendLine($"   Change:    {Change.Value,12:+0.00;-0.00} ({ChangePercent.Value:+0.00;-0.00}%)");
                }
                if (OpenPrice.HasValue) sb.AppendLine($"   Open:      {OpenPrice.Value,12:F2}");
                if (HighPrice.HasValue) sb.AppendLine($"   High:      {HighPrice.Value,12:F2}");
                if (LowPrice.HasValue) sb.AppendLine($"   Low:       {LowPrice.Value,12:F2}");
                if (ReferencePrice.HasValue) sb.AppendLine($"   Reference: {ReferencePrice.Value,12:F2}");
                if (CeilingPrice.HasValue) sb.AppendLine($"   Ceiling:   {CeilingPrice.Value,12:F2} (Distance: {DistanceToCeiling:F2}%) {(IsNearCeiling ? "⚠️  NEAR!" : "")}");
                if (FloorPrice.HasValue) sb.AppendLine($"   Floor:     {FloorPrice.Value,12:F2} (Distance: {DistanceToFloor:F2}%) {(IsNearFloor ? "⚠️  NEAR!" : "")}");
            }

            // Volume Info (if available)
            if (TotalVolume.HasValue)
            {
                sb.AppendLine($"\n📊 VOLUME:");
                sb.AppendLine($"   Total:     {TotalVolume.Value,12:N0}");
                if (TotalValue.HasValue) sb.AppendLine($"   Value:     {TotalValue.Value,12:N2}");
                if (AveragePrice.HasValue) sb.AppendLine($"   Avg Price: {AveragePrice.Value,12:F2}");
                if (MatchQuantity.HasValue) sb.AppendLine($"   Match Qty: {MatchQuantity.Value,12:N0}");
                if (MatchValue.HasValue) sb.AppendLine($"   Match Val: {MatchValue.Value,12:N2}");
            }

            // Open Interest (if available)
            if (OpenInterest.HasValue)
            {
                sb.AppendLine($"\n🔄 OPEN INTEREST:");
                sb.AppendLine($"   Current:   {OpenInterest.Value,12:N0}");
                if (OpenInterestChange.HasValue)
                {
                    sb.AppendLine($"   Change:    {OpenInterestChange.Value,12:+0;-0} {GetOIChangeIndicator()}");
                }
            }

            // Session Info
            if (!string.IsNullOrEmpty(TradingStatusValue))
            {
                sb.AppendLine($"\n📈 SESSION:");
                sb.AppendLine($"   Status:    {TradingStatusValue}");
                if (!string.IsNullOrEmpty(TradingSessionValue))
                {
                    sb.AppendLine($"   Session:   {TradingSessionValue}");
                }
            }

            // Additional Info
            if (!string.IsNullOrEmpty(SymbolType) || !string.IsNullOrEmpty(LastTradingDate))
            {
                sb.AppendLine($"\n📋 INFO:");
                if (!string.IsNullOrEmpty(SymbolType)) sb.AppendLine($"   Type:      {SymbolType}");
                if (!string.IsNullOrEmpty(LastTradingDate)) sb.AppendLine($"   Last Trade:{LastTradingDate}");
                if (!string.IsNullOrEmpty(MaturityDate)) sb.AppendLine($"   Maturity:  {MaturityDate}");
            }

            return sb.ToString();
        }

        private string GetForeignIndicator()
        {
            if (ForeignNet > 1000) return "🟢 STRONG BUY";
            if (ForeignNet > 0) return "🟢 BUY";
            if (ForeignNet < -1000) return "🔴 STRONG SELL";
            if (ForeignNet < 0) return "🔴 SELL";
            return "⚪ NEUTRAL";
        }

        private string GetRoomIndicator()
        {
            if (IsRoomLow) return "🔴 LOW";
            if (HasGoodRoom) return "🟢 GOOD";
            return "🟡 MEDIUM";
        }

        private string GetOIChangeIndicator()
        {
            if (OpenInterestChange > 1000) return "📈 STRONG INCREASE";
            if (OpenInterestChange > 0) return "📈 INCREASE";
            if (OpenInterestChange < -1000) return "📉 STRONG DECREASE";
            if (OpenInterestChange < 0) return "📉 DECREASE";
            return "➡️  FLAT";
        }

        public override string ToString()
        {
            var parts = new System.Collections.Generic.List<string>
            {
                $"[{TimeDisplay}] {Symbol}",
                $"FR: Buy={ForeignBuy:N0} Sell={ForeignSell:N0} Net={ForeignNet:N0}"
            };

            if (Room.HasValue)
            {
                parts.Add($"Room={Room.Value:N0}");
            }

            if (CurrentPrice.HasValue)
            {
                parts.Add($"Price={CurrentPrice.Value:F2}");
                if (ChangePercent.HasValue)
                {
                    parts.Add($"({ChangePercent.Value:+0.00;-0.00}%)");
                }
            }

            if (TotalVolume.HasValue)
            {
                parts.Add($"Vol={TotalVolume.Value:N0}");
            }

            if (OpenInterest.HasValue)
            {
                parts.Add($"OI={OpenInterest.Value:N0}");
                if (OpenInterestChange.HasValue)
                {
                    parts.Add($"({OpenInterestChange.Value:+0;-0})");
                }
            }

            return string.Join(" | ", parts);
        }
    }
}
