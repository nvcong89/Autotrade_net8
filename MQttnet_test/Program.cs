using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MQttnet_test
{
    public class AccountInfo
    {
        public string EmailDNSE { get; set; } = string.Empty;
        public string PasswordDNSE { get; set; } = string.Empty;
    }

    public class AuthResponse
    {
        public string token { get; set; } = string.Empty;
    }

    public class InvestorInfo
    {
        public string investorId { get; set; } = string.Empty;
    }

    public class TickData
    {
        public decimal matchPrice { get; set; }
    }

    class Program
    {
        private static string _symbol = string.Empty;
        private static string? investorId = null;
        private static string? token = null;
        private static IMqttClient? mqttClient;

        static async Task Main(string[] args)
        {
            // Thiết lập encoding UTF-8 cho console
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;

            Console.WriteLine("=== DNSE Trading Bot - MQTTnet 5.0 ===\n");

            // Khởi tạo thông tin tài khoản từ biến môi trường hoặc nhập thủ công
            var email = Environment.GetEnvironmentVariable("DNSE_EMAIL") ?? "";
            var pwd = Environment.GetEnvironmentVariable("DNSE_PASSWORD") ?? "";
            if (string.IsNullOrWhiteSpace(email))
            {
                Console.Write("Email DNSE: ");
                email = Console.ReadLine()?.Trim() ?? "";
            }
            if (string.IsNullOrWhiteSpace(pwd))
            {
                Console.Write("Password DNSE: ");
                pwd = Console.ReadLine() ?? "";
            }

            var accountInfo = new AccountInfo
            {
                EmailDNSE = email,
                PasswordDNSE = pwd
            };

            string username = accountInfo.EmailDNSE;
            string password = accountInfo.PasswordDNSE;

            // Lấy symbol future
            _symbol = "VN30F2512";
            Console.WriteLine($"Mã giao dịch: {_symbol}\n");

            try
            {
                // Xác thực
                Console.WriteLine("Đang xác thực...");
                token = await Authenticate(username, password);
                if (token != null)
                {
                    Console.WriteLine("Đang lấy thông tin nhà đầu tư...");
                    var investorInfo = await GetInvestorInfo(token);
                    if (investorInfo != null)
                    {
                        investorId = investorInfo.investorId;
                    }
                    else
                    {
                        throw new Exception("Không thể lấy thông tin nhà đầu tư.");
                    }
                }
                else
                {
                    throw new Exception("Xác thực thất bại.");
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"Lỗi: {e.Message}");
                Console.WriteLine("\nNhấn phím bất kỳ để thoát...");
                Console.ReadKey();
                return;
            }

            Console.WriteLine($"\nMã nhà đầu tư: {investorId}");
            Console.WriteLine($"Token: {token[..Math.Min(20, token.Length)]}...\n");

            // Kết nối MQTT
            await ConnectMqtt();

            // Giữ chương trình chạy
            Console.WriteLine("\n=== Bot đang chạy ===");
            Console.WriteLine("Nhấn Ctrl+C để thoát...\n");

            var cts = new CancellationTokenSource();
            Console.CancelKeyPress += async (s, e) =>
            {
                e.Cancel = true;
                Console.WriteLine("\n\nĐang tắt bot...");
                cts.Cancel();

                if (mqttClient != null && mqttClient.IsConnected)
                {
                    var disconnectOptions = new MqttClientDisconnectOptions
                    {
                        Reason = MqttClientDisconnectOptionsReason.NormalDisconnection
                    };
                    await mqttClient.DisconnectAsync(disconnectOptions);
                }
            };

            try
            {
                await Task.Delay(Timeout.Infinite, cts.Token);
            }
            catch (TaskCanceledException)
            {
                Console.WriteLine("Bot đã dừng.");
            }
        }

        static void CLog(string message)
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            Console.WriteLine($"[{timestamp}] {message}");
        }

        static async Task<string?> Authenticate(string username, string password)
        {
            try
            {
                using var httpClient = new HttpClient();
                httpClient.Timeout = TimeSpan.FromSeconds(30);

                var url = "https://api.dnse.com.vn/auth-service/login";

                var payload = new
                {
                    username = username,
                    password = password
                };

                var content = new StringContent(
                    JsonSerializer.Serialize(payload),
                    Encoding.UTF8,
                    "application/json"
                );

                var response = await httpClient.PostAsync(url, content);
                response.EnsureSuccessStatusCode();

                var responseBody = await response.Content.ReadAsStringAsync();
                var authResponse = JsonSerializer.Deserialize<AuthResponse>(responseBody);

                Console.WriteLine("[OK] Xác thực thành công!");
                return authResponse?.token;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[LỖI] Xác thực thất bại: {e.Message}");
                return null;
            }
        }

        static async Task<InvestorInfo?> GetInvestorInfo(string token)
        {
            try
            {
                using var httpClient = new HttpClient();
                httpClient.Timeout = TimeSpan.FromSeconds(30);

                var url = "https://api.dnse.com.vn/user-service/api/me";

                httpClient.DefaultRequestHeaders.Add("authorization", $"Bearer {token}");

                var response = await httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var responseBody = await response.Content.ReadAsStringAsync();
                var investorInfo = JsonSerializer.Deserialize<InvestorInfo>(responseBody);

                Console.WriteLine("[OK] Lấy thông tin nhà đầu tư thành công!");
                return investorInfo;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[LỖI] Không thể lấy thông tin nhà đầu tư: {e.Message}");
                return null;
            }
        }

        static string GetFutureKrx(string symbol)
        {
            var currentMonth = DateTime.Now.ToString("MMyy");
            return $"{symbol}F{currentMonth}";
        }

        static async Task ConnectMqtt()
        {
            var factory = new MqttClientFactory();
            mqttClient = factory.CreateMqttClient();

            var random = new Random();
            var clientId = $"dnse-price-json-mqtt-ws-sub-{random.Next(1000, 9999)}";

            Console.WriteLine($"MQTT Client ID: {clientId}");

            var options = new MqttClientOptions
            {
                ClientId = clientId,
                Credentials = new MqttClientCredentials(investorId, Encoding.UTF8.GetBytes(token ?? "")),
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

            mqttClient.ApplicationMessageReceivedAsync += e =>
            {
                try
                {
                    var payloadBytes = e.ApplicationMessage.Payload;
                    var payloadText = Encoding.UTF8.GetString(payloadBytes);

                    var tickData = JsonSerializer.Deserialize<TickData>(payloadText);

                    if (tickData != null)
                    {
                        CLog($"[TICK] Giá: {tickData.matchPrice:N2}");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[LỖI] Lỗi xử lý message: {ex.Message}");
                }
                return Task.CompletedTask;
            };

            mqttClient.ConnectedAsync += async e =>
            {
                CLog("[OK] Đã kết nối tới MQTT Broker!");

                try
                {
                    var topicFilter = new MqttTopicFilter
                    {
                        Topic = $"plaintext/quotes/krx/mdds/tick/v1/roundlot/symbol/{_symbol}",
                        QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce
                    };

                    var subscribeOptions = new MqttClientSubscribeOptions
                    {
                        TopicFilters = new List<MqttTopicFilter> { topicFilter }
                    };

                    var result = await mqttClient.SubscribeAsync(subscribeOptions);

                    CLog($"[OK] Đã đăng ký: plaintext/quotes/krx/mdds/tick/v1/roundlot/symbol/{_symbol}");

                    foreach (var item in result.Items)
                    {
                        if (item.ResultCode == MqttClientSubscribeResultCode.GrantedQoS0 ||
                            item.ResultCode == MqttClientSubscribeResultCode.GrantedQoS1 ||
                            item.ResultCode == MqttClientSubscribeResultCode.GrantedQoS2)
                        {
                            CLog($"[OK] Đăng ký thành công: {item.TopicFilter.Topic}");
                        }
                        else
                        {
                            CLog($"[LỖI] Đăng ký thất bại: {item.TopicFilter.Topic} - {item.ResultCode}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[LỖI] Lỗi đăng ký: {ex.Message}");
                }
            };

            mqttClient.DisconnectedAsync += async e =>
            {
                CLog($"[CẢNH BÁO] Mất kết nối MQTT Broker: {e.Reason}");

                if (e.ClientWasConnected)
                {
                    CLog("[THÔNG TIN] Đang thử kết nối lại sau 5 giây...");
                    await Task.Delay(TimeSpan.FromSeconds(5));

                    try
                    {
                        await mqttClient.ConnectAsync(options, CancellationToken.None);
                        CLog("[OK] Kết nối lại thành công!");
                    }
                    catch (Exception ex)
                    {
                        CLog($"[LỖI] Kết nối lại thất bại: {ex.Message}");
                    }
                }
            };

            try
            {
                CLog("Đang kết nối tới MQTT Broker...");
                await mqttClient.ConnectAsync(options, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[LỖI] Không thể kết nối: {ex.Message}");
                throw;
            }
        }
    }
}
