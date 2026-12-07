using AutoTrade.Utils;
using System.Text.Json;

namespace AutoTrade.Models
{
    /// <summary>
    /// Thông tin sức mua phái sinh (Derivative Buying Power)
    /// </summary>
    public class BuyingPower
    {
        public string InvestorId { get; set; } = string.Empty;
        public string InvestorAccountId { get; set; } = string.Empty;
        public string CustodyCode { get; set; } = string.Empty;

        /// <summary>
        /// PPSE - Purchasing Power for Securities
        /// </summary>
        public decimal PPSE { get; set; }

        /// <summary>
        /// PP0 - Sức mua tổng
        /// </summary>
        public decimal PP0 { get; set; }

        /// <summary>
        /// PP0 Long - Sức mua mua vào
        /// </summary>
        public decimal PP0Long { get; set; }

        /// <summary>
        /// PP0 Short - Sức mua bán ra
        /// </summary>
        public decimal PP0Short { get; set; }

        /// <summary>
        /// Qmax - Khối lượng tối đa có thể giao dịch
        /// </summary>
        public int Qmax { get; set; }

        /// <summary>
        /// Qmax Long - Khối lượng tối đa có thể mua
        /// </summary>
        public int QmaxLong { get; set; }

        /// <summary>
        /// Qmax Short - Khối lượng tối đa có thể bán
        /// </summary>
        public int QmaxShort { get; set; }

        /// <summary>
        /// Trade Quantity - Khối lượng giao dịch
        /// </summary>
        public int TradeQuantity { get; set; }

        /// <summary>
        /// Giá tham chiếu
        /// </summary>
        public decimal Price { get; set; }

        /// <summary>
        /// Giới hạn vị thế Long theo hợp đồng (-1 = không giới hạn)
        /// </summary>
        public decimal InstrumentPositionLimitLong { get; set; }

        /// <summary>
        /// Giới hạn vị thế Long theo tài sản cơ sở
        /// </summary>
        public decimal UnderlyingPositionLimitLong { get; set; }

        /// <summary>
        /// Giới hạn vị thế Short theo hợp đồng (-1 = không giới hạn)
        /// </summary>
        public decimal InstrumentPositionLimitShort { get; set; }

        /// <summary>
        /// Giới hạn vị thế Short theo tài sản cơ sở
        /// </summary>
        public decimal UnderlyingPositionLimitShort { get; set; }

        public BuyingPower()
        {
        }

        /// <summary>
        /// Parse từ JsonElement
        /// </summary>
        public BuyingPower(JsonElement json)
        {
            InvestorId = JsonHelper.GetString(json, "investorId");
            InvestorAccountId = JsonHelper.GetString(json, "investorAccountId");
            CustodyCode = JsonHelper.GetString(json, "custodyCode");

            PPSE = JsonHelper.GetDecimal(json, "ppse");
            PP0 = JsonHelper.GetDecimal(json, "pp0");
            PP0Long = JsonHelper.GetDecimal(json, "pp0Long");
            PP0Short = JsonHelper.GetDecimal(json, "pp0Short");

            Qmax = JsonHelper.GetInt32(json, "qmax");
            QmaxLong = JsonHelper.GetInt32(json, "qmaxLong");
            QmaxShort = JsonHelper.GetInt32(json, "qmaxShort");
            TradeQuantity = JsonHelper.GetInt32(json, "tradeQuantity");

            Price = JsonHelper.GetDecimal(json, "price");

            InstrumentPositionLimitLong = JsonHelper.GetDecimal(json, "instrumentPositionLimitLong");
            UnderlyingPositionLimitLong = JsonHelper.GetDecimal(json, "underlyingPositionLimitLong");
            InstrumentPositionLimitShort = JsonHelper.GetDecimal(json, "instrumentPositionLimitShort");
            UnderlyingPositionLimitShort = JsonHelper.GetDecimal(json, "underlyingPositionLimitShort");
        }

        /// <summary>
        /// Hiển thị thông tin buying power
        /// </summary>
        public override string ToString()
        {
            return $"BuyingPower: PP0={PP0:N0} | QmaxLong={QmaxLong} | QmaxShort={QmaxShort} | Price={Price:N1}";
        }

        /// <summary>
        /// In chi tiết
        /// </summary>
        public void Print()
        {
            Console.WriteLine($"\n╔════════════════════════════════════════════════════════════════╗");
            Console.WriteLine($"║                    💰 BUYING POWER INFO                        ║");
            Console.WriteLine($"╠════════════════════════════════════════════════════════════════╣");
            Console.WriteLine($"║ Account ID      : {InvestorAccountId,-42} ║");
            Console.WriteLine($"║ Custody Code    : {CustodyCode,-42} ║");
            Console.WriteLine($"╠════════════════════════════════════════════════════════════════╣");
            Console.WriteLine($"║ 💵 Sức mua (PP0)                                               ║");
            Console.WriteLine($"║   • Total       : {PP0,42:N0} ║");
            Console.WriteLine($"║   • Long        : {PP0Long,42:N0} ║");
            Console.WriteLine($"║   • Short       : {PP0Short,42:N0} ║");
            Console.WriteLine($"║   • PPSE        : {PPSE,42:N0} ║");
            Console.WriteLine($"╠════════════════════════════════════════════════════════════════╣");
            Console.WriteLine($"║ 📊 Khối lượng tối đa (Qmax)                                    ║");
            Console.WriteLine($"║   • Total       : {Qmax,42} ║");
            Console.WriteLine($"║   • Long        : {QmaxLong,42} ║");
            Console.WriteLine($"║   • Short       : {QmaxShort,42} ║");
            Console.WriteLine($"║   • Trade Qty   : {TradeQuantity,42} ║");
            Console.WriteLine($"╠════════════════════════════════════════════════════════════════╣");
            Console.WriteLine($"║ 📈 Giới hạn vị thế                                             ║");
            Console.WriteLine($"║   • Instrument Long  : {InstrumentPositionLimitLong,37:N0} ║");
            Console.WriteLine($"║   • Underlying Long  : {UnderlyingPositionLimitLong,37:N0} ║");
            Console.WriteLine($"║   • Instrument Short : {InstrumentPositionLimitShort,37:N0} ║");
            Console.WriteLine($"║   • Underlying Short : {UnderlyingPositionLimitShort,37:N0} ║");
            Console.WriteLine($"╠════════════════════════════════════════════════════════════════╣");
            Console.WriteLine($"║ 💲 Price        : {Price,42:N1} ║");
            Console.WriteLine($"╚════════════════════════════════════════════════════════════════╝\n");
        }

    }
}
