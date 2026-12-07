using System;
using System.IO;
using System.Text.Json;
using AutoTrade.Models;

namespace AutoTrade.Utils
{
    /// <summary>
    /// Load và save configuration từ file JSON
    /// </summary>
    public static class ConfigLoader
    {
        private const string DefaultConfigFile = "AccountInfo.json";

        /// <summary>
        /// Load AccountInfo từ file JSON
        /// </summary>
        
        public static AccountInfo LoadAccountInfo(string? configPath = null)
        {
            var filePath = configPath ?? DefaultConfigFile;

            try
            {
                // Kiểm tra file tồn tại
                if (!File.Exists(filePath))
                {
                    Logger.Warning($"⚠️  File config không tồn tại: {filePath}");
                    Logger.Info("📝 Đang tạo file mẫu...");

                    var defaultAccount = CreateDefaultAccountInfo();
                    SaveAccountInfo(defaultAccount, filePath);

                    Logger.Success($"✅ Đã tạo file mẫu: {filePath}");
                    Logger.Warning("⚠️  Vui lòng cập nhật thông tin trong file và chạy lại!");

                    return defaultAccount;
                }

                // Đọc file JSON
                var json = File.ReadAllText(filePath);
                var accountInfo = JsonSerializer.Deserialize<AccountInfo>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });

                if (accountInfo == null)
                {
                    Logger.Error("❌ Không thể parse file config!");
                    return new AccountInfo();
                }

                Logger.Success($"✅ Đã load AccountInfo từ {filePath}");

                // Validate
                if (!accountInfo.IsValid())
                {
                    Logger.Warning("⚠️  Một số thông tin trong config còn thiếu:");
                    if (!accountInfo.IsValidDNSE()) Logger.Warning("   - Thông tin DNSE chưa đầy đủ");
                    if (!accountInfo.IsValidEntrade()) Logger.Warning("   - Thông tin Entrade chưa đầy đủ");
                    if (!accountInfo.IsValidYandex()) Logger.Warning("   - Thông tin Yandex chưa đầy đủ");
                }

                return accountInfo;
            }
            catch (JsonException ex)
            {
                Logger.Error($"❌ Lỗi parse JSON: {ex.Message}");
                Logger.Warning("💡 Kiểm tra lại cú pháp JSON trong file config");
                return new AccountInfo();
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Lỗi khi load config: {ex.Message}");
                return new AccountInfo();
            }
        }

        /// <summary>
        /// Save AccountInfo ra file JSON
        /// </summary>
        public static void SaveAccountInfo(AccountInfo accountInfo, string? configPath = null)
        {
            var filePath = configPath ?? DefaultConfigFile;

            try
            {
                var json = JsonSerializer.Serialize(accountInfo, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });

                File.WriteAllText(filePath, json);
                Logger.Success($"✅ Đã lưu AccountInfo vào {filePath}");
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Lỗi khi lưu config: {ex.Message}");
            }
        }

        /// <summary>
        /// Tạo AccountInfo mẫu
        /// </summary>
        private static AccountInfo CreateDefaultAccountInfo()
        {
            return new AccountInfo
            {
                UsernameEntrade = "your_entrade_username",
                PasswordEntrade = "your_entrade_password",
                EmailDNSE = "your_dnse_email@example.com",
                PasswordDNSE = "your_dnse_password",
                UsernameYandex = "your_yandex_email@yandex.com",
                AppPasswordYandex = "your_yandex_app_password",
                LoanPackageIdDNSE = 1306,
                InvestorIdDNSE = "your_investor_id",
                InvestorAccountIdDNSE = "your_account_id",
                InvestorIdEntrade = "your_investor_id",
                InvestorAccountIdEntrade = "your_account_id"
            };
        }

        /// <summary>
        /// Kiểm tra file config có tồn tại không
        /// </summary>
        public static bool ConfigExists(string? configPath = null)
        {
            var filePath = configPath ?? DefaultConfigFile;
            return File.Exists(filePath);
        }

        /// <summary>
        /// Lấy đường dẫn đầy đủ của file config
        /// </summary>
        public static string GetConfigFullPath(string? configPath = null)
        {
            var filePath = configPath ?? DefaultConfigFile;
            return Path.GetFullPath(filePath);
        }

        // ═══════════════════════════════════════════════════════
        // ✅ NEW: RESOLUTION CONVERSION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Convert resolution string to bar period in minutes
        /// </summary>
        /// <param name="timeframe">Resolution string (1, 2, 3, 5, 15, 30, 1H, 4H, 1D, 1W, 1M)</param>
        /// <returns>Bar period in minutes</returns>
        /// <exception cref="ArgumentException">Invalid resolution format</exception>
        public static int ConvertTimeFrameToBarPeriodMinutes(string _timeframe)
        {
            if (string.IsNullOrWhiteSpace(_timeframe))
            {
                throw new ArgumentException("Resolution cannot be null or empty", nameof(_timeframe));
            }

            // Normalize input (trim and uppercase)
            _timeframe = _timeframe.Trim().ToUpperInvariant();

            try
            {
                // ═══════════════════════════════════════════════════════
                // MINUTE RESOLUTIONS (1, 2, 3, 5, 15, 30, etc.)
                // ═══════════════════════════════════════════════════════
                if (int.TryParse(_timeframe, out int minutes))
                {
                    if (minutes <= 0)
                    {
                        throw new ArgumentException($"Resolution must be positive: {_timeframe}");
                    }

                    // Validate common minute resolutions
                    if (minutes > 1440) // More than 1 day
                    {
                        Logger.Warning($"⚠️  Unusual minute resolution: {minutes}m");
                    }

                    return minutes;
                }

                // ═══════════════════════════════════════════════════════
                // HOUR RESOLUTIONS (1H, 2H, 4H, etc.)
                // ═══════════════════════════════════════════════════════
                if (_timeframe.EndsWith("H"))
                {
                    var hoursPart = _timeframe.Substring(0, _timeframe.Length - 1);

                    if (int.TryParse(hoursPart, out int hours))
                    {
                        if (hours <= 0)
                        {
                            throw new ArgumentException($"Hour resolution must be positive: {_timeframe}");
                        }

                        return hours * 60;
                    }
                    else
                    {
                        throw new ArgumentException($"Invalid hour format: {_timeframe}");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // DAY RESOLUTIONS (1D, 2D, etc.)
                // ═══════════════════════════════════════════════════════
                if (_timeframe.EndsWith("D"))
                {
                    var daysPart = _timeframe.Substring(0, _timeframe.Length - 1);

                    if (int.TryParse(daysPart, out int days))
                    {
                        if (days <= 0)
                        {
                            throw new ArgumentException($"Day resolution must be positive: {_timeframe}");
                        }

                        return days * 1440; // 1 day = 1440 minutes
                    }
                    else
                    {
                        throw new ArgumentException($"Invalid day format: {_timeframe}");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // WEEK RESOLUTIONS (1W, 2W, etc.)
                // ═══════════════════════════════════════════════════════
                if (_timeframe.EndsWith("W"))
                {
                    var weeksPart = _timeframe.Substring(0, _timeframe.Length - 1);

                    if (int.TryParse(weeksPart, out int weeks))
                    {
                        if (weeks <= 0)
                        {
                            throw new ArgumentException($"Week resolution must be positive: {_timeframe}");
                        }

                        return weeks * 10080; // 1 week = 10080 minutes
                    }
                    else
                    {
                        throw new ArgumentException($"Invalid week format: {_timeframe}");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // MONTH RESOLUTIONS (1M, 3M, etc.)
                // ═══════════════════════════════════════════════════════
                if (_timeframe.EndsWith("M"))
                {
                    var monthsPart = _timeframe.Substring(0, _timeframe.Length - 1);

                    if (int.TryParse(monthsPart, out int months))
                    {
                        if (months <= 0)
                        {
                            throw new ArgumentException($"Month resolution must be positive: {_timeframe}");
                        }

                        // Approximate: 1 month = 30 days = 43200 minutes
                        return months * 43200;
                    }
                    else
                    {
                        throw new ArgumentException($"Invalid month format: {_timeframe}");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // UNKNOWN FORMAT
                // ═══════════════════════════════════════════════════════
                throw new ArgumentException($"Unknown resolution format: {_timeframe}. " +
                    "Supported formats: 1, 5, 15, 30 (minutes), 1H, 4H (hours), 1D (days), 1W (weeks), 1M (months)");
            }
            catch (ArgumentException)
            {
                throw; // Re-throw ArgumentException as-is
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"Error parsing resolution '{_timeframe}': {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Convert bar period in minutes to resolution string
        /// </summary>
        /// <param name="minutes">Bar period in minutes</param>
        /// <returns>Resolution string</returns>
        public static string ConvertBarPeriodMinutesToResolution(int minutes)
        {
            if (minutes <= 0)
            {
                throw new ArgumentException("Minutes must be positive", nameof(minutes));
            }

            // Check for exact matches
            if (minutes < 60)
            {
                return minutes.ToString(); // e.g., "1", "5", "15", "30"
            }
            else if (minutes % 1440 == 0)
            {
                return $"{minutes / 1440}D"; // e.g., "1D", "2D"
            }
            else if (minutes % 60 == 0)
            {
                return $"{minutes / 60}H"; // e.g., "1H", "4H"
            }
            else if (minutes % 10080 == 0)
            {
                return $"{minutes / 10080}W"; // e.g., "1W"
            }
            else if (minutes % 43200 == 0)
            {
                return $"{minutes / 43200}M"; // e.g., "1M"
            }
            else
            {
                // Return as minutes if no exact match
                return minutes.ToString();
            }
        }

        /// <summary>
        /// Validate resolution string format
        /// </summary>
        /// <param name="resolution">Resolution string to validate</param>
        /// <returns>True if valid, false otherwise</returns>
        public static bool IsValidResolution(string resolution)
        {
            try
            {
                ConvertTimeFrameToBarPeriodMinutes(resolution);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Get all supported resolution examples
        /// </summary>
        /// <returns>Array of example resolutions</returns>
        public static string[] GetSupportedResolutionExamples()
        {
            return new[]
            {
                "1", "2", "3", "5", "15", "30", "45",  // Minutes
                "1H", "2H", "4H", "6H", "12H",          // Hours
                "1D", "2D", "3D",                        // Days
                "1W", "2W",                              // Weeks
                "1M", "3M", "6M"                         // Months
            };
        }


    }
}
