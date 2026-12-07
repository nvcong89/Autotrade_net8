using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AutoTrade.Models;
using AutoTrade.Utils;

namespace AutoTrade.Services
{
    public class AuthService
    {
        public static async Task<string?> Authenticate(string username, string password)
        {
            try
            {
                using var httpClient = new HttpClient();
                httpClient.Timeout = TimeSpan.FromSeconds(30);

                var url = "https://api.dnse.com.vn/auth-service/login";

                var payload = new { username, password };

                var content = new StringContent(
                    JsonSerializer.Serialize(payload),
                    Encoding.UTF8,
                    "application/json"
                );

                var response = await httpClient.PostAsync(url, content);
                response.EnsureSuccessStatusCode();

                var responseBody = await response.Content.ReadAsStringAsync();
                var authResponse = JsonSerializer.Deserialize<AuthResponse>(responseBody);

                Logger.Success("Xác thực thành công!");
                return authResponse?.token;
            }
            catch (Exception e)
            {
                Logger.Error($"Xác thực thất bại: {e.Message}");
                return null;
            }
        }

        public static async Task<InvestorInfo?> GetInvestorInfo(string token)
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

                Logger.Success("Lấy thông tin nhà đầu tư thành công!");
                return investorInfo;
            }
            catch (Exception e)
            {
                Logger.Error($"Không thể lấy thông tin nhà đầu tư: {e.Message}");
                return null;
            }
        }
    }
}
