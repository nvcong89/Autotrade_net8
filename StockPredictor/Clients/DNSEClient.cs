
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using StockPredictor.Utils;
using StockPredictor.Models;


namespace StockPredictor.Clients
{
    /// <summary>
    /// DNSE Client - Kết nối và giao dịch với DNSE API
    /// </summary>
    public class DNSEClient
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl = "https://api.dnse.com.vn/";

        // Thêm vào đầu class
        private static readonly TimeZoneInfo VietnamTimeZone = TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); // UTC+7
        private static readonly TimeSpan MarketOpenTime = new TimeSpan(9, 0, 0); // 9:00 AM
        private static readonly TimeSpan MarketCloseTime = new TimeSpan(14, 45, 0); // 2:45 PM (tùy thị trường)

        // Authentication
        public string? EmailDNSE { get; set; }
        public string? PasswordDNSE { get; set; }
        public string? Token { get; set; }
        public string? TradingToken { get; set; }
        public string? CreatedTimeToken { get; set; }

        // Account info
        public string? InvestorId { get; set; }
        public string? InvestorAccountId { get; set; }
        public string? OTP { get; set; }
        public int LoanPackageId { get; set; } = 1306;



        public DNSEClient()
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        public DNSEClient(string email, string password) : this()
        {
            EmailDNSE = email;
            PasswordDNSE = password;
        }


        #region Authentication

        /// <summary>
        /// Đăng nhập DNSE
        /// </summary>
        public async Task<bool> AuthenticateAsync(string? username = null, string? password = null)
        {
            try
            {
                var url = $"{_baseUrl}auth-service/login";

                var payload = new
                {
                    username = username ?? EmailDNSE,
                    password = password ?? PasswordDNSE
                };

                var response = await _httpClient.PostAsJsonAsync(url, payload);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                Token = result.GetProperty("token").GetString();
                CreatedTimeToken = DateTime.Now.ToString("O"); // ISO 8601 format

                Logger.Success("Đăng nhập thành công! (DNSE)");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Đăng nhập thất bại: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Lấy thông tin tài khoản
        /// </summary>
        public async Task<JsonElement?> GetAccountInfoAsync()
        {
            try
            {
                var url = $"{_baseUrl}user-service/api/me";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                InvestorId = result.GetProperty("investorId").GetString();

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetAccountInfo: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy danh sách tiểu khoản
        /// </summary>
        public async Task<JsonElement?> GetSubAccountsAsync()
        {
            try
            {
                var url = $"{_baseUrl}order-service/accounts";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                InvestorAccountId = result.GetProperty("default").GetProperty("id").GetString();

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetSubAccounts: {ex.Message}");
                return null;
            }
        }


        #endregion

        #region Market Data

        /// <summary>
        /// Lấy dữ liệu OHLCV
        /// </summary>
        public async Task<JsonElement?> GetOHLCVDataAsync(
            string type,
            string symbol,
            long fromTime,
            long toTime,
            string resolution = "15")
        {
            try
            {
                var url = $"https://api.dnse.com.vn/chart-api/v2/ohlcs/{type}?from={fromTime}&to={toTime}&symbol={symbol}&resolution={resolution}";

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                return await response.Content.ReadFromJsonAsync<JsonElement>();
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetOHLCVData: {ex.Message}");
                return null;
            }
        }


        #endregion

        public void Dispose()
        {
            _httpClient?.Dispose();
        }
        /// <summary>
        /// Lấy bars (nến)
        /// </summary>
        /// <param name="symbol">Mã chứng khoán</param>
        /// <param name="timeframe">Khung thời gian: 1m, 3m, 5m, 15m, 30m, 1h, 1d, 1w, 1M</param>
        /// <param name="daysLookback">Số ngày lấy dữ liệu (mặc định 30)</param>
        /// <param name="type">Loại: stock, derivative, index</param>
        /// <returns>List of Bar objects</returns>
        /// # **resolution**: 1, 3, 5, 15, 30, 1H, 1D, 1W (nến 1/3/5/... phút)
        public async Task<List<Bar>?> GetBarsAsync(
            string symbol,
            string timeframe,
            int daysLookback = 30,
            string type = "derivative")
        {
            try
            {
                // Chuyển đổi timeframe
                var tf = ConvertTimeframe(timeframe);

                var startTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (86400 * daysLookback);
                var endTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                var rawData = await GetOHLCVDataAsync(type, symbol, startTime, endTime, tf);
                if (rawData == null)
                {
                    Logger.Error($"[DNSE] Không lấy được dữ liệu OHLCV cho {symbol}");
                    return null;
                }

                var data = rawData.Value;

                // Extract arrays
                var times = data.GetProperty("t").EnumerateArray().Select(x => x.GetInt64()).ToList();
                var opens = data.GetProperty("o").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var highs = data.GetProperty("h").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var lows = data.GetProperty("l").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var closes = data.GetProperty("c").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var volumes = data.GetProperty("v").EnumerateArray().Select(x => x.GetInt64()).ToList();

                // Validate data consistency
                if (times.Count != opens.Count || times.Count != highs.Count ||
                    times.Count != lows.Count || times.Count != closes.Count || times.Count != volumes.Count)
                {
                    Logger.Error($"[DNSE] Dữ liệu không đồng nhất: times={times.Count}, opens={opens.Count}");
                    return null;
                }

                // Convert to List<Bar>
                var bars = new List<Bar>();

                for (int i = 0; i < times.Count; i++)
                {
                    try
                    {
                        // ✅ Convert to Vietnam time
                        var openTimeUtc = DateTimeOffset.FromUnixTimeSeconds(times[i]).UtcDateTime;
                        var openTimeVietnam = TimeZoneInfo.ConvertTimeFromUtc(openTimeUtc, VietnamTimeZone);

                        // ✅ Adjust to market time
                        openTimeVietnam = AdjustToMarketTime(openTimeVietnam, timeframe);
                        var closeTimeVietnam = CalculateCloseTime(openTimeVietnam, timeframe);


                        //// Convert Unix timestamp to DateTime
                        //var openTime = DateTimeOffset.FromUnixTimeSeconds(times[i]).DateTime;

                        //// Calculate close time based on timeframe
                        //var closeTime = CalculateCloseTime(openTime, timeframe);

                        var bar = new Bar
                        {
                            OpenTime = openTimeVietnam,
                            CloseTime = closeTimeVietnam,
                            Open = opens[i],
                            High = highs[i],
                            Low = lows[i],
                            Close = closes[i],
                            Volume = volumes[i]
                        };

                        // Validate bar data
                        if (bar.High < bar.Low)
                        {
                            Logger.Warning($"[DNSE] Invalid bar at {openTimeVietnam}: High < Low");
                            continue;
                        }

                        if (bar.Close > bar.High || bar.Close < bar.Low)
                        {
                            Logger.Warning($"[DNSE] Invalid bar at {openTimeVietnam}: Close outside High/Low range");
                            continue;
                        }

                        if (bar.Open > bar.High || bar.Open < bar.Low)
                        {
                            Logger.Warning($"[DNSE] Invalid bar at {openTimeVietnam}: Open outside High/Low range");
                            continue;
                        }

                        bars.Add(bar);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"[DNSE] Lỗi parse bar index {i}: {ex.Message}");
                        continue;
                    }
                }

                if (bars.Count == 0)
                {
                    Logger.Error($"[DNSE] Không có bar hợp lệ nào được tạo");
                    return null;
                }

                Logger.Success($"[DNSE] ✅ Đã lấy {bars.Count}/{times.Count} bars cho {symbol} ({timeframe})");

                return bars;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetBars: {ex.Message}");
                Logger.Error($"[DNSE] Stack trace: {ex.StackTrace}");
                return null;
            }
        }
        /// <summary>
        /// Điều chỉnh về giờ mở cửa (9:00 AM)
        /// </summary>
        private DateTime AdjustToMarketTime(DateTime time, string timeframe)
        {
            if (timeframe == "1d" || timeframe == "1w" || timeframe == "1M")
            {
                return new DateTime(time.Year, time.Month, time.Day,
                    MarketOpenTime.Hours, MarketOpenTime.Minutes, MarketOpenTime.Seconds);
            }
            return time;
        }

        /// <summary>
        /// Tính toán thời gian đóng cửa của bar dựa trên timeframe
        /// </summary>
        //private DateTime CalculateCloseTime(DateTime openTime, string timeframe)
        //{
        //    return timeframe.ToLower() switch
        //    {
        //        "1m" or "1" => openTime.AddMinutes(1),
        //        "3m" or "3" => openTime.AddMinutes(3),
        //        "5m" or "5" => openTime.AddMinutes(5),
        //        "15m" or "15" => openTime.AddMinutes(15),
        //        "30m" or "30" => openTime.AddMinutes(30),
        //        "1h" or "60" => openTime.AddHours(1),
        //        "2h" or "120" => openTime.AddHours(2),
        //        "4h" or "240" => openTime.AddHours(4),
        //        "1d" or "d" => openTime.AddDays(1),
        //        "1w" or "w" => openTime.AddDays(7),
        //        "1m" or "m" => openTime.AddMonths(1),
        //        _ => openTime.AddDays(1) // Default to 1 day
        //    };
        //}

        private DateTime CalculateCloseTime(DateTime openTime, string timeframe)
        {
            switch (timeframe.ToLower())
            {
                case "1m": return openTime.AddMinutes(1);
                case "3m": return openTime.AddMinutes(3);
                case "5m": return openTime.AddMinutes(5);
                case "15m": return openTime.AddMinutes(15);
                case "30m": return openTime.AddMinutes(30);
                case "1h": return openTime.AddHours(1);
                case "4h": return openTime.AddHours(4);
                case "1d":
                    return new DateTime(openTime.Year, openTime.Month, openTime.Day,
                        MarketCloseTime.Hours, MarketCloseTime.Minutes, MarketCloseTime.Seconds);
                case "1w":
                    var friday = openTime.AddDays(5 - (int)openTime.DayOfWeek);
                    return new DateTime(friday.Year, friday.Month, friday.Day,
                        MarketCloseTime.Hours, MarketCloseTime.Minutes, MarketCloseTime.Seconds);
                case "1M":
                    var lastDay = new DateTime(openTime.Year, openTime.Month,
                        DateTime.DaysInMonth(openTime.Year, openTime.Month));
                    return new DateTime(lastDay.Year, lastDay.Month, lastDay.Day,
                        MarketCloseTime.Hours, MarketCloseTime.Minutes, MarketCloseTime.Seconds);
                default:
                    return openTime.AddHours(1);
            }
        }

        /// <summary>
        /// Chuyển đổi timeframe sang format API
        /// </summary>
        private string ConvertTimeframe(string timeframe)
        {
            return timeframe.ToLower() switch
            {
                "1m" or "1" => "1",
                "3m" or "3" => "3",
                "5m" or "5" => "5",
                "15m" or "15" => "15",
                "30m" or "30" => "30",
                "1h" or "60" => "60",
                "2h" or "120" => "120",
                "4h" or "240" => "240",
                "1d" or "d" => "1D",
                "1w" or "w" => "1W",
                "1m" or "m" => "1M",
                _ => "1D" // Default to daily
            };
        }

        
        private int CalculateDaysNeeded(string timeframe, int limit)
        {
            return timeframe.ToLower() switch
            {
                "1m" or "1" => Math.Max(1, (limit / (24 * 60)) + 1), // 1 minute
                "3m" or "3" => Math.Max(1, (limit / (24 * 20)) + 1), // 3 minutes
                "5m" or "5" => Math.Max(1, (limit / (24 * 12)) + 1), // 5 minutes
                "15m" or "15" => Math.Max(1, (limit / (24 * 4)) + 1), // 15 minutes
                "30m" or "30" => Math.Max(1, (limit / (24 * 2)) + 1), // 30 minutes
                "1h" or "60" => Math.Max(1, (limit / 24) + 1), // 1 hour
                "2h" or "120" => Math.Max(1, (limit / 12) + 1), // 2 hours
                "4h" or "240" => Math.Max(1, (limit / 6) + 1), // 4 hours
                "1d" or "d" => limit, // 1 day
                "1w" or "w" => limit * 7, // 1 week
                "1m" or "m" => limit * 30, // 1 month
                _ => limit
            };
        }

        /// <summary>
        /// Lấy bars trong khoảng thời gian cụ thể
        /// </summary>
        public async Task<List<Bar>?> GetBarsInRangeAsync(
            string symbol,
            string timeframe,
            DateTime startDate,
            DateTime endDate,
            string type = "derivative")
        {
            try
            {
                var startTime = new DateTimeOffset(startDate).ToUnixTimeSeconds();
                var endTime = new DateTimeOffset(endDate).ToUnixTimeSeconds();

                var tf = ConvertTimeframe(timeframe);

                var rawData = await GetOHLCVDataAsync(type, symbol, startTime, endTime, tf);
                if (rawData == null)
                    return null;

                var data = rawData.Value;

                var times = data.GetProperty("t").EnumerateArray().Select(x => x.GetInt64()).ToList();
                var opens = data.GetProperty("o").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var highs = data.GetProperty("h").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var lows = data.GetProperty("l").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var closes = data.GetProperty("c").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var volumes = data.GetProperty("v").EnumerateArray().Select(x => x.GetInt64()).ToList();

                var bars = new List<Bar>();

                for (int i = 0; i < times.Count; i++)
                {
                    var openTime = DateTimeOffset.FromUnixTimeSeconds(times[i]).DateTime;
                    var closeTime = CalculateCloseTime(openTime, timeframe);

                    bars.Add(new Bar
                    {
                        OpenTime = openTime,
                        CloseTime = closeTime,
                        Open = opens[i],
                        High = highs[i],
                        Low = lows[i],
                        Close = closes[i],
                        Volume = volumes[i]
                    });
                }

                Logger.Success($"[DNSE] ✅ Đã lấy {bars.Count} bars từ {startDate:yyyy-MM-dd} đến {endDate:yyyy-MM-dd}");

                return bars;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetBarsInRange: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy bar mới nhất
        /// </summary>
        public async Task<Bar?> GetLatestBarAsync(
            string symbol,
            string timeframe,
            string type = "derivative")
        {
            try
            {
                var bars = await GetBarsAsync(symbol, timeframe, 1, type);

                if (bars == null || bars.Count == 0)
                    return null;

                return bars.Last();
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetLatestBar: {ex.Message}");
                return null;
            }
        }


    }
}
