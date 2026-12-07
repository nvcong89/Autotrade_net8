using AutoTrade.Models;
using AutoTrade.Utils;
using MQTTnet;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using Org.BouncyCastle.Tsp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AutoTrade.Services
{
    /// <summary>
    /// MQTT Service để nhận dữ liệu real-time từ DNSE với Auto-Reconnection
    /// </summary>
    public class MqttService : IDisposable
    {
        private IMqttClient? _mqttClient;
        private readonly string _investorId;
        private readonly string _token;
        private readonly string _symbol;
        private readonly string _resolution; // ✅ NEW: Resolution for OHLC (1, 5, 15,30,1H,1D etc.)

        // ═══════════════════════════════════════════════════════
        // ✅ CONNECTION STATE
        // ═══════════════════════════════════════════════════════
        private bool _isConnected = false;
        private bool _isDisposed = false;
        private bool _isManualDisconnect = false;
        private bool _isConnecting = false;

        // ═══════════════════════════════════════════════════════
        // ✅ RECONNECTION MANAGEMENT
        // ═══════════════════════════════════════════════════════
        private CancellationTokenSource? _reconnectCts;
        private int _reconnectAttempts = 0;
        private readonly int _maxReconnectAttempts = 10;
        private readonly int _initialReconnectDelay = 1000; // 1 second
        private readonly int _maxReconnectDelay = 60000; // 60 seconds

        // ═══════════════════════════════════════════════════════
        // ✅ HEALTH CHECK
        // ═══════════════════════════════════════════════════════
        private DateTime _lastMessageReceived = DateTime.Now;
        private Timer? _healthCheckTimer;
        private readonly int _healthCheckInterval = 60000; // 30 seconds
        private readonly int _staleConnectionTimeout = 60; // 60 seconds

        // ═══════════════════════════════════════════════════════
        // EVENTS
        // ═══════════════════════════════════════════════════════
        public event Action<TickData>? OnTickReceived;
        public event Action<TopPriceData>? OnTopPriceReceived;
        public event Action<StockInfoData>? OnStockInfoReceived;
        public event Action<Bar>? OnBarReceived;
        //public event Action<OHLCData>? OnOHLCReceived; // ✅ OHLC event
        public event Action? OnConnected;
        public event Action? OnDisconnected;
        public event Action<int>? OnReconnecting; // ✅ NEW: Reconnect attempt number
        public event Action? OnReconnectFailed; // ✅ NEW: Max retries exceeded

        public bool IsConnected => _isConnected && _mqttClient?.IsConnected == true;

        // ═══════════════════════════════════════════════════════
        // TOPICS
        // ═══════════════════════════════════════════════════════
        private string TickTopic => $"plaintext/quotes/krx/mdds/tick/v1/roundlot/symbol/{_symbol}";
        private string TopPriceTopic => $"plaintext/quotes/krx/mdds/topprice/v1/roundlot/symbol/{_symbol}";
        private string StockInfoTopic => $"plaintext/quotes/krx/mdds/stockinfo/v1/roundlot/symbol/{_symbol}";

        //private string OHLCTopic => $"plaintext/quotes/krx/mdds/v2/ohlc/derivative/{_resolution}/{_symbol}"; 

        public MqttService(string investorId, string token, string symbol)
        {
            _investorId = investorId;
            _token = token;
            _symbol = symbol;
        }

        // ═══════════════════════════════════════════════════════
        // ✅ CONNECT WITH RETRY LOGIC
        // ═══════════════════════════════════════════════════════
        public async Task<bool> ConnectAsync()
        {
            if (_isDisposed)
            {
                Logger.Warning("⚠️ Service is disposed, cannot connect");
                return false;
            }

            if (_isConnecting)
            {
                Logger.Warning("⚠️ Connection already in progress...");
                return false;
            }

            if (IsConnected)
            {
                Logger.Info("ℹ️ Already connected to MQTT");
                return true;
            }

            _isConnecting = true;
            _isManualDisconnect = false;

            try
            {
                Logger.Info("📡 Connecting to MQTT...");

                // Create new client if needed
                if (_mqttClient == null)
                {
                    var factory = new MqttClientFactory();
                    _mqttClient = factory.CreateMqttClient();

                    // Setup event handlers
                    _mqttClient.ApplicationMessageReceivedAsync += OnMessageReceived;
                    _mqttClient.ConnectedAsync += OnMqttConnected;
                    _mqttClient.DisconnectedAsync += OnMqttDisconnected;
                }

                // Generate client ID
                var random = new Random();
                var clientId = $"autotrade-mqtt-{random.Next(1000, 9999)}";
                Logger.Debug($"📝 MQTT Client ID: {clientId}");

                // Build options
                var options = new MqttClientOptions
                {
                    ClientId = clientId,
                    Credentials = new MqttClientCredentials(_investorId, Encoding.UTF8.GetBytes(_token)),
                    ChannelOptions = new MqttClientWebSocketOptions
                    {
                        Uri = "wss://datafeed-lts-krx.dnse.com.vn:443/wss",
                        TlsOptions = new MqttClientTlsOptions
                        {
                            UseTls = true,
                            AllowUntrustedCertificates = true,
                            IgnoreCertificateChainErrors = true,
                            IgnoreCertificateRevocationErrors = true
                        }
                    },
                    KeepAlivePeriod = TimeSpan.FromSeconds(1200),
                    Timeout = TimeSpan.FromSeconds(30)
                };

                // Connect
                var result = await _mqttClient.ConnectAsync(options, CancellationToken.None);

                if (result.ResultCode == MqttClientConnectResultCode.Success)
                {
                    _isConnected = true;
                    _reconnectAttempts = 0; // Reset counter on success
                    Logger.Success("✅ MQTT Connected!");
                    return true;
                }
                else
                {
                    Logger.Error($"❌ MQTT Connection failed: {result.ResultCode}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ MQTT Connection error: {ex.Message}");
                return false;
            }
            finally
            {
                _isConnecting = false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // ✅ SUBSCRIBE TO ALL TOPICS
        // ═══════════════════════════════════════════════════════
        public async Task SubscribeAsync(string? symbol = null)
        {
            if (_mqttClient == null || !_mqttClient.IsConnected)
            {
                Logger.Warning("⚠️ MQTT chưa kết nối!");
                return;
            }

            var targetSymbol = symbol ?? _symbol;

            try
            {
                var topicFilters = new List<MqttTopicFilter>
                {
                    new MqttTopicFilter
                    {
                        Topic = $"plaintext/quotes/krx/mdds/tick/v1/roundlot/symbol/{targetSymbol}",
                        QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce
                    },
                    new MqttTopicFilter
                    {
                        Topic = $"plaintext/quotes/krx/mdds/topprice/v1/roundlot/symbol/{targetSymbol}",
                        QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce
                    },
                    new MqttTopicFilter
                    {
                        Topic = $"plaintext/quotes/krx/mdds/stockinfo/v1/roundlot/symbol/{targetSymbol}",
                        QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce
                    },

                    // ✅ NEW: OHLC Topic
                    //new MqttTopicFilter
                    //{
                    //    Topic = $"plaintext/quotes/krx/mdds/v2/ohlc/stock/{_resolution}/{targetSymbol}",
                    //    QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce
                    //}

                };

                var subscribeOptions = new MqttClientSubscribeOptions
                {
                    TopicFilters = topicFilters
                };

                var result = await _mqttClient.SubscribeAsync(subscribeOptions);

                Logger.Info($"\n📡 Subscribe Results for {targetSymbol}:");

                foreach (var item in result.Items)
                {
                    var topicName = GetTopicName(item.TopicFilter.Topic);

                    if (item.ResultCode == MqttClientSubscribeResultCode.GrantedQoS0 ||
                        item.ResultCode == MqttClientSubscribeResultCode.GrantedQoS1 ||
                        item.ResultCode == MqttClientSubscribeResultCode.GrantedQoS2)
                    {
                        Logger.Success($"   ✅ {topicName}: Subscribe thành công");
                    }
                    else
                    {
                        Logger.Error($"   ❌ {topicName}: Subscribe thất bại ({item.ResultCode})");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MQTT] Lỗi subscribe: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // ✅ MANUAL DISCONNECT (NO AUTO-RECONNECT)
        // ═══════════════════════════════════════════════════════
        public async Task DisconnectAsync()
        {
            if (_mqttClient == null || !_mqttClient.IsConnected)
                return;

            try
            {
                _isManualDisconnect = true;

                // Cancel any reconnection attempts
                _reconnectCts?.Cancel();

                // Stop health check
                StopHealthCheck();

                var disconnectOptions = new MqttClientDisconnectOptions
                {
                    Reason = MqttClientDisconnectOptionsReason.NormalDisconnection
                };

                await _mqttClient.DisconnectAsync(disconnectOptions);

                _isConnected = false;
                Logger.Info("📡 MQTT Disconnected (manual)");
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Disconnect error: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // ✅ FORCE RECONNECT (PUBLIC METHOD)
        // ═══════════════════════════════════════════════════════
        public async Task ForceReconnectAsync()
        {
            Logger.Info("🔄 Force reconnecting...");

            _isManualDisconnect = false;
            _reconnectAttempts = 0;

            await DisconnectAsync();
            await Task.Delay(1000);
            await ConnectAsync();
        }

        // ═══════════════════════════════════════════════════════
        // ✅ CONNECTION EVENT HANDLERS
        // ═══════════════════════════════════════════════════════
        private async Task OnMqttConnected(MqttClientConnectedEventArgs e)
        {
            _isConnected = true;
            _reconnectAttempts = 0;

            Logger.Success("✅ MQTT Connected!");
            OnConnected?.Invoke();

            // Auto subscribe
            await SubscribeAsync();

            // Start health check
            StartHealthCheck();
        }

        private async Task OnMqttDisconnected(MqttClientDisconnectedEventArgs e)
        {
            _isConnected = false;

            // Stop health check
            StopHealthCheck();

            Logger.Warning($"⚠️ MQTT Disconnected: {e.Reason}");
            OnDisconnected?.Invoke();

            // Auto reconnect if not manual disconnect
            if (!_isManualDisconnect && !_isDisposed && e.ClientWasConnected)
            {
                await ReconnectAsync();
            }
        }

        // ═══════════════════════════════════════════════════════
        // ✅ RECONNECTION LOGIC WITH EXPONENTIAL BACKOFF
        // ═══════════════════════════════════════════════════════
        private async Task ReconnectAsync()
        {
            // Cancel any existing reconnect task
            _reconnectCts?.Cancel();
            _reconnectCts?.Dispose();
            _reconnectCts = new CancellationTokenSource();

            var token = _reconnectCts.Token;

            while (!_isDisposed && !_isManualDisconnect && !IsConnected)
            {
                try
                {
                    _reconnectAttempts++;

                    if (_reconnectAttempts > _maxReconnectAttempts)
                    {
                        Logger.Error($"❌ Max reconnection attempts ({_maxReconnectAttempts}) exceeded!");
                        OnReconnectFailed?.Invoke();
                        break;
                    }

                    // Calculate delay with exponential backoff
                    var delay = CalculateReconnectDelay(_reconnectAttempts);

                    Logger.Warning($"🔄 Reconnection attempt {_reconnectAttempts}/{_maxReconnectAttempts} in {delay / 1000}s...");
                    OnReconnecting?.Invoke(_reconnectAttempts);

                    await Task.Delay(delay, token);

                    if (token.IsCancellationRequested)
                        break;

                    // Try to reconnect
                    var success = await ConnectAsync();

                    if (success)
                    {
                        Logger.Success($"✅ Reconnected successfully after {_reconnectAttempts} attempts!");
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    Logger.Debug("Reconnection cancelled");
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Error($"❌ Reconnection error: {ex.Message}");
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // ✅ EXPONENTIAL BACKOFF CALCULATION
        // ═══════════════════════════════════════════════════════
        private int CalculateReconnectDelay(int attempt)
        {
            // Exponential backoff: 1s, 2s, 4s, 8s, 16s, 32s, 60s (max)
            var delay = _initialReconnectDelay * Math.Pow(2, attempt - 1);
            return (int)Math.Min(delay, _maxReconnectDelay);
        }

        // ═══════════════════════════════════════════════════════
        // ✅ HEALTH CHECK TIMER
        // ═══════════════════════════════════════════════════════
        private void StartHealthCheck()
        {
            StopHealthCheck();

            _healthCheckTimer = new Timer(
                async _ => await CheckConnectionHealthAsync(),
                null,
                _healthCheckInterval,
                _healthCheckInterval
            );

            Logger.Debug("🏥 Health check started");
        }

        private void StopHealthCheck()
        {
            _healthCheckTimer?.Dispose();
            _healthCheckTimer = null;
        }

        private async Task CheckConnectionHealthAsync()
        {
            try
            {
                // Lấy thời gian hiện tại theo múi giờ GMT+7 (Asia/Ho_Chi_Minh)
                var vietnamTimeZone = TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); // Windows
                                                                                                    // var vietnamTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"); // Linux/macOS

                var currentTimeGMT7 = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, vietnamTimeZone);
                var currentHour = currentTimeGMT7.Hour;
                var currentMinute = currentTimeGMT7.Minute;

                // Chỉ thực hiện health check từ 9h-11h30 và 13h-14h45 (GMT+7)
                bool isInMorningSession = (currentHour >= 9 && currentHour < 11) ||
                                         (currentHour == 11 && currentMinute <= 30);

                bool isInAfternoonSession = (currentHour >= 13 && currentHour < 14) ||
                                           (currentHour == 14 && currentMinute <= 45);

                if (!isInMorningSession && !isInAfternoonSession)
                {
                    Logger.Debug($"⏰ Health check skipped - Outside trading hours (Current: {currentTimeGMT7:HH:mm:ss} GMT+7)");
                    return;
                }


                if (!IsConnected)
                {
                    Logger.Debug("⚠️ Health check: Not connected");
                    return;
                }

                var timeSinceLastMessage = DateTime.Now - _lastMessageReceived;

                // If no message for specified timeout, consider connection stale
                if (timeSinceLastMessage.TotalSeconds > _staleConnectionTimeout)
                {
                    Logger.Warning($"⚠️ Stale connection detected! No data for {timeSinceLastMessage.TotalSeconds:F0}s");
                    Logger.Info("🔄 Forcing reconnection...");

                    // Force reconnect
                    //_isManualDisconnect = false;
                    //await DisconnectAsync();
                    //await Task.Delay(1000);
                    //await ReconnectAsync();

                    try
                    {
                        await ForceReconnectAsync();
                        await Task.Delay(2000);

                        if (IsConnected)
                        {
                            Logger.Success("✅ Reconnection successful!");
                        }
                        else
                        {
                            Logger.Warning("⚠️ Reconnection in progress...");
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"❌ Error: {ex.Message}");
                    }
                }
                else
                {
                    Logger.Debug($"✅ Health check OK (last message: {timeSinceLastMessage.TotalSeconds:F0}s ago)");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Health check error: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // MESSAGE HANDLER
        // ═══════════════════════════════════════════════════════
        private Task OnMessageReceived(MqttApplicationMessageReceivedEventArgs e)
        {
            try
            {
                // ✅ Update last message time for health check
                _lastMessageReceived = DateTime.Now;

                var topic = e.ApplicationMessage.Topic;
                var payloadBytes = e.ApplicationMessage.Payload;
                var payloadText = Encoding.UTF8.GetString(payloadBytes);

                // Route to appropriate handler
                if (topic.Contains("/tick/"))
                {
                    HandleTickData(payloadText);
                }
                else if (topic.Contains("/topprice/"))
                {
                    HandleTopPriceData(payloadText);
                }
                else if (topic.Contains("/stockinfo/"))
                {
                    HandleStockInfoData(payloadText);
                }
                //else if (topic.Contains("/ohlc/")) // ✅ NEW: OHLC handler
                //{
                //    HandleOHLCData(payloadText);
                //}
                else
                {
                    Logger.Debug($"[MQTT] Unknown topic: {topic}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MQTT] Lỗi xử lý message: {ex.Message}");
            }

            return Task.CompletedTask;
        }

        // ═══════════════════════════════════════════════════════
        // DATA HANDLERS
        // ═══════════════════════════════════════════════════════
        /// <summary>
        /// ✅ NEW: Handle OHLC data
        /// </summary>
        //private void HandleOHLCData(string payloadText)
        //{
        //    try
        //    {
        //        Logger.Debug($"[MQTT] Raw OHLC JSON: {payloadText}");

        //        var options = new System.Text.Json.JsonSerializerOptions
        //        {
        //            PropertyNameCaseInsensitive = true,
        //            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        //        };

        //        var ohlcData = System.Text.Json.JsonSerializer.Deserialize<OHLCData>(payloadText, options);

        //        if (ohlcData != null)
        //        {
        //            ohlcData.ReceivedTime = DateTime.Now;

        //            // ✅ Validate OHLC data
        //            if (!ohlcData.IsValid)
        //            {
        //                Logger.Warning($"[MQTT] Invalid OHLC: {ohlcData.Symbol} - O:{ohlcData.Open}, H:{ohlcData.High}, L:{ohlcData.Low}, C:{ohlcData.Close}");
        //                return;
        //            }

        //            Logger.Debug($"[MQTT] OHLC: {ohlcData.Symbol} [{ohlcData.Resolution}] " +
        //                       $"O:{ohlcData.Open:F2} H:{ohlcData.High:F2} L:{ohlcData.Low:F2} C:{ohlcData.Close:F2} " +
        //                       $"V:{ohlcData.Volume:N0} @ {ohlcData.Timestamp:HH:mm:ss}");

        //            // ✅ Emit event
        //            //OnOHLCReceived?.Invoke(ohlcData);

        //            // ✅ Optional: Convert to Bar and emit OnBarReceived
        //            if (OnBarReceived != null)
        //            {
        //                var bar = ohlcData.ToBar();
        //                OnBarReceived?.Invoke(bar);
        //            }
        //        }
        //    }
        //    catch (Exception ex)
        //    {
        //        Logger.Error($"[MQTT] Lỗi parse OHLC Data: {ex.Message}");
        //        Logger.Debug($"[MQTT] Payload: {payloadText}");
        //    }
        //}
        private void HandleTickData(string payloadText)
        {
            try
            {
                //Logger._debugMode=true;
                // ✅ Log raw JSON để debug
                Logger.Debug($"[MQTT] Raw Tick JSON: {payloadText}");

                var tickData = System.Text.Json.JsonSerializer.Deserialize<TickData>(payloadText);

                //if (tickData != null)
                //{
                //    tickData.timestamp = DateTime.Now;
                //    OnTickReceived?.Invoke(tickData);
                //}

                if (tickData != null)
                {
                    // ✅ Set ReceivedTime thay vì overwrite timestamp
                    tickData.ReceivedTime = DateTime.Now;

                    // ✅ Validate trước khi emit event
                    if (!tickData.IsValid)
                    {
                        Logger.Warning($"[MQTT] Invalid tick: {tickData.Symbol} - Price: {tickData.matchPrice}, Vol: {tickData.matchVolume}");
                        return;
                    }

                    OnTickReceived?.Invoke(tickData);
                }


            }
            catch (Exception ex)
            {
                Logger.Error($"[MQTT] Lỗi parse Tick Data: {ex.Message}");
                // ✅ Optional: Log payload để debug
                Logger.Debug($"[MQTT] Payload: {payloadText}");
            }
        }

        private void HandleTopPriceData(string payloadText)
        {
            try
            {
                var options = new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                };

                var topPriceData = System.Text.Json.JsonSerializer.Deserialize<TopPriceData>(payloadText, options);

                if (topPriceData != null)
                {
                    topPriceData.Timestamp = DateTime.Now;

                    if (topPriceData.BidLevels.Any() || topPriceData.AskLevels.Any())
                    {
                        Logger.Debug($"[MQTT] TopPrice: Bids={topPriceData.BidLevels.Count}, " +
                                   $"Asks={topPriceData.AskLevels.Count}, " +
                                   $"BestBid={topPriceData.BestBidPrice:F2}, " +
                                   $"BestAsk={topPriceData.BestAskPrice:F2}");
                    }

                    OnTopPriceReceived?.Invoke(topPriceData);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MQTT] Lỗi parse Top Price Data: {ex.Message}");
            }
        }

        private void HandleStockInfoData(string payloadText)
        {
            try
            {
                var options = new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                };

                var stockInfoData = System.Text.Json.JsonSerializer.Deserialize<StockInfoData>(payloadText, options);

                if (stockInfoData != null)
                {
                    stockInfoData.Timestamp = DateTime.Now;

                    Logger.Debug($"[MQTT] StockInfo: " +
                               $"ForeignBuy={stockInfoData.ForeignBuy:N0}, " +
                               $"ForeignSell={stockInfoData.ForeignSell:N0}, " +
                               $"ForeignNet={stockInfoData.ForeignNet:N0}");

                    OnStockInfoReceived?.Invoke(stockInfoData);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MQTT] Lỗi parse Stock Info Data: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════
        private string GetTopicName(string topic)
        {
            if (topic.Contains("/tick/")) return "Tick Data";
            if (topic.Contains("/topprice/")) return "Top Price";
            if (topic.Contains("/stockinfo/")) return "Stock Info";
            if (topic.Contains("/ohlc/")) return "OHLC Data"; // ✅ NEW
            return "Unknown";
        }

        // ═══════════════════════════════════════════════════════
        // ✅ DISPOSE
        // ═══════════════════════════════════════════════════════
        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _isManualDisconnect = true;

            // Cancel reconnection
            _reconnectCts?.Cancel();
            _reconnectCts?.Dispose();

            // Stop health check
            StopHealthCheck();

            // Disconnect
            if (_mqttClient != null)
            {
                try
                {
                    _mqttClient.DisconnectAsync().Wait(TimeSpan.FromSeconds(5));
                    _mqttClient.Dispose();
                }
                catch (Exception ex)
                {
                    Logger.Debug($"Error disposing MQTT client: {ex.Message}");
                }
            }

            Logger.Debug("🧹 MqttService disposed");
        }
    }
}
