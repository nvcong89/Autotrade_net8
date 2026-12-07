using System;

namespace StockPredictor.Models
{
    /// <summary>
    /// Dữ liệu nến (Bar/Candle)
    /// </summary>
    public class BarData
    {
        public DateTime Date { get; set; }
        public decimal Open { get; set; }
        public decimal High { get; set; }
        public decimal Low { get; set; }
        public decimal Close { get; set; }
        public long Volume { get; set; }

        // Calculated fields
        public decimal Range => High - Low;
        public decimal Body => Math.Abs(Close - Open);
        public decimal UpperShadow => High - Math.Max(Open, Close);
        public decimal LowerShadow => Math.Min(Open, Close) - Low;

        public override string ToString()
        {
            return $"{Date:yyyy-MM-dd} O:{Open:N2} H:{High:N2} L:{Low:N2} C:{Close:N2} V:{Volume}";
        }
    }
    //public class BarData
    //{
    //    public DateTime Timestamp { get; set; }
    //    public decimal Open { get; set; }
    //    public decimal High { get; set; }
    //    public decimal Low { get; set; }
    //    public decimal Close { get; set; }
    //    public long Volume { get; set; }
    //    public decimal Range { get; set; }
    //    public decimal RangePct { get; set; }
    //    public decimal Body => Math.Abs(Close - Open);

    //    // Có thể thêm các indicators khác
    //    public double? SMA20 { get; set; }
    //    public double? EMA12 { get; set; }
    //    public double? RSI { get; set; }
    //    public double? MACD { get; set; }
    //}
}

