// File: StockPredictor/Utils/AccountLoader.cs
using System;
using System.IO;
using System.Text.Json;
using StockPredictor.Models;

namespace StockPredictor.Utils
{
    /// <summary>
    /// Load thông tin tài khoản từ file JSON
    /// </summary>
    public static class AccountLoader
    {
        private const string DEFAULT_ACCOUNT_FILE = "AccountInfo.json";

        /// <summary>
        /// Load account info từ file JSON
        /// </summary>
        /// <param name="filePath">Đường dẫn file (null = dùng default)</param>
        /// <returns>AccountInfo hoặc null nếu lỗi</returns>
        public static AccountInfo? LoadFromFile(string? filePath = null)
        {
            try
            {
                // Sử dụng file mặc định nếu không chỉ định
                var path = filePath ?? DEFAULT_ACCOUNT_FILE;

                // Kiểm tra file tồn tại
                if (!File.Exists(path))
                {
                    Console.WriteLine($"❌ File không tồn tại: {path}");
                    return null;
                }

                // Đọc file JSON
                var jsonContent = File.ReadAllText(path);

                // Deserialize
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                };

                var accountInfo = JsonSerializer.Deserialize<AccountInfo>(jsonContent, options);

                // Validate
                if (accountInfo == null || !accountInfo.IsValid())
                {
                    Console.WriteLine("❌ Thông tin tài khoản không hợp lệ!");
                    return null;
                }

                return accountInfo;
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"❌ Lỗi parse JSON: {ex.Message}");
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi đọc file: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Tạo file AccountInfo.json mẫu
        /// </summary>
        public static void CreateSampleFile(string? filePath = null)
        {
            try
            {
                var path = filePath ?? DEFAULT_ACCOUNT_FILE;

                var sample = new AccountInfo
                {
                    EmailDNSE = "your_email@example.com",
                    PasswordDNSE = "your_password"
                };

                var options = new JsonSerializerOptions
                {
                    WriteIndented = true
                };

                var jsonContent = JsonSerializer.Serialize(sample, options);
                File.WriteAllText(path, jsonContent);

                Console.WriteLine($"✅ Đã tạo file mẫu: {path}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi tạo file: {ex.Message}");
            }
        }

        /// <summary>
        /// Kiểm tra file có tồn tại không
        /// </summary>
        public static bool FileExists(string? filePath = null)
        {
            var path = filePath ?? DEFAULT_ACCOUNT_FILE;
            return File.Exists(path);
        }
    }
}
