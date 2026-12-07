using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoTrade.Clients
{
    /// <summary>
    /// Class Order dùng chung cho cả order ở DNSE và Entrade
    /// </summary>
    public class Order
    {
        /// <summary>
        /// Nhãn tùy chỉnh
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// ID của lệnh
        /// </summary>
        [JsonPropertyName("id")]
        public long Id { get; set; }

        /// <summary>
        /// Phía giao dịch: BUY, SELL
        /// </summary>
        [JsonPropertyName("side")]
        public string Side { get; set; } = string.Empty;

        /// <summary>
        /// ID tài khoản nhà đầu tư
        /// </summary>
        [JsonPropertyName("investorAccountId")]
        public string InvestorAccountId { get; set; } = string.Empty;

        /// <summary>
        /// ID nhà đầu tư
        /// </summary>
        [JsonPropertyName("investorId")]
        public string InvestorId { get; set; } = string.Empty;

        /// <summary>
        /// Mã chứng khoán
        /// </summary>
        [JsonPropertyName("symbol")]
        public string Symbol { get; set; } = string.Empty;

        /// <summary>
        /// Giá đặt lệnh
        /// </summary>
        [JsonPropertyName("price")]
        public decimal Price { get; set; }

        /// <summary>
        /// Khối lượng đặt
        /// </summary>
        [JsonPropertyName("quantity")]
        public int Quantity { get; set; }

        /// <summary>
        /// Loại lệnh: LO, MP, ATO, ATC, etc.
        /// </summary>
        [JsonPropertyName("orderType")]
        public string OrderType { get; set; } = string.Empty;

        /// <summary>
        /// Trạng thái lệnh: pending, pendingNew, new, partiallyFilled, filled, rejected, expired, DoneForDay
        /// </summary>
        [JsonPropertyName("orderStatus")]
        public string OrderStatus { get; set; } = string.Empty;

        /// <summary>
        /// Khối lượng đã khớp
        /// </summary>
        [JsonPropertyName("fillQuantity")]
        public int FillQuantity { get; set; }

        /// <summary>
        /// Khối lượng khớp lần cuối
        /// </summary>
        [JsonPropertyName("lastQuantity")]
        public int LastQuantity { get; set; }

        /// <summary>
        /// Giá khớp lần cuối
        /// </summary>
        [JsonPropertyName("lastPrice")]
        public decimal LastPrice { get; set; }

        /// <summary>
        /// Giá khớp trung bình
        /// </summary>
        [JsonPropertyName("averagePrice")]
        public decimal AveragePrice { get; set; }

        /// <summary>
        /// Ngày tạo lệnh (ISO 8601 format: 2022-07-15T10:00:00.111+07:00)
        /// </summary>
        [JsonPropertyName("createdDate")]
        public string CreatedDate { get; set; } = string.Empty;

        /// <summary>
        /// Ngày sửa lệnh (ISO 8601 format)
        /// </summary>
        [JsonPropertyName("modifiedDate")]
        public string ModifiedDate { get; set; } = string.Empty;

        /// <summary>
        /// Constructor mặc định
        /// </summary>
        public Order()
        {
        }

        /// <summary>
        /// Constructor từ JsonElement
        /// </summary>
        public Order(JsonElement json)
        {
            Label = string.Empty;
            Id = json.TryGetProperty("id", out var id) ? id.GetInt64() : 0;
            Side = json.TryGetProperty("side", out var side) ? side.GetString() ?? string.Empty : string.Empty;

            // Xử lý investorAccountId hoặc accountNo
            if (json.TryGetProperty("investorAccountId", out var investorAccountId))
            {
                InvestorAccountId = investorAccountId.GetString() ?? string.Empty;
            }
            else if (json.TryGetProperty("accountNo", out var accountNo))
            {
                InvestorAccountId = accountNo.GetString() ?? string.Empty;
            }
            else
            {
                InvestorAccountId = string.Empty;
            }

            InvestorId = json.TryGetProperty("investorId", out var investorId) ? investorId.GetString() ?? string.Empty : string.Empty;
            Symbol = json.TryGetProperty("symbol", out var symbol) ? symbol.GetString() ?? string.Empty : string.Empty;

            Price = json.TryGetProperty("price", out var price) ?
                (price.ValueKind == JsonValueKind.Number ? price.GetDecimal() : 0) : 0;

            Quantity = json.TryGetProperty("quantity", out var quantity) ?
                (quantity.ValueKind == JsonValueKind.Number ? quantity.GetInt32() : 0) : 0;

            OrderType = json.TryGetProperty("orderType", out var orderType) ? orderType.GetString() ?? string.Empty : string.Empty;
            OrderStatus = json.TryGetProperty("orderStatus", out var orderStatus) ? orderStatus.GetString() ?? string.Empty : string.Empty;

            FillQuantity = json.TryGetProperty("fillQuantity", out var fillQuantity) ?
                (fillQuantity.ValueKind == JsonValueKind.Number ? fillQuantity.GetInt32() : 0) : 0;

            LastQuantity = json.TryGetProperty("lastQuantity", out var lastQuantity) ?
                (lastQuantity.ValueKind == JsonValueKind.Number ? lastQuantity.GetInt32() : 0) : 0;

            LastPrice = json.TryGetProperty("lastPrice", out var lastPrice) ?
                (lastPrice.ValueKind == JsonValueKind.Number ? lastPrice.GetDecimal() : 0) : 0;

            AveragePrice = json.TryGetProperty("averagePrice", out var averagePrice) ?
                (averagePrice.ValueKind == JsonValueKind.Number ? averagePrice.GetDecimal() : 0) : 0;

            CreatedDate = json.TryGetProperty("createdDate", out var createdDate) ? createdDate.GetString() ?? string.Empty : string.Empty;
            ModifiedDate = json.TryGetProperty("modifiedDate", out var modifiedDate) ? modifiedDate.GetString() ?? string.Empty : string.Empty;
        }

        /// <summary>
        /// Parse từ JSON string
        /// </summary>
        public static Order? FromJson(string jsonString)
        {
            try
            {
                return JsonSerializer.Deserialize<Order>(jsonString);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Chuyển sang JSON string
        /// </summary>
        public string ToJson()
        {
            return JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true
            });
        }

        /// <summary>
        /// Kiểm tra lệnh đã khớp hết chưa
        /// </summary>
        public bool IsFilled()
        {
            return OrderStatus.Equals("filled", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Kiểm tra lệnh đã khớp một phần
        /// </summary>
        public bool IsPartiallyFilled()
        {
            return OrderStatus.Equals("partiallyFilled", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Kiểm tra lệnh bị từ chối
        /// </summary>
        public bool IsRejected()
        {
            return OrderStatus.Equals("rejected", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Kiểm tra lệnh đang chờ
        /// </summary>
        public bool IsPending()
        {
            return OrderStatus.Equals("pending", StringComparison.OrdinalIgnoreCase) ||
                   OrderStatus.Equals("pendingNew", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Lấy khối lượng còn lại chưa khớp
        /// </summary>
        public int GetRemainingQuantity()
        {
            return Quantity - FillQuantity;
        }

        public override string ToString()
        {
            return $"Order[{Id}] {Side} {Symbol} {Quantity}@{Price} Status:{OrderStatus} Filled:{FillQuantity}";
        }
    }
}
