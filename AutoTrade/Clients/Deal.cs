using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoTrade.Clients
{
    /// <summary>
    /// Class Deal dùng chung cho cả deal ở DNSE và Entrade
    /// Đại diện cho một vị thế (position) đã đóng hoặc đang mở
    /// </summary>
    public class Deal
    {
        /// <summary>
        /// Nhãn tùy chỉnh
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// ID của deal
        /// </summary>
        [JsonPropertyName("id")]
        public long Id { get; set; }

        /// <summary>
        /// Mã chứng khoán
        /// </summary>
        [JsonPropertyName("symbol")]
        public string Symbol { get; set; } = string.Empty;

        /// <summary>
        /// ID tài khoản nhà đầu tư
        /// </summary>
        [JsonPropertyName("investorAccountId")]
        public string InvestorAccountId { get; set; } = string.Empty;

        /// <summary>
        /// Phía giao dịch: BUY, SELL
        /// </summary>
        [JsonPropertyName("side")]
        public string Side { get; set; } = string.Empty;

        /// <summary>
        /// Tài sản đảm bảo
        /// </summary>
        [JsonPropertyName("secure")]
        public decimal Secure { get; set; }

        /// <summary>
        /// Khối lượng đã đóng
        /// </summary>
        [JsonPropertyName("closedQuantity")]
        public int ClosedQuantity { get; set; }

        /// <summary>
        /// Khối lượng đang mở
        /// </summary>
        [JsonPropertyName("openQuantity")]
        public int OpenQuantity { get; set; }

        /// <summary>
        /// Giá hòa vốn
        /// </summary>
        [JsonPropertyName("breakEvenPrice")]
        public decimal BreakEvenPrice { get; set; }

        /// <summary>
        /// Ngày tạo (ISO 8601 format)
        /// </summary>
        [JsonPropertyName("createdDate")]
        public string CreatedDate { get; set; } = string.Empty;

        /// <summary>
        /// Ngày sửa (ISO 8601 format)
        /// </summary>
        [JsonPropertyName("modifiedDate")]
        public string ModifiedDate { get; set; } = string.Empty;

        /// <summary>
        /// ID gói vay
        /// </summary>
        [JsonPropertyName("loanPackageId")]
        public string LoanPackageId { get; set; } = string.Empty;

        /// <summary>
        /// Trạng thái: OPEN, CLOSED
        /// </summary>
        [JsonPropertyName("status")]
        public string Status { get; set; } = "CLOSED";

        // Các trường bổ sung (commented trong Python)
        // public decimal PositionCostPrice { get; set; }
        // public decimal AverageCostPrice { get; set; }
        // public decimal AverageClosePrice { get; set; }
        // public decimal PositionUnrealizedProfit { get; set; }
        // public decimal UnrealizedTotalTaxAndFee { get; set; }
        // public decimal PositionRealizedProfit { get; set; }
        // public decimal CollectedInterestAndFee { get; set; }

        /// <summary>
        /// Constructor mặc định
        /// </summary>
        public Deal()
        {
        }

        /// <summary>
        /// Constructor từ JsonElement
        /// </summary>
        public Deal(JsonElement json)
        {
            Label = string.Empty;
            Id = json.TryGetProperty("id", out var id) ? id.GetInt64() : 0;
            Symbol = json.TryGetProperty("symbol", out var symbol) ? symbol.GetString() ?? string.Empty : string.Empty;

            // Xử lý investorAccountId hoặc accountNo
            if (json.TryGetProperty("accountNo", out var accountNo))
            {
                InvestorAccountId = accountNo.GetString() ?? string.Empty;
            }
            else if (json.TryGetProperty("investorAccountId", out var investorAccountId))
            {
                InvestorAccountId = investorAccountId.GetInt32().ToString() ?? string.Empty;
            }
            else
            {
                InvestorAccountId = string.Empty;
            }

            Side = json.TryGetProperty("side", out var side) ? side.GetString() ?? string.Empty : string.Empty;

            Secure = json.TryGetProperty("secure", out var secure) ?
                (secure.ValueKind == JsonValueKind.Number ? secure.GetDecimal() : 0) : 0;

            ClosedQuantity = json.TryGetProperty("closedQuantity", out var closedQuantity) ?
                (closedQuantity.ValueKind == JsonValueKind.Number ? closedQuantity.GetInt32() : 0) : 0;

            OpenQuantity = json.TryGetProperty("openQuantity", out var openQuantity) ?
                (openQuantity.ValueKind == JsonValueKind.Number ? openQuantity.GetInt32() : 0) : 0;

            BreakEvenPrice = json.TryGetProperty("breakEvenPrice", out var breakEvenPrice) ?
                (breakEvenPrice.ValueKind == JsonValueKind.Number ? breakEvenPrice.GetDecimal() : 0) : 0;

            CreatedDate = json.TryGetProperty("createdDate", out var createdDate) ? createdDate.GetString() ?? string.Empty : string.Empty;
            ModifiedDate = json.TryGetProperty("modifiedDate", out var modifiedDate) ? modifiedDate.GetString() ?? string.Empty : string.Empty;

            LoanPackageId = json.TryGetProperty("loanPackageId", out var loanPackageId) ? 
                (loanPackageId.ValueKind == JsonValueKind.Number ? loanPackageId.GetInt32().ToString() : string.Empty) : string.Empty;
            //(loanPackageId.ValueKind == JsonValueKind.String ? loanPackageId.GetString() ?? string.Empty :
            //     loanPackageId.ValueKind == JsonValueKind.Number ? loanPackageId.GetString() : string.Empty) : string.Empty;

            Status = json.TryGetProperty("status", out var status) ? status.GetString() ?? "CLOSED" : "CLOSED";
        }

        /// <summary>
        /// Parse từ JSON string
        /// </summary>
        public static Deal? FromJson(string jsonString)
        {
            try
            {
                return JsonSerializer.Deserialize<Deal>(jsonString);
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
        /// Kiểm tra deal đã đóng chưa
        /// </summary>
        public bool IsClosed()
        {
            return Status.Equals("CLOSED", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Kiểm tra deal đang mở
        /// </summary>
        public bool IsOpen()
        {
            return Status.Equals("OPEN", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Lấy tổng khối lượng
        /// </summary>
        public int GetTotalQuantity()
        {
            return OpenQuantity + ClosedQuantity;
        }

        public override string ToString()
        {
            return $"Deal[{Id}] {Side} {Symbol} Open:{OpenQuantity} Closed:{ClosedQuantity} BreakEven:{Math.Round(BreakEvenPrice,1)} Status:{Status}";
        }
    }
}
