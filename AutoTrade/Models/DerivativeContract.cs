using System;

namespace AutoTrade.Models
{
    /// <summary>
    /// Thông tin hợp đồng phái sinh
    /// </summary>
    public class DerivativeContract
    {
        /// <summary>
        /// Mã hợp đồng (VD: VN30F2501)
        /// </summary>
        public string Symbol { get; set; } = string.Empty;

        /// <summary>
        /// Tên hợp đồng
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Tài sản cơ sở (VN30, VN100)
        /// </summary>
        public string Underlying { get; set; } = string.Empty;

        /// <summary>
        /// Ngày đáo hạn
        /// </summary>
        public DateTime ExpiryDate { get; set; }

        /// <summary>
        /// Kích thước hợp đồng
        /// </summary>
        public int ContractSize { get; set; } = 1;

        /// <summary>
        /// Bước giá
        /// </summary>
        public decimal TickSize { get; set; } = 0.1m;

        /// <summary>
        /// Trạng thái (ACTIVE, EXPIRED)
        /// </summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// Có phải hợp đồng hiện tại không
        /// </summary>
        public bool IsCurrent { get; set; }

        /// <summary>
        /// Giá cuối cùng
        /// </summary>
        public decimal LastPrice { get; set; }

        /// <summary>
        /// Khối lượng giao dịch
        /// </summary>
        public long Volume { get; set; }

        /// <summary>
        /// Open Interest
        /// </summary>
        public long OpenInterest { get; set; }

        /// <summary>
        /// Số ngày còn lại đến đáo hạn
        /// </summary>
        public int DaysToExpiry => (ExpiryDate - DateTime.Now).Days;

        /// <summary>
        /// Đã đáo hạn chưa
        /// </summary>
        public bool IsExpired => DateTime.Now >= ExpiryDate;

        public override string ToString()
        {
            return $"{Symbol} - {Underlying} - Expiry: {ExpiryDate:yyyy-MM-dd} ({DaysToExpiry} days)";
        }
    }


    public class Quote
    {
        public string Symbol { get; set; } = string.Empty;
        public decimal LastPrice { get; set; }
        public long Volume { get; set; }
        public decimal BidPrice { get; set; }
        public decimal AskPrice { get; set; }
        public decimal Change { get; set; }
        public decimal ChangePercent { get; set; }
    }
    

}
