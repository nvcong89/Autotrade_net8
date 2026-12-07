using AutoTrade.Models;
using AutoTrade.Utils;
//using Microsoft.AspNetCore.Mvc.ViewFeatures;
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

namespace AutoTrade.Clients
{
    /// <summary>
    /// DNSE Client - Kết nối và giao dịch với DNSE API
    /// </summary>
    public class DNSEClient
    {
        private readonly HttpClient _httpClient;
        private readonly SoundManager? _soundManager;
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

        // Mail reader for OTP
        private MailReader? _mailReader;

        public DNSEClient(SoundManager? soundManager = null)
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            _soundManager = soundManager;
        }

        public DNSEClient(string email, string password) : this()
        {
            EmailDNSE = email;
            PasswordDNSE = password;
        }

        /// <summary>
        /// Thiết lập MailReader để tự động đọc OTP
        /// </summary>
        public void SetMailReader(MailReader mailReader)
        {
            _mailReader = mailReader;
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

        /// <summary>
        /// Gửi email OTP
        /// </summary>
        public async Task<bool> GetOTPAsync()
        {
            try
            {
                var url = $"{_baseUrl}auth-service/api/email-otp";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                Logger.Info("[DNSE] Gửi email OTP thành công!");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Gửi email OTP thất bại: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Đọc SmartOTP (từ console hoặc tự động từ email)
        /// </summary>
        public async Task<string?> ReadSmartOTPAsync(string? otp = null)
        {
            if (!string.IsNullOrEmpty(otp))
            {
                OTP = otp;
                return OTP;
            }

            // Nếu có MailReader, tự động đọc từ email
            if (_mailReader != null)
            {
                Logger.Info("[DNSE] Đang đọc OTP từ email...");
                var sentAfter = DateTime.UtcNow.AddMinutes(-2);
                OTP = await _mailReader.GetOTPAsync(sentAfter);

                if (!string.IsNullOrEmpty(OTP))
                {
                    Logger.Success($"[DNSE] Đã đọc OTP từ email: {OTP}");
                    return OTP;
                }
            }

            // Fallback: nhập từ console
            Console.Write("Nhập mã SmartOTP: ");
            OTP = Console.ReadLine();
            return OTP;
        }

        /// <summary>
        /// Lấy Trading Token
        /// </summary>
        public async Task<bool> GetTradingTokenAsync(string otp)
        {
            try
            {
                var url = $"{_baseUrl}order-service/trading-token";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");
                _httpClient.DefaultRequestHeaders.Add("otp", otp);

                var response = await _httpClient.PostAsync(url, null);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                TradingToken = result.GetProperty("tradingToken").GetString();

                Logger.Success("[DNSE] Lấy Trading Token thành công!");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi get trading token: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Refresh token khi hết hạn
        /// </summary>
        public async Task RefreshTokenAsync()
        {
            Logger.Info("[DNSE] Đang refresh token...");

            await AuthenticateAsync();

            var sendAfter = DateTime.UtcNow;
            await GetOTPAsync();

            while (true)
            {
                try
                {
                    var otp = await ReadSmartOTPAsync();
                    if (!string.IsNullOrEmpty(otp) && await GetTradingTokenAsync(otp))
                    {
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warning($"[DNSE] Lỗi khi lấy OTP: {ex.Message}");
                    await Task.Delay(5000);
                }
            }

            Logger.Info("[DNSE] Đang lưu token...");
            await SaveTokenJsonAsync();
            Logger.Success("[DNSE] Đã lưu token thành công!");
        }

        /// <summary>
        /// Validate token và refresh nếu cần
        /// </summary>
        public async Task ValidateTokenAsync()
        {
            var tokenFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "token_dnse.json");

            await AuthenticateAsync();

            if (!File.Exists(tokenFile))
            {
                Logger.Warning("[DNSE] File token không tồn tại, đang tạo mới...");
                await RefreshTokenAsync();
                return;
            }

            var tokens = await ReadTokenJsonAsync();
            if (tokens == null)
            {
                await RefreshTokenAsync();
                return;
            }

            var tokenData = tokens.Value.GetProperty("token");
            var createdTimeStr = tokenData.GetProperty("createdTime").GetString();
            var createdTime = DateTime.Parse(createdTimeStr!);
            var timeDiff = DateTime.Now - createdTime;

            if (timeDiff < TimeSpan.FromHours(7))
            {
                Token = tokenData.GetProperty("token").GetString();
                TradingToken = tokens.Value.GetProperty("trading_token").GetProperty("trading_token").GetString();

                Logger.Success("[DNSE] Đọc token từ file thành công!");
            }
            else
            {
                Logger.Warning("[DNSE] Token đã hết hạn, đang refresh...");
                await RefreshTokenAsync();
            }
        }

        #endregion

        #region Token Management

        /// <summary>
        /// Lưu token ra file JSON
        /// </summary>
        public async Task SaveTokenJsonAsync()
        {
            var tokenFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "token_dnse.json");

            var data = new
            {
                token = new
                {
                    createdTime = DateTime.Now.ToString("O"),
                    token = Token
                },
                trading_token = new
                {
                    createdTime = DateTime.Now.ToString("O"),
                    trading_token = TradingToken
                }
            };

            try
            {
                var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(tokenFile, json);
                Logger.Success($"[DNSE] Đã lưu token vào {tokenFile}");
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi khi lưu token: {ex.Message}");
            }
        }

        /// <summary>
        /// Đọc token từ file JSON
        /// </summary>
        public async Task<JsonElement?> ReadTokenJsonAsync()
        {
            var tokenFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "token_dnse.json");

            try
            {
                if (!File.Exists(tokenFile))
                {
                    Logger.Warning($"[DNSE] Không tìm thấy file {tokenFile}");
                    return null;
                }

                var json = await File.ReadAllTextAsync(tokenFile);
                var data = JsonSerializer.Deserialize<JsonElement>(json);

                Logger.Success($"[DNSE] Đã đọc token từ {tokenFile}");
                return data;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi khi đọc token: {ex.Message}");
                return null;
            }
        }

        #endregion

        #region Trading Operations

        /// <summary>
        /// Đặt lệnh
        /// </summary>
        public async Task<Deal?> OrderAsync(
            string symbol,
            string account,
            string side,
            decimal price,
            int volume,
            string orderType = "MTL",
            int? loanPackageId = null)
        {
            try
            {
                // Xác định URL dựa vào loại symbol
                var url = symbol.Length > 3
                    ? $"{_baseUrl}order-service/derivative/orders"
                    : $"{_baseUrl}order-service/v2/orders";

                var loan = loanPackageId ?? LoanPackageId;

                // LO thì giữ nguyên giá, các loại khác set = 0
                if (!orderType.Equals("LO", StringComparison.OrdinalIgnoreCase))
                {
                    price = 0.0m;
                }

                var payload = new
                {
                    accountNo = account,
                    loanPackageId = loan,
                    orderType = orderType,
                    price = Math.Round(price, 1),
                    quantity = volume,
                    side = side,
                    symbol = symbol
                };

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");
                _httpClient.DefaultRequestHeaders.Add("Trading-Token", TradingToken);

                var response = await _httpClient.PostAsJsonAsync(url, payload);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                Logger.Success($"[DNSE] Đặt lệnh thành công! {side} {symbol} {volume}@{price}");

                // ✅ Phát âm thanh mở deal
                _soundManager?.PlaySound("open_deal");

                return new Deal(result);
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi đặt lệnh: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Hủy lệnh
        /// </summary>
        public async Task<bool> CancelOrderAsync(long orderId, string? accountNo = null)
        {
            try
            {
                var account = accountNo ?? InvestorAccountId;
                if (string.IsNullOrEmpty(account))
                {
                    throw new InvalidOperationException("Account number is required");
                }

                var url = $"{_baseUrl}order-service/derivative/orders/{orderId}?accountNo={account}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");
                _httpClient.DefaultRequestHeaders.Add("Trading-Token", TradingToken);

                var response = await _httpClient.DeleteAsync(url);
                response.EnsureSuccessStatusCode();

                Logger.Success($"[DNSE] Hủy lệnh {orderId} thành công!");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi hủy lệnh: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Hủy tất cả lệnh đang chờ
        /// </summary>
        public async Task CancelAllPendingOrdersAsync()
        {
            try
            {
                var pendingOrders = await GetPendingOrdersAsync();
                if (pendingOrders == null || pendingOrders.Count == 0)
                {
                    Logger.Info("[DNSE] Không có lệnh chờ nào để hủy");
                    return;
                }

                foreach (var order in pendingOrders)
                {
                    try
                    {
                        var orderId = order.GetProperty("id").GetInt64();
                        await CancelOrderAsync(orderId);
                        Logger.Info($"[DNSE] Đã hủy lệnh {orderId}");
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"[DNSE] Lỗi khi hủy lệnh: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi CancelAllPendingOrders: {ex.Message}");
            }
        }

        #endregion

        #region Query Operations

        /// <summary>
        /// Lấy danh sách lệnh
        /// </summary>
        public async Task<JsonElement?> GetOrdersAsync(string? accountNo = null)
        {
            try
            {
                var account = accountNo ?? InvestorAccountId;
                var url = $"{_baseUrl}order-service/derivative/orders?accountNo={account}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                return await response.Content.ReadFromJsonAsync<JsonElement>();
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetOrders: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy danh sách lệnh đang chờ
        /// </summary>
        public async Task<List<JsonElement>?> GetPendingOrdersAsync(string? accountNo = null)
        {
            try
            {
                var ordersData = await GetOrdersAsync(accountNo);
                if (ordersData == null) return null;

                var orders = ordersData.Value.GetProperty("orders").EnumerateArray();
                var pendingOrders = new List<JsonElement>();

                foreach (var order in orders)
                {
                    var status = order.GetProperty("orderStatus").GetString()?.ToLower();
                    if (status == "pending" || status == "pendingnew" || status == "new")
                    {
                        pendingOrders.Add(order);
                    }
                }

                return pendingOrders;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetPendingOrders: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy danh sách deals
        /// </summary>
        public async Task<JsonElement?> GetDealsAsync(string? accountNo = null)
        {
            try
            {
                var account = accountNo ?? InvestorAccountId;
                var url = $"{_baseUrl}derivative-core/deals?accountNo={account}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                return await response.Content.ReadFromJsonAsync<JsonElement>();
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetDeals: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy deal đang mở
        /// </summary>
        public async Task<Deal?> GetActiveDealAsync(string? accountNo = null)
        {
            try
            {
                var account = accountNo ?? InvestorAccountId;
                var dealsData = await GetDealsAsync(account);

                if (dealsData == null) return null;

                var deals = dealsData.Value.GetProperty("data").EnumerateArray();

                foreach (var dealJson in deals)
                {
                    var dealAccountNo = dealJson.GetProperty("accountNo").GetString();
                    var status = dealJson.GetProperty("status").GetString()?.ToLower();

                    if (dealAccountNo == account &&
                        (status == "open" || status == "filled" || status == "active" || status == "partiallyfilled"))
                    {
                        return new Deal(dealJson);
                    }
                }

                return null;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetActiveDeal: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy tổng khối lượng đang mở
        /// </summary>
        public async Task<int> GetTotalOpenQuantityAsync(string? accountNo = null)
        {
            var activeDeal = await GetActiveDealAsync(accountNo);
            return activeDeal?.OpenQuantity ?? 0;
        }

        /// <summary>
        /// Đóng deal
        /// </summary>
        public async Task<bool> CloseDealAsync(long dealId)
        {
            try
            {
                var url = $"{_baseUrl}derivative-core/deals/{dealId}/close";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");
                _httpClient.DefaultRequestHeaders.Add("Trading-Token", TradingToken);

                var response = await _httpClient.PostAsync(url, null);
                response.EnsureSuccessStatusCode();

                Logger.Success($"[DNSE] Đóng deal {dealId} thành công!");

                // ✅ Phát âm thanh đóng deal
                _soundManager?.PlaySound("close_deal");

                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi đóng deal: {ex.Message}");
                // ✅ Phát âm thanh lỗi
                _soundManager?.PlayError();
                return false;
            }
        }

        /// <summary>
        /// Đóng deal theo account
        /// </summary>
        public async Task<bool> CloseDealByAccountAsync(string? accountNo = null)
        {
            try
            {
                var deal = await GetActiveDealAsync(accountNo);
                if (deal != null)
                {
                    return await CloseDealAsync(deal.Id);
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi CloseDealByAccount: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Lấy thông tin tài khoản tiền mặt
        /// </summary>
        public async Task<JsonElement?> GetCashAccountAsync(string? accountNo = null)
        {
            try
            {
                var account = accountNo ?? InvestorAccountId;
                var url = $"{_baseUrl}derivative-core/cash-accounts?accountNo={account}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                return await response.Content.ReadFromJsonAsync<JsonElement>();
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetCashAccount: {ex.Message}");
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

                Logger.Debug($"[DNSE] ✅ Đã lấy {bars.Count}/{times.Count} bars cho {symbol} ({timeframe})");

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

        /// <summary>
        /// Lấy bars với limit số lượng
        /// </summary>
        public async Task<List<Bar>?> GetBarsWithLimitAsync(
            string symbol,
            string timeframe,
            int limit = 500,
            string type = "derivative")
        {
            try
            {
                // Calculate days needed based on timeframe and limit
                var daysNeeded = CalculateDaysNeeded(timeframe, limit);

                var bars = await GetBarsAsync(symbol, timeframe, daysNeeded, type);

                if (bars == null || bars.Count == 0)
                    return null;

                // Take only the requested number of bars (most recent)
                if (bars.Count > limit)
                {
                    bars = bars.Skip(bars.Count - limit).ToList();
                }

                Logger.Info($"[DNSE] Trả về {bars.Count} bars (requested: {limit})");

                return bars;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetBarsWithLimit: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Tính số ngày cần thiết để lấy đủ số lượng bars
        /// </summary>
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

        /// <summary>
        /// Lấy danh sách mã phái sinh từ market data
        /// </summary>
        public async Task<List<DerivativeContract>?> GetDerivativeContractsAsync(string underlying = "VN30")
        {
            try
            {
                if (string.IsNullOrEmpty(Token))
                {
                    Logger.Error("[DNSE] Token chưa được khởi tạo");
                    return null;
                }

                // API lấy danh sách symbols từ market
                var url = $"{_baseUrl}/tradingview/search?query={underlying}&type=derivative&exchange=HOSE";

                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("Authorization", $"Bearer {Token}");
                request.Headers.Add("Accept", "application/json");

                var response = await _httpClient.SendAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Logger.Error($"[DNSE] GetDerivativeContracts failed: {response.StatusCode}");
                    Logger.Error($"[DNSE] Error: {errorContent}");
                    return null;
                }

                var content = await response.Content.ReadAsStringAsync();
                Logger.Info($"[DNSE] GetDerivativeContracts response: {content}");

                var jsonDoc = JsonDocument.Parse(content);
                var root = jsonDoc.RootElement;

                var contracts = new List<DerivativeContract>();

                // DNSE trả về array trực tiếp hoặc trong data
                JsonElement dataArray;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    dataArray = root;
                }
                else if (root.TryGetProperty("data", out var data))
                {
                    dataArray = data;
                }
                else
                {
                    Logger.Error("[DNSE] Response format không hợp lệ");
                    return null;
                }

                foreach (var item in dataArray.EnumerateArray())
                {
                    try
                    {
                        var symbol = JsonHelper.GetString(item, "symbol");

                        // Chỉ lấy các mã phái sinh của underlying
                        if (!symbol.StartsWith(underlying, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var contract = new DerivativeContract
                        {
                            Symbol = symbol,
                            Name = JsonHelper.GetString(item, "description"),
                            Underlying = underlying,
                            Status = "ACTIVE",
                        };

                        // Parse expiry date từ symbol (VD: VN30F2501 -> 2025-01)
                        var expiryDate = ParseExpiryDateFromSymbol(symbol);
                        if (expiryDate.HasValue)
                        {
                            contract.ExpiryDate = expiryDate.Value;
                        }

                        contracts.Add(contract);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"[DNSE] Lỗi parse contract: {ex.Message}");
                        continue;
                    }
                }

                Logger.Success($"[DNSE] ✅ Đã lấy {contracts.Count} contracts cho {underlying}");
                return contracts;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] GetDerivativeContracts exception: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Parse ngày đáo hạn từ symbol
        /// VD: VN30F2501 -> 2025-01 -> Thứ 5 thứ 3 của tháng 1/2025
        /// </summary>
        private DateTime? ParseExpiryDateFromSymbol(string symbol)
        {
            try
            {
                // Format: VN30F2501 hoặc VN30F25012
                // Lấy 4 số cuối: 2501 -> 25 = năm, 01 = tháng

                var match = System.Text.RegularExpressions.Regex.Match(symbol, @"F(\d{2})(\d{2})");
                if (!match.Success)
                    return null;

                var yearStr = match.Groups[1].Value;
                var monthStr = match.Groups[2].Value;

                var year = 2000 + int.Parse(yearStr);
                var month = int.Parse(monthStr);

                if (month < 1 || month > 12)
                    return null;

                // Tính thứ 5 thứ 3 của tháng
                return FutureKRXHelper.GetThirdThursday(year, month);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Lấy mã phái sinh tháng hiện tại từ quote API
        /// </summary>
        public async Task<string?> GetCurrentDerivativeSymbolAsync(string underlying = "VN30")
        {
            try
            {
                // Method 1: Dùng KRX Helper để tạo symbol
                var krxSymbol = FutureKRXHelper.GetFutureKRX(underlying);

                // Verify symbol tồn tại bằng cách lấy quote
                var quote = await GetQuoteAsync(krxSymbol);

                if (quote != null)
                {
                    Logger.Success($"[DNSE] ✅ Verified symbol: {krxSymbol}");
                    return krxSymbol;
                }

                // Method 2: Fallback - thử format cũ
                var now = DateTime.Now;
                var year = now.Year % 100; // 2025 -> 25
                var month = now.Month;

                // Tính tháng đáo hạn
                var thirdThursday = FutureKRXHelper.GetThirdThursday(now.Year, now.Month);
                if (now.Day > thirdThursday.Day)
                {
                    month++;
                    if (month > 12)
                    {
                        month = 1;
                        year++;
                    }
                }

                var oldFormatSymbol = $"{underlying}F{year:D2}{month:D2}";
                quote = await GetQuoteAsync(oldFormatSymbol);

                if (quote != null)
                {
                    Logger.Success($"[DNSE] ✅ Verified symbol (old format): {oldFormatSymbol}");
                    return oldFormatSymbol;
                }

                Logger.Warning($"[DNSE] Không verify được symbol cho {underlying}");

                // Return KRX symbol anyway
                return krxSymbol;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] GetCurrentDerivativeSymbol exception: {ex.Message}");
                return FutureKRXHelper.GetFutureKRX(underlying);
            }
        }

        /// <summary>
        /// Lấy quote để verify symbol
        /// </summary>
        public async Task<Quote?> GetQuoteAsync(string symbol)
        {
            try
            {
                if (string.IsNullOrEmpty(Token))
                    return null;

                var url = $"{_baseUrl}/quote?symbol={symbol}";

                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.SendAsync(request);

                if (!response.IsSuccessStatusCode)
                    return null;

                var content = await response.Content.ReadAsStringAsync();
                var jsonDoc = JsonDocument.Parse(content);
                var root = jsonDoc.RootElement;

                if (!root.TryGetProperty("data", out var data))
                    return null;

                return new Quote
                {
                    Symbol = JsonHelper.GetString(data, "symbol"),
                    LastPrice = JsonHelper.GetDecimal(data, "lastPrice"),
                    Volume = JsonHelper.GetInt64(data, "volume"),
                    BidPrice = JsonHelper.GetDecimal(data, "bidPrice"),
                    AskPrice = JsonHelper.GetDecimal(data, "askPrice"),
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Lấy mã tháng tiếp theo
        /// </summary>
        public async Task<string?> GetNextMonthDerivativeSymbolAsync(string underlying = "VN30")
        {
            try
            {
                var krxSymbol = FutureKRXHelper.GetNextMonthFutureKRX(underlying);

                // Verify
                var quote = await GetQuoteAsync(krxSymbol);
                if (quote != null)
                {
                    Logger.Success($"[DNSE] ✅ Next month symbol: {krxSymbol}");
                    return krxSymbol;
                }

                // Fallback to old format
                var now = DateTime.Now.AddMonths(1);
                var year = now.Year % 100;
                var month = now.Month;

                var thirdThursday = FutureKRXHelper.GetThirdThursday(now.Year, now.Month);
                if (now.Day > thirdThursday.Day)
                {
                    month++;
                    if (month > 12)
                    {
                        month = 1;
                        year++;
                    }
                }

                var oldFormatSymbol = $"{underlying}F{year:D2}{month:D2}";
                return oldFormatSymbol;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] GetNextMonthDerivativeSymbol exception: {ex.Message}");
                return FutureKRXHelper.GetNextMonthFutureKRX(underlying);
            }
        }

        /// <summary>
        /// Hiển thị thông tin derivatives
        /// </summary>
        public async Task PrintDerivativeContractsAsync(string underlying = "VN30")
        {
            try
            {
                Console.WriteLine($"\n╔════════════════════════════════════════════════════════════════════════════╗");
                Console.WriteLine($"║          📊 THÔNG TIN HỢP ĐỒNG PHÁI SINH - {underlying,-30}║");
                Console.WriteLine($"╚════════════════════════════════════════════════════════════════════════════╝");

                // Get current month symbol
                var currentSymbol = await GetCurrentDerivativeSymbolAsync(underlying);
                var nextSymbol = await GetNextMonthDerivativeSymbolAsync(underlying);

                Console.WriteLine($"\n🔹 Current Month:");
                if (currentSymbol != null)
                {
                    Console.WriteLine($"   Symbol: {currentSymbol}");

                    var currentQuote = await GetQuoteAsync(currentSymbol);
                    if (currentQuote != null)
                    {
                        Console.WriteLine($"   Last Price: {currentQuote.LastPrice:N2}");
                        Console.WriteLine($"   Volume: {currentQuote.Volume:N0}");
                        Console.WriteLine($"   Bid/Ask: {currentQuote.BidPrice:N2} / {currentQuote.AskPrice:N2}");
                    }

                    var contractInfo = FutureKRXHelper.ParseKRXCode(currentSymbol);
                    if (contractInfo != null)
                    {
                        Console.WriteLine($"   Expiry: {contractInfo.ExpiryDate:yyyy-MM-dd (dddd)}");
                        Console.WriteLine($"   Days to Expiry: {(contractInfo.ExpiryDate - DateTime.Now).Days}");
                    }
                }

                Console.WriteLine($"\n🔹 Next Month:");
                if (nextSymbol != null)
                {
                    Console.WriteLine($"   Symbol: {nextSymbol}");

                    var nextQuote = await GetQuoteAsync(nextSymbol);
                    if (nextQuote != null)
                    {
                        Console.WriteLine($"   Last Price: {nextQuote.LastPrice:N2}");
                        Console.WriteLine($"   Volume: {nextQuote.Volume:N0}");
                    }

                    var contractInfo = FutureKRXHelper.ParseKRXCode(nextSymbol);
                    if (contractInfo != null)
                    {
                        Console.WriteLine($"   Expiry: {contractInfo.ExpiryDate:yyyy-MM-dd (dddd)}");
                    }
                }

                Console.WriteLine($"\n════════════════════════════════════════════════════════════════════════════\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] PrintDerivativeContracts exception: {ex.Message}");
            }
        }


        /// <summary>
        /// Lấy thông tin sức mua phái sinh (Derivative Buying Power)
        /// </summary>
        /// <param name="symbol">Mã chứng khoán phái sinh (VD: VN30F2501)</param>
        /// <param name="price">Giá tham chiếu</param>
        /// <param name="loanPackageId">ID gói vay (mặc định = 1306)</param>
        /// <param name="accountNo">Số tài khoản (mặc định lấy từ InvestorAccountId)</param>
        /// <returns>BuyingPower object hoặc null nếu lỗi</returns>
        public async Task<BuyingPower?> GetBuyingPowerAsync(
            string symbol,
            decimal price,
            int? loanPackageId = null,
            string? accountNo = null)
        {
            try
            {
                var account = accountNo ?? InvestorAccountId;
                if (string.IsNullOrEmpty(account))
                {
                    Logger.Error("[DNSE] Account number is required");
                    return null;
                }

                var loan = loanPackageId ?? LoanPackageId;

                var url = $"{_baseUrl}order-service/accounts/{account}/derivative-ppse?" +
                          $"symbol={symbol}&price={price}&loanPackageId={loan}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                var buyingPower = new BuyingPower(result);

                //Logger.Success($"[DNSE] ✅ Lấy buying power thành công: {symbol} @ {price:N1}");
                //Logger.Info($"[DNSE] PP0: {buyingPower.PP0:N0} | Qmax: {buyingPower.Qmax}");

                return buyingPower;
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetBuyingPower: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy buying power với giá hiện tại từ market
        /// </summary>
        /// <param name="symbol">Mã chứng khoán phái sinh</param>
        /// <param name="loanPackageId">ID gói vay</param>
        /// <param name="accountNo">Số tài khoản</param>
        /// <returns>BuyingPower object hoặc null nếu lỗi</returns>
        public async Task<BuyingPower?> GetBuyingPowerWithCurrentPriceAsync(
            string symbol,
            int? loanPackageId = null,
            string? accountNo = null)
        {
            try
            {
                // Lấy giá hiện tại từ quote
                var quote = await GetQuoteAsync(symbol);
                if (quote == null)
                {
                    Logger.Error($"[DNSE] Không lấy được quote cho {symbol}");
                    return null;
                }

                var price = quote.LastPrice;
                if (price <= 0)
                {
                    Logger.Warning($"[DNSE] Giá không hợp lệ, dùng giá trung bình bid/ask");
                    price = (quote.BidPrice + quote.AskPrice) / 2;
                }

                return await GetBuyingPowerAsync(symbol, price, loanPackageId, accountNo);
            }
            catch (Exception ex)
            {
                Logger.Error($"[DNSE] Lỗi GetBuyingPowerWithCurrentPrice: {ex.Message}");
                return null;
            }
        }



    }
}
