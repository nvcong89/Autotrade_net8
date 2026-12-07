using System;

namespace StockPredictor.Models
{
    /// <summary>
    /// Bar/Candle data model
    /// </summary>
    public class Bar
    {
        /// <summary>
        /// Thời gian mở cửa của bar
        /// </summary>
        public DateTime OpenTime { get; set; }

        /// <summary>
        /// Thời gian đóng cửa của bar
        /// </summary>
        public DateTime CloseTime { get; set; }

        /// <summary>
        /// Giá mở cửa
        /// </summary>
        public decimal Open { get; set; }

        /// <summary>
        /// Giá cao nhất
        /// </summary>
        public decimal High { get; set; }

        /// <summary>
        /// Giá thấp nhất
        /// </summary>
        public decimal Low { get; set; }

        /// <summary>
        /// Giá đóng cửa
        /// </summary>
        public decimal Close { get; set; }

        /// <summary>
        /// Khối lượng giao dịch
        /// </summary>
        public long Volume { get; set; }

        /// <summary>
        /// Biên độ (High - Low)
        /// </summary>
        public decimal Range => High - Low;

        /// <summary>
        /// Thân nến (|Close - Open|)
        /// </summary>
        public decimal Body => Math.Abs(Close - Open);

        /// <summary>
        /// Bóng trên (High - Max(Open, Close))
        /// </summary>
        public decimal UpperShadow => High - Math.Max(Open, Close);

        /// <summary>
        /// Bóng dưới (Min(Open, Close) - Low)
        /// </summary>
        public decimal LowerShadow => Math.Min(Open, Close) - Low;

        /// <summary>
        /// Nến tăng (Close > Open)
        /// </summary>
        public bool IsBullish => Close > Open;

        /// <summary>
        /// Nến giảm (Close < Open)
        /// </summary>
        public bool IsBearish => Close < Open;

        /// <summary>
        /// Nến Doji (Body rất nhỏ)
        /// </summary>
        public bool IsDoji => Body < Range * 0.1m;

        public override string ToString()
        {
            return $"[{OpenTime:yyyy-MM-dd HH:mm}] O:{Open:N2} H:{High:N2} L:{Low:N2} C:{Close:N2} V:{Volume}";
        }

        /// <summary>
        /// Format ngắn gọn
        /// </summary>
        public string ToShortString()
        {
            return $"{OpenTime:HH:mm} O:{Open:N1} H:{High:N1} L:{Low:N1} C:{Close:N1}";
        }
    }
}
