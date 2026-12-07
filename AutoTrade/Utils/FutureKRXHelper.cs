using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;

namespace AutoTrade.Utils
{
    /// <summary>
    /// Helper class để tạo mã hợp đồng phái sinh theo chuẩn KRX
    /// Format: 41I[1|2][Y][M]000
    /// - 4: loại chứng khoán phái sinh
    /// - 1: nhóm chứng khoán (Future)
    /// - I1: mã tài sản cơ sở VN30
    /// - I2: mã tài sản cơ sở VN100
    /// - Y: năm đáo hạn (0-9, A-W trừ I,O,U)
    /// - M: tháng đáo hạn (1-9,A,B,C)
    /// - 000: mã định danh hợp đồng tương lai
    /// </summary>
    public static class FutureKRXHelper
    {
        // Mapping năm đáo hạn theo bảng KRX
        private static readonly Dictionary<int, char> YearMapping = new()
        {
            { 2010, '0' }, { 2011, '1' }, { 2012, '2' }, { 2013, '3' }, { 2014, '4' },
            { 2015, '5' }, { 2016, '6' }, { 2017, '7' }, { 2018, '8' }, { 2019, '9' },
            { 2020, 'A' }, { 2021, 'B' }, { 2022, 'C' }, { 2023, 'D' }, { 2024, 'E' },
            { 2025, 'F' }, { 2026, 'G' }, { 2027, 'H' }, { 2028, 'J' }, { 2029, 'K' },
            { 2030, 'L' }, { 2031, 'M' }, { 2032, 'N' }, { 2033, 'P' }, { 2034, 'Q' },
            { 2035, 'R' }, { 2036, 'S' }, { 2037, 'T' }, { 2038, 'V' }, { 2039, 'W' }
        };

        // Mapping tháng đáo hạn theo bảng KRX
        private static readonly Dictionary<int, char> MonthMapping = new()
        {
            { 1, '1' }, { 2, '2' }, { 3, '3' }, { 4, '4' }, { 5, '5' }, { 6, '6' },
            { 7, '7' }, { 8, '8' }, { 9, '9' }, { 10, 'A' }, { 11, 'B' }, { 12, 'C' }
        };

        /// <summary>
        /// Tạo mã hợp đồng phái sinh theo chuẩn KRX mới
        /// </summary>
        /// <param name="assetType">Loại tài sản cơ sở ("VN30" hoặc "VN100")</param>
        /// <returns>Mã hợp đồng KRX</returns>
        public static string GetFutureKRX(string assetType = "VN30")
        {
            return GetFutureKRX(assetType, DateTime.Now);
        }

        /// <summary>
        /// Tạo mã hợp đồng phái sinh theo chuẩn KRX mới với ngày cụ thể
        /// </summary>
        /// <param name="assetType">Loại tài sản cơ sở ("VN30" hoặc "VN100")</param>
        /// <param name="currentDate">Ngày hiện tại</param>
        /// <returns>Mã hợp đồng KRX</returns>
        public static string GetFutureKRX(string assetType, DateTime currentDate)
        {
            var year = currentDate.Year;
            var month = currentDate.Month;
            var day = currentDate.Day;

            // Tìm ngày thứ 5 thứ 3 của tháng (ngày đáo hạn)
            var thirdThursday = GetThirdThursday(year, month);

            // Xác định tháng và năm đáo hạn
            int expiryYear;
            int expiryMonth;

            if (month == 12 && day > thirdThursday.Day)
            {
                // Nếu quá ngày đáo hạn tháng 12, chuyển sang tháng 1 năm sau
                expiryYear = year + 1;
                expiryMonth = 1;
            }
            else if (day <= thirdThursday.Day)
            {
                // Nếu chưa qua ngày đáo hạn, dùng tháng hiện tại
                expiryYear = year;
                expiryMonth = month;
            }
            else
            {
                // Nếu đã qua ngày đáo hạn, chuyển sang tháng tiếp theo
                if (month == 12)
                {
                    expiryYear = year + 1;
                    expiryMonth = 1;
                }
                else
                {
                    expiryYear = year;
                    expiryMonth = month + 1;
                }
            }

            // Lấy mã năm và tháng theo mapping KRX
            var yearCode = YearMapping.GetValueOrDefault(expiryYear, 'F'); // Default F cho 2025
            var monthCode = MonthMapping.GetValueOrDefault(expiryMonth, '1'); // Default 1 cho tháng 1

            // Xác định mã tài sản cơ sở
            var assetCode = assetType.ToUpper() == "VN30" ? "1" : "2"; // I1 cho VN30, I2 cho VN100

            // Tạo mã hợp đồng KRX: 41I[1|2][Y][M]000
            var krxCode = $"41I{assetCode}{yearCode}{monthCode}000";

            return krxCode;
        }

        /// <summary>
        /// Tìm ngày thứ 5 thứ 3 của tháng (ngày đáo hạn) - Public method
        /// </summary>
        /// <param name="year">Năm</param>
        /// <param name="month">Tháng</param>
        /// <returns>DateTime của thứ 5 thứ 3</returns>
        public static DateTime GetThirdThursday(int year, int month)
        {
            var firstDay = new DateTime(year, month, 1);

            // Tìm thứ 5 đầu tiên của tháng
            var daysUntilThursday = ((int)DayOfWeek.Thursday - (int)firstDay.DayOfWeek + 7) % 7;
            var firstThursday = firstDay.AddDays(daysUntilThursday);

            // Thứ 5 thứ 3 = thứ 5 đầu tiên + 14 ngày
            var thirdThursday = firstThursday.AddDays(14);

            return thirdThursday;
        }


        /// <summary>
        /// Lấy mã hợp đồng cho tháng tiếp theo
        /// </summary>
        /// <param name="assetType">Loại tài sản cơ sở</param>
        /// <returns>Mã hợp đồng tháng tiếp theo</returns>
        public static string GetNextMonthFutureKRX(string assetType = "VN30")
        {
            var currentDate = DateTime.Now;
            var nextMonth = currentDate.AddMonths(1);
            return GetFutureKRX(assetType, nextMonth);
        }

        /// <summary>
        /// Lấy mã hợp đồng cho tháng trước
        /// </summary>
        /// <param name="assetType">Loại tài sản cơ sở</param>
        /// <returns>Mã hợp đồng tháng trước</returns>
        public static string GetPreviousMonthFutureKRX(string assetType = "VN30")
        {
            var currentDate = DateTime.Now;
            var previousMonth = currentDate.AddMonths(-1);
            return GetFutureKRX(assetType, previousMonth);
        }

        /// <summary>
        /// Lấy ngày đáo hạn của hợp đồng hiện tại
        /// </summary>
        /// <returns>DateTime của ngày đáo hạn</returns>
        public static DateTime GetCurrentExpiryDate()
        {
            var now = DateTime.Now;
            var thirdThursday = GetThirdThursday(now.Year, now.Month);

            // Nếu đã qua ngày đáo hạn, lấy ngày đáo hạn tháng sau
            if (now.Day > thirdThursday.Day)
            {
                var nextMonth = now.AddMonths(1);
                return GetThirdThursday(nextMonth.Year, nextMonth.Month);
            }

            return thirdThursday;
        }

        /// <summary>
        /// Kiểm tra xem có phải ngày đáo hạn không
        /// </summary>
        /// <param name="date">Ngày cần kiểm tra</param>
        /// <returns>True nếu là ngày đáo hạn</returns>
        public static bool IsExpiryDate(DateTime date)
        {
            var thirdThursday = GetThirdThursday(date.Year, date.Month);
            return date.Date == thirdThursday.Date;
        }

        /// <summary>
        /// Lấy số ngày còn lại đến ngày đáo hạn
        /// </summary>
        /// <returns>Số ngày còn lại</returns>
        public static int GetDaysToExpiry()
        {
            var expiryDate = GetCurrentExpiryDate();
            var daysRemaining = (expiryDate.Date - DateTime.Now.Date).Days;
            return Math.Max(0, daysRemaining);
        }

        /// <summary>
        /// Parse mã KRX để lấy thông tin
        /// </summary>
        /// <param name="krxCode">Mã KRX</param>
        /// <returns>Thông tin hợp đồng</returns>
        public static KRXContractInfo? ParseKRXCode(string krxCode)
        {
            if (string.IsNullOrEmpty(krxCode) || krxCode.Length < 9)
                return null;

            try
            {
                var assetCode = krxCode[3].ToString();
                var yearCode = krxCode[4];
                var monthCode = krxCode[5];

                var assetType = assetCode == "1" ? "VN30" : "VN100";

                // Reverse lookup year
                var year = 0;
                foreach (var kvp in YearMapping)
                {
                    if (kvp.Value == yearCode)
                    {
                        year = kvp.Key;
                        break;
                    }
                }

                // Reverse lookup month
                var month = 0;
                foreach (var kvp in MonthMapping)
                {
                    if (kvp.Value == monthCode)
                    {
                        month = kvp.Key;
                        break;
                    }
                }

                if (year == 0 || month == 0)
                    return null;

                var expiryDate = GetThirdThursday(year, month);

                return new KRXContractInfo
                {
                    Code = krxCode,
                    AssetType = assetType,
                    ExpiryYear = year,
                    ExpiryMonth = month,
                    ExpiryDate = expiryDate,
                    YearCode = yearCode,
                    MonthCode = monthCode
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Hiển thị thông tin hợp đồng
        /// </summary>
        /// <param name="assetType">Loại tài sản</param>
        public static void PrintContractInfo(string assetType = "VN30")
        {
            var krxCode = GetFutureKRX(assetType);
            var contractInfo = ParseKRXCode(krxCode);
            var expiryDate = GetCurrentExpiryDate();
            var daysToExpiry = GetDaysToExpiry();

            Console.WriteLine($"\n╔════════════════════════════════════════════════════════╗");
            Console.WriteLine($"║          📊 THÔNG TIN HỢP ĐỒNG PHÁI SINH              ║");
            Console.WriteLine($"╚════════════════════════════════════════════════════════╝");
            Console.WriteLine($"\n  🏷️  Mã KRX:          {krxCode}");
            Console.WriteLine($"  📈 Tài sản cơ sở:   {assetType}");
            Console.WriteLine($"  📅 Tháng đáo hạn:   {contractInfo?.ExpiryMonth:D2}/{contractInfo?.ExpiryYear}");
            Console.WriteLine($"  🗓️  Ngày đáo hạn:    {expiryDate:yyyy-MM-dd (dddd)}");
            Console.WriteLine($"  ⏳ Còn lại:         {daysToExpiry} ngày");
            Console.WriteLine($"\n  📋 Mã tháng sau:    {GetNextMonthFutureKRX(assetType)}");
            Console.WriteLine($"  📋 Mã tháng trước:  {GetPreviousMonthFutureKRX(assetType)}");
            Console.WriteLine($"\n════════════════════════════════════════════════════════\n");
        }

        // ═══════════════════════════════════════════════════════
        // SIMPLE SYMBOL GETTER
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get symbols by type
        /// </summary>
        /// <param name="type">Type: derivative, vnindex, vn30, stock, hnx</param>
        /// <returns>Array of symbols</returns>
        public static async Task<string[]> GetSymbolsAsync(string type)
        {
            try
            {
                var _httpClient = new HttpClient();

                var url = $"https://api.dnse.com.vn/chart-api/symbols?type={type.ToLower()}";
                var response = await _httpClient.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                    return Array.Empty<string>();

                var content = await response.Content.ReadAsStringAsync();
                var jsonDoc = JsonDocument.Parse(content);

                if (jsonDoc.RootElement.TryGetProperty("symbols", out var symbolsElement))
                {
                    return symbolsElement.EnumerateArray()
                        .Select(s => s.GetString() ?? "")
                        .Where(s => !string.IsNullOrEmpty(s))
                        .ToArray();
                }

                return Array.Empty<string>();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }


    }

    /// <summary>
    /// Thông tin hợp đồng KRX
    /// </summary>
    public class KRXContractInfo
    {
        public string Code { get; set; } = string.Empty;
        public string AssetType { get; set; } = string.Empty;
        public int ExpiryYear { get; set; }
        public int ExpiryMonth { get; set; }
        public DateTime ExpiryDate { get; set; }
        public char YearCode { get; set; }
        public char MonthCode { get; set; }

        public override string ToString()
        {
            return $"{Code} - {AssetType} - Expiry: {ExpiryDate:yyyy-MM-dd}";
        }
    }
}
