using AutoTrade.Models;
using AutoTrade.Utils;
using NAudio.SoundFont;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace AutoTrade.Clients
{
    /// <summary>
    /// Entrade Client - Kết nối và giao dịch với Entrade API
    /// </summary>
    public class EntradeClient
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl = "https://services.entrade.com.vn/";

        // Authentication
        public string? UsernameEntrade { get; set; }
        public string? PasswordEntrade { get; set; }
        public string? Token { get; set; }
        public string? CreatedTimeToken { get; set; }

        // Account info
        public string? InvestorId { get; set; }
        public int? InvestorAccountId { get; set; }

        public EntradeClient()
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        public EntradeClient(string username, string password) : this()
        {
            UsernameEntrade = username;
            PasswordEntrade = password;
        }

        #region Authentication

        /// <summary>
        /// Đăng nhập Entrade
        /// </summary>
        public async Task<bool> AuthenticateAsync(string? username = null, string? password = null)
        {
            try
            {
                var url = $"{_baseUrl}entrade-api/v2/auth";

                var payload = new
                {
                    username = username ?? UsernameEntrade,
                    password = password ?? PasswordEntrade
                };

                var response = await _httpClient.PostAsJsonAsync(url, payload);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                Token = result.GetProperty("token").GetString();
                CreatedTimeToken = DateTime.Now.ToString("O");

                Logger.Success("[ENTRADE] Đăng nhập thành công!");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Đăng nhập thất bại: {ex.Message}");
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
                var url = $"{_baseUrl}entrade-api/investors/_me";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                InvestorId = result.GetProperty("investorId").ToString();

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetAccountInfo: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy số dư tài khoản
        /// </summary>
        public async Task<JsonElement?> GetAccountBalanceAsync()
        {
            try
            {
                var url = $"{_baseUrl}entrade-api/account_balances/{InvestorId}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                InvestorAccountId = result.GetProperty("investorAccountId").GetInt32();

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetAccountBalance: {ex.Message}");
                return null;
            }
        }

        public async Task<JsonElement?> GetAccountBalanceAsync_Demo()
        {
            try
            {
                var url = $"{_baseUrl}papertrade-entrade-api/account_balances/{InvestorId}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                InvestorAccountId = result.GetProperty("investorAccountId").GetInt32();

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetAccountBalance: {ex.Message}");
                return null;
            }
        }
        /// <summary>
        /// Validate token và lấy thông tin account
        /// </summary>
        public async Task<bool> ValidateTokenAsync(string? username = null, string? password = null)
        {
            try
            {
                await AuthenticateAsync(username ?? UsernameEntrade, password ?? PasswordEntrade);

                //await Task.Delay(2000); // Đợi 1 giây để token được cập nhật

                //if (InvestorId == null) { await GetAccountInfoAsync(); }
                //if (InvestorAccountId == null) { await GetAccountBalanceAsync(); }

                if (UsernameEntrade == null) UsernameEntrade = username;
                if (PasswordEntrade == null) PasswordEntrade = password;

                Logger.Success("[ENTRADE] Validate token thành công!");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi validate token: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Trading Operations

        /// <summary>
        /// Kiểm tra thời gian giao dịch hợp lệ
        /// </summary>
        private bool IsValidTradingTime()
        {
            var now = DateTime.Now.TimeOfDay;
            var startTime = new TimeSpan(8, 5, 0);
            var endTime = new TimeSpan(15, 0, 0);

            if (now < startTime || now > endTime)
            {
                Logger.Warning("[ENTRADE] Chỉ được đặt lệnh từ 08:05 đến 15:00");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Đặt lệnh
        /// </summary>
        public async Task<Deal?> OrderAsync(
            string symbol,
            string side,
            decimal price,
            int volume,
            string orderType = "LO",
            int? bankMarginPortfolioId = null,
            bool isDemo = true)
        {
            if (!IsValidTradingTime())
            {
                return null;
            }

            try
            {
                var url = $"{_baseUrl}{(isDemo ? "papertrade-" : "")}entrade-api/derivative/orders";

                if (orderType.ToUpper() != "LO")
                {
                    price = 0.0m; // Market order price set to 0
                }
                else
                {
                    price = Math.Round(price, 1); // Round price
                }

                    var payload = new
                    {
                        symbol = symbol.ToUpper(),
                        side = side.ToUpper(),
                        orderType = orderType.ToUpper(),
                        price = price,
                        quantity = volume,
                        bankMarginPortfolioId = bankMarginPortfolioId ?? (isDemo ? 32 : 37),
                        investorId = InvestorId
                    };

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.PostAsJsonAsync(url, payload);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                var orderId = result.GetProperty("id").GetInt64();

                Logger.Success($"[ENTRADE] Đặt lệnh {orderType} thành công: {orderId}");
                return new Deal(result);
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi đặt lệnh: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Hủy lệnh
        /// </summary>
        public async Task<bool> CancelOrderAsync(long orderId, bool isDemo = true)
        {
            try
            {
                var url = $"{_baseUrl}{(isDemo ? "papertrade-" : "")}entrade-api/derivative/orders/{orderId}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.DeleteAsync(url);
                response.EnsureSuccessStatusCode();

                Logger.Success($"[ENTRADE] Hủy lệnh {orderId} thành công!");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi hủy lệnh: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Kiểm tra thời gian có nằm ngoài giờ giao dịch không
        /// </summary>
        private bool IsOutsideTradingHours()
        {
            var now = DateTime.Now.TimeOfDay;
            var lunchStart = new TimeSpan(11, 30, 0);
            var lunchEnd = new TimeSpan(13, 0, 0);
            var cutoff = new TimeSpan(14, 30, 0);

            return (now >= lunchStart && now < lunchEnd) || now >= cutoff;
        }

        /// <summary>
        /// Hủy tất cả lệnh đang chờ
        /// </summary>
        public async Task CancelAllOrdersAsync(bool isDemo = true)
        {
            if (IsOutsideTradingHours())
            {
                Logger.Warning($"[ENTRADE] Không hủy được lệnh do ngoài giờ giao dịch. Hiện tại: {DateTime.Now:HH:mm:ss}");
                return;
            }

            try
            {
                var orders = await GetOrdersAsync(0, 10000, isDemo);
                if (orders == null) return;

                var data = orders.Value.GetProperty("data").EnumerateArray();
                var finalized = new HashSet<string> { "canceled", "filled", "rejected", "expired", "doneforday" };

                foreach (var order in data)
                {
                    try
                    {
                        var status = order.GetProperty("orderStatus").GetString()?.ToLower();
                        var orderId = order.GetProperty("id").GetInt64();

                        if (!string.IsNullOrEmpty(status) && !finalized.Contains(status))
                        {
                            await CancelOrderAsync(orderId, isDemo);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"[ENTRADE] Lỗi khi hủy lệnh: {ex.Message}");
                    }
                }

                Logger.Success("[ENTRADE] Đã hủy tất cả lệnh chờ!");
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi CancelAllOrders: {ex.Message}");
            }
        }

        /// <summary>
        /// Đóng deal
        /// </summary>
        public async Task<bool> CloseDealAsync(long dealId, bool isDemo = true)
        {
            try
            {
                var url = $"{_baseUrl}{(isDemo ? "papertrade-" : "")}entrade-api/derivative/deals/{dealId}/_close_deal";

                var payload = new
                {
                    orderType = "LO",
                    triggeredBy = "close-deal"
                };

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.PostAsJsonAsync(url, payload);
                response.EnsureSuccessStatusCode();

                Logger.Success($"[ENTRADE] Đóng deal {dealId} thành công!");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi đóng deal: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Đóng tất cả deals
        /// </summary>
        public async Task CloseAllDealsAsync(bool isDemo = true)
        {
            try
            {
                var deals = await GetDealsAsync(0, 1, isDemo);
                if (deals == null) return;

                var data = deals.Value.GetProperty("data").EnumerateArray();
                var activeIds = new List<long>();

                foreach (var deal in data)
                {
                    var status = deal.GetProperty("status").GetString()?.ToUpper();
                    if (status == "ACTIVE")
                    {
                        activeIds.Add(deal.GetProperty("id").GetInt64());
                    }
                }

                if (activeIds.Count == 0)
                {
                    Logger.Info("[ENTRADE] Không có deal nào để đóng");
                    return;
                }

                foreach (var id in activeIds)
                {
                    await CloseDealAsync(id, isDemo);
                }

                Logger.Success("[ENTRADE] Đã đóng tất cả deals!");
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi CloseAllDeals: {ex.Message}");
            }
        }

        /// <summary>
        /// Đóng deal theo investor account ID
        /// </summary>
        public async Task<bool> CloseDealByInvestorAccountIdAsync(int? investorAccountId = null, bool isDemo = true)
        {
            try
            {
                var accountId = investorAccountId ?? InvestorAccountId;
                var deal = await GetActiveDealAsync(accountId?.ToString(), isDemo);

                if (deal != null)
                {
                    return await CloseDealAsync(deal.Id, isDemo);
                }

                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi CloseDealByInvestorAccountId: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Query Operations

        /// <summary>
        /// Lấy danh sách lệnh
        /// </summary>
        public async Task<JsonElement?> GetOrdersAsync(int start = 0, int end = 10000, bool isDemo = true)
        {
            try
            {
                var url = $"{_baseUrl}{(isDemo ? "papertrade-" : "")}entrade-api/derivative/orders?investorId={InvestorId}&_start={start}&_end={end}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                return await response.Content.ReadFromJsonAsync<JsonElement>();
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetOrders: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy danh sách lệnh đang chờ
        /// </summary>
        public async Task<List<JsonElement>?> GetPendingOrdersAsync(bool isDemo = true)
        {
            try
            {
                var orders = await GetOrdersAsync(0, 10000, isDemo);
                if (orders == null) return null;

                var data = orders.Value.GetProperty("data").EnumerateArray();
                var finalized = new HashSet<string> { "canceled", "filled", "rejected", "expired", "doneforday" };
                var pendingOrders = new List<JsonElement>();

                foreach (var order in data)
                {
                    var status = order.GetProperty("orderStatus").GetString()?.ToLower();
                    if (!string.IsNullOrEmpty(status) && !finalized.Contains(status))
                    {
                        pendingOrders.Add(order);
                    }
                }

                return pendingOrders;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetPendingOrders: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy danh sách deals
        /// investorAccountId: tiểu khoản
        /// _start: index lấy deal đầu tiên
        /// _end: index lấy deal cuối cùng
        /// _sort: field dùng để sort
        /// _order: thứ tự
        /// </summary>
        public async Task<JsonElement?> GetDealsAsync(int start = 0, int end = 1, bool isDemo = true)
        {
            try
            {
                var url = $"{_baseUrl}{(isDemo ? "papertrade-" : "")}entrade-api/derivative/deals?investorId={InvestorId}&_start={start}&_end={end}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                return await response.Content.ReadFromJsonAsync<JsonElement>();
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetDeals: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy deal đang mở
        /// </summary>
        public async Task<Deal?> GetActiveDealAsync(string? investorAccountId = null, bool is_demo = true)
        {
            //try
            //{
                var accountId = investorAccountId ?? InvestorAccountId?.ToString();
                var deals = await GetDealsAsync(0,2,is_demo);

                if (deals == null) return null;

                var data = deals.Value.GetProperty("data").EnumerateArray();

                foreach (var dealJson in data)
                {
                    var status = dealJson.GetProperty("status").GetString();
                    var dealAccountId = dealJson.GetProperty("investorAccountId").GetInt32().ToString();

                    if (string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase) && string.Equals(dealAccountId, accountId, StringComparison.OrdinalIgnoreCase))
                    {
                        return new Deal(dealJson);
                    }
                }

                return null;
            //}
            //catch (Exception ex)
            //{
            //    Logger.Error($"[ENTRADE] Lỗi GetActiveDeal: {ex.Message}");
            //    return null;
            //}
        }

        /// <summary>
        /// Lấy tổng khối lượng đang mở
        /// </summary>
        public async Task<int> GetTotalOpenQuantityAsync(int? investorAccountId = null, bool isDemo = true)
        {
            var activeDeal = await GetActiveDealAsync(investorAccountId?.ToString(), isDemo);
            return activeDeal?.OpenQuantity ?? 0;
        }

        /// <summary>
        /// Lấy tổng khối lượng lệnh đang chờ
        /// </summary>
        public async Task<int> GetTotalPendingQuantityAsync(int? investorAccountId = null)
        {
            try
            {
                var pendingOrders = await GetPendingOrdersAsync();
                if (pendingOrders == null || pendingOrders.Count == 0) return 0;

                int totalQuantity = 0;
                foreach (var order in pendingOrders)
                {
                    totalQuantity += order.GetProperty("quantity").GetInt32();
                }

                return totalQuantity;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetTotalPendingQuantity: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Lấy giá hòa vốn
        /// </summary>
        public async Task<decimal?> GetBreakEvenPriceAsync(int? investorAccountId = null, bool is_demo=true)
        {
            try
            {
                var accountId = investorAccountId ?? InvestorAccountId;
                var activeDeal = await GetActiveDealAsync(accountId?.ToString(), is_demo);

                return activeDeal?.BreakEvenPrice;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetBreakEvenPrice: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy thông tin sức mua phái sinh (Derivative Buying Power)
        /// </summary>
        /// <param name="symbol">Mã chứng khoán phái sinh (VD: VN30F2512)</param>
        /// <param name="price">Giá tham chiếu</param>
        /// <param name="side">Chiều: NB (Long) hoặc NS (Short)</param>
        /// <param name="bankMarginPortfolioId">ID gói vay (mặc định = 32 cho demo, 37 cho prod)</param>
        /// <param name="isDemo">Demo mode hay Production</param>
        /// <returns>BuyingPower object hoặc null nếu lỗi</returns>
        public async Task<BuyingPower?> GetBuyingPowerAsync(
            string symbol,
            decimal price,
            string side = "NB",
            int? bankMarginPortfolioId = null,
            bool isDemo = true)
        {
            try
            {
                if (string.IsNullOrEmpty(InvestorId))
                {
                    Logger.Error("[ENTRADE] InvestorId is required");
                    return null;
                }

                var portfolioId = bankMarginPortfolioId ?? (isDemo ? 32 : 37);

                var url = $"{_baseUrl}{(isDemo ? "papertrade-" : "")}entrade-api/derivative/investors/{InvestorId}/ppse?" +
                          $"bankMarginPortfolio={portfolioId}&" +
                          $"price={price}&" +
                          $"symbol={symbol.ToUpper()}&" +
                          $"side={side.ToUpper()}";

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {Token}");

                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var result = await response.Content.ReadFromJsonAsync<JsonElement>();

                // ✅ Convert Entrade format to standard BuyingPower format
                var buyingPower = new BuyingPower
                {
                    InvestorId = JsonHelper.GetString(result, "investorId"),
                    InvestorAccountId = JsonHelper.GetString(result, "investorAccountId"),
                    PPSE = JsonHelper.GetDecimal(result, "ppse"),
                    Qmax = JsonHelper.GetInt32(result, "qmax"),
                    Price = JsonHelper.GetDecimal(result, "price"),

                    // Set PP0 = PPSE for Entrade
                    PP0 = JsonHelper.GetDecimal(result, "ppse"),
                    PP0Long = JsonHelper.GetDecimal(result, "ppse"),
                    PP0Short = JsonHelper.GetDecimal(result, "ppse"),

                    // Determine QmaxLong/QmaxShort based on side
                    QmaxLong = side.ToUpper() == "NB" ? JsonHelper.GetInt32(result, "qmax") : 0,
                    QmaxShort = side.ToUpper() == "NS" ? JsonHelper.GetInt32(result, "qmax") : 0,

                    TradeQuantity = JsonHelper.GetInt32(result, "qmax"),

                    // Default limits
                    InstrumentPositionLimitLong = -1,
                    UnderlyingPositionLimitLong = -1,
                    InstrumentPositionLimitShort = -1,
                    UnderlyingPositionLimitShort = -1
                };

                Logger.Success($"[ENTRADE] ✅ Lấy buying power thành công: {symbol} @ {price:N1}");
                Logger.Info($"[ENTRADE] Side: {side} | Qmax: {buyingPower.Qmax} | PPSE: {buyingPower.PPSE:N0}");

                return buyingPower;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetBuyingPower: {ex.Message}");
                return null;
            }
        }


        /// <summary>
        /// Lấy buying power với giá hiện tại từ market
        /// </summary>
        /// <param name="symbol">Mã chứng khoán phái sinh</param>
        /// <param name="side">Chiều: NB (Long) hoặc NS (Short)</param>
        /// <param name="bankMarginPortfolioId">ID gói vay</param>
        /// <param name="isDemo">Demo mode hay Production</param>
        /// <returns>BuyingPower object hoặc null nếu lỗi</returns>
        public async Task<BuyingPower?> GetBuyingPowerWithCurrentPriceAsync(
            string symbol,
            string side = "NB",
            int? bankMarginPortfolioId = null,
            bool isDemo = true)
        {
            try
            {
                // Get current price from active deal or use a default price
                var activeDeal = await GetActiveDealAsync(InvestorAccountId?.ToString(), isDemo);
                decimal price = 0;

                if (activeDeal != null)
                {
                    price = activeDeal.BreakEvenPrice;
                }
                else
                {
                    // Fallback: use a reasonable default price (you might want to get from market data)
                    Logger.Warning($"[ENTRADE] No active deal found, using default price estimation");
                    price = 1900m; // Default price for VN30F
                }

                return await GetBuyingPowerAsync(symbol, price, side, bankMarginPortfolioId, isDemo);
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetBuyingPowerWithCurrentPrice: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy buying power cho cả Long và Short
        /// </summary>
        /// <param name="symbol">Mã chứng khoán phái sinh</param>
        /// <param name="price">Giá tham chiếu</param>
        /// <param name="bankMarginPortfolioId">ID gói vay</param>
        /// <param name="isDemo">Demo mode hay Production</param>
        /// <returns>Tuple (Long BuyingPower, Short BuyingPower)</returns>
        public async Task<(BuyingPower? Long, BuyingPower? Short)> GetBuyingPowerBothSidesAsync(
            string symbol,
            decimal price,
            int? bankMarginPortfolioId = null,
            bool isDemo = true)
        {
            try
            {
                var longTask = GetBuyingPowerAsync(symbol, price, "NB", bankMarginPortfolioId, isDemo);
                var shortTask = GetBuyingPowerAsync(symbol, price, "NS", bankMarginPortfolioId, isDemo);

                await Task.WhenAll(longTask, shortTask);

                var longBP = await longTask;
                var shortBP = await shortTask;

                if (longBP != null && shortBP != null)
                {
                    Logger.Success($"[ENTRADE] ✅ Buying Power - Long Qmax: {longBP.Qmax} | Short Qmax: {shortBP.Qmax}");
                }

                return (longBP, shortBP);
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetBuyingPowerBothSides: {ex.Message}");
                return (null, null);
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
                Logger.Error($"[ENTRADE] Lỗi GetOHLCVData: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lấy bars (nến)
        /// </summary>
        public async Task<List<(long time, decimal open, decimal high, decimal low, decimal close, long volume)>?> GetBarsAsync(
            string symbol,
            string timeframe,
            int daysLookback = 30)
        {
            try
            {
                var startTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (86400 * daysLookback);
                var endTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                var rawData = await GetOHLCVDataAsync("derivative", symbol, startTime, endTime, timeframe);
                if (rawData == null) return null;

                var data = rawData.Value;
                var times = data.GetProperty("t").EnumerateArray().Select(x => x.GetInt64()).ToList();
                var opens = data.GetProperty("o").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var highs = data.GetProperty("h").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var lows = data.GetProperty("l").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var closes = data.GetProperty("c").EnumerateArray().Select(x => x.GetDecimal()).ToList();
                var volumes = data.GetProperty("v").EnumerateArray().Select(x => x.GetInt64()).ToList();

                var bars = new List<(long, decimal, decimal, decimal, decimal, long)>();
                for (int i = 0; i < times.Count; i++)
                {
                    bars.Add((times[i], opens[i], highs[i], lows[i], closes[i], volumes[i]));
                }

                return bars;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ENTRADE] Lỗi GetBars: {ex.Message}");
                return null;
            }
        }

        #endregion

        public void Dispose()
        {
            _httpClient?.Dispose();
        }
    }
}
