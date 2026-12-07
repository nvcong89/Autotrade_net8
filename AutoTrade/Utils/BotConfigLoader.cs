using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Generic;

namespace AutoTrade.Utils
{
    /// <summary>
    /// Bot Configuration Loader
    /// Load JSON config và lưu vào dictionary để dễ truy xuất
    /// Simple approach - không dùng reflection phức tạp
    /// </summary>
    public class BotConfigLoader
    {
        private static readonly string ConfigDirectory = "Bots_Config";
        public static string BaseDirectory { get; set; } = GetDefaultBaseDirectory();

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Converters = { new JsonStringEnumConverter() }
        };

        // Cache loaded configs
        private static readonly Dictionary<string, BotSetting> _configCache = new();

        // ═══════════════════════════════════════════════════════
        // LOAD CONFIG
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load bot configuration from JSON file
        /// </summary>
        public static BotSetting? LoadConfig(string botName)
        {
            try
            {
                // Check cache first
                //if (_configCache.TryGetValue(botName, out var cachedConfig))
                //{
                //    Logger.Debug($"[CONFIG] 📦 Using cached config for {botName}");
                //    return cachedConfig;
                //}

                var configPath = GetConfigPath(botName);

                if (!File.Exists(configPath))
                {
                    Logger.Warning($"[CONFIG] ⚠️  File không tồn tại: {configPath}");
                    return null;
                }

                Logger.Info($"[CONFIG] 📥 Loading config: {configPath}");

                var json = File.ReadAllText(configPath);
                var jsonDoc = JsonDocument.Parse(json);

                var config = new BotSetting(botName, jsonDoc);

                // Cache it
                _configCache[botName] = config;

                Logger.Success($"[CONFIG] ✅ Loaded {config.Count} config values");

                return config;
            }
            catch (Exception ex)
            {
                Logger.Error($"[CONFIG] ❌ Lỗi load config {botName}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Reload config (clear cache and load again)
        /// </summary>
        public static BotSetting? ReloadConfig(string botName)
        {
            _configCache.Remove(botName);
            return LoadConfig(botName);
        }

        /// <summary>
        /// Clear all cached configs
        /// </summary>
        public static void ClearCache()
        {
            _configCache.Clear();
            Logger.Info($"[CONFIG] 🗑️  Config cache cleared");
        }

        // ═══════════════════════════════════════════════════════
        // UTILITY METHODS
        // ═══════════════════════════════════════════════════════

        public static bool ConfigExists(string botName)
        {
            return File.Exists(GetConfigPath(botName));
        }

        public static string[] GetAvailableConfigs()
        {
            try
            {
                EnsureConfigDirectoryExists();
                var files = Directory.GetFiles(GetConfigDirectoryPath(), "*.json");
                var names = new string[files.Length];

                for (int i = 0; i < files.Length; i++)
                {
                    names[i] = Path.GetFileNameWithoutExtension(files[i]);
                }

                return names;
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        public static void PrintConfigPaths()
        {
            Console.WriteLine($"\n📁 CONFIG PATHS:");
            Console.WriteLine($"{"═",60}");
            Console.WriteLine($"   Base Directory:   {BaseDirectory}");
            Console.WriteLine($"   Config Directory: {GetConfigDirectoryPath()}");
            Console.WriteLine($"{"═",60}\n");
        }

        // ═══════════════════════════════════════════════════════
        // PATH HELPERS
        // ═══════════════════════════════════════════════════════

        private static string GetDefaultBaseDirectory()
        {
            try
            {
                return AppContext.BaseDirectory ?? Directory.GetCurrentDirectory();
            }
            catch
            {
                return Directory.GetCurrentDirectory();
            }
        }

        private static string GetConfigPath(string botName)
        {
            return Path.GetFullPath(Path.Combine(BaseDirectory, ConfigDirectory, $"{botName}.json"));
        }

        private static string GetConfigDirectoryPath()
        {
            return Path.GetFullPath(Path.Combine(BaseDirectory, ConfigDirectory));
        }

        private static void EnsureConfigDirectoryExists()
        {
            var dir = GetConfigDirectoryPath();
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                Logger.Info($"[CONFIG] 📁 Created directory: {dir}");
            }
        }
    }

    // ═══════════════════════════════════════════════════════
    // BOT CONFIG CLASS
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Bot Configuration Container
    /// Stores flattened key-value pairs from JSON
    /// </summary>
    public class BotSetting
    {
        private readonly Dictionary<string, JsonElement> _values;
        private readonly JsonDocument _document;

        public string BotName { get; }
        public int Count => _values.Count;

        public BotSetting(string botName, JsonDocument document)
        {
            BotName = botName;
            _document = document;
            _values = FlattenJson(document.RootElement);
        }

        // ═══════════════════════════════════════════════════════
        // GET VALUES (STRONGLY TYPED)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get string value
        /// </summary>
        public string GetString(string key, string defaultValue = "")
        {
            if (TryGetValue(key, out var element))
            {
                return element.GetString() ?? defaultValue;
            }
            return defaultValue;
        }

        /// <summary>
        /// Get int value
        /// </summary>
        public int GetInt(string key, int defaultValue = 0)
        {
            if (TryGetValue(key, out var element))
            {
                if (element.ValueKind == JsonValueKind.Number)
                    return element.GetInt32();

                if (element.ValueKind == JsonValueKind.String)
                {
                    if (int.TryParse(element.GetString(), out var result))
                        return result;
                }
            }
            return defaultValue;
        }

        /// <summary>
        /// Get long value
        /// </summary>
        public long GetLong(string key, long defaultValue = 0)
        {
            if (TryGetValue(key, out var element))
            {
                if (element.ValueKind == JsonValueKind.Number)
                    return element.GetInt64();

                if (element.ValueKind == JsonValueKind.String)
                {
                    if (long.TryParse(element.GetString(), out var result))
                        return result;
                }
            }
            return defaultValue;
        }

        /// <summary>
        /// Get decimal value
        /// </summary>
        public decimal GetDecimal(string key, decimal defaultValue = 0m)
        {
            if (TryGetValue(key, out var element))
            {
                if (element.ValueKind == JsonValueKind.Number)
                    return element.GetDecimal();

                if (element.ValueKind == JsonValueKind.String)
                {
                    if (decimal.TryParse(element.GetString(), out var result))
                        return result;
                }
            }
            return defaultValue;
        }

        /// <summary>
        /// Get double value
        /// </summary>
        public double GetDouble(string key, double defaultValue = 0.0)
        {
            if (TryGetValue(key, out var element))
            {
                if (element.ValueKind == JsonValueKind.Number)
                    return element.GetDouble();

                if (element.ValueKind == JsonValueKind.String)
                {
                    if (double.TryParse(element.GetString(), out var result))
                        return result;
                }
            }
            return defaultValue;
        }

        /// <summary>
        /// Get bool value
        /// </summary>
        public bool GetBool(string key, bool defaultValue = false)
        {
            if (TryGetValue(key, out var element))
            {
                if (element.ValueKind == JsonValueKind.True)
                    return true;
                if (element.ValueKind == JsonValueKind.False)
                    return false;

                if (element.ValueKind == JsonValueKind.String)
                {
                    var str = element.GetString()?.ToLower();
                    if (str == "true" || str == "1" || str == "yes")
                        return true;
                    if (str == "false" || str == "0" || str == "no")
                        return false;
                }
            }
            return defaultValue;
        }

        /// <summary>
        /// Get enum value
        /// </summary>
        public T GetEnum<T>(string key, T defaultValue = default) where T : struct, Enum
        {
            if (TryGetValue(key, out var element))
            {
                var str = element.GetString();
                if (!string.IsNullOrEmpty(str))
                {
                    if (Enum.TryParse<T>(str, true, out var result))
                        return result;
                }
            }
            return defaultValue;
        }

        /// <summary>
        /// Get array of strings
        /// </summary>
        public string[] GetStringArray(string key)
        {
            if (TryGetValue(key, out var element) && element.ValueKind == JsonValueKind.Array)
            {
                var list = new List<string>();
                foreach (var item in element.EnumerateArray())
                {
                    var str = item.GetString();
                    if (str != null)
                        list.Add(str);
                }
                return list.ToArray();
            }
            return Array.Empty<string>();
        }

        /// <summary>
        /// Get array of integers
        /// </summary>
        public int[] GetIntArray(string key)
        {
            if (TryGetValue(key, out var element) && element.ValueKind == JsonValueKind.Array)
            {
                var list = new List<int>();
                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number)
                        list.Add(item.GetInt32());
                }
                return list.ToArray();
            }
            return Array.Empty<int>();
        }

        // ═══════════════════════════════════════════════════════
        // CHECK & TRY GET
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Check if key exists
        /// </summary>
        public bool HasKey(string key)
        {
            return TryGetValue(key, out _);
        }

        /// <summary>
        /// Try get raw JsonElement
        /// </summary>
        public bool TryGetValue(string key, out JsonElement value)
        {
            // Try exact match first
            if (_values.TryGetValue(key, out value))
                return true;

            // Try case-insensitive match
            foreach (var kvp in _values)
            {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kvp.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        // ═══════════════════════════════════════════════════════
        // UTILITY
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get all keys
        /// </summary>
        public string[] GetAllKeys()
        {
            return _values.Keys.ToArray();
        }

        /// <summary>
        /// Print all config values
        /// </summary>
        public void PrintAll()
        {
            Console.WriteLine($"\n📋 CONFIG VALUES ({BotName}):");
            Console.WriteLine($"{"═",60}");

            foreach (var kvp in _values.OrderBy(x => x.Key))
            {
                Console.WriteLine($"   {kvp.Key,-30} = {kvp.Value}");
            }

            Console.WriteLine($"{"═",60}\n");
        }

        /// <summary>
        /// Print config summary
        /// </summary>
        public void PrintSummary()
        {
            Console.WriteLine($"\n📊 CONFIG SUMMARY ({BotName}):");
            Console.WriteLine($"{"═",60}");
            Console.WriteLine($"   Total Keys: {Count}");
            Console.WriteLine($"{"═",60}\n");
        }

        // ═══════════════════════════════════════════════════════
        // FLATTEN JSON
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Flatten nested JSON to dictionary
        /// </summary>
        private static Dictionary<string, JsonElement> FlattenJson(JsonElement element, string prefix = "")
        {
            var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix)
                        ? property.Name
                        : $"{prefix}.{property.Name}";

                    // Add with full path
                    result[key] = property.Value;

                    // Add without prefix (for direct access)
                    if (!result.ContainsKey(property.Name))
                    {
                        result[property.Name] = property.Value;
                    }

                    // Recursively flatten nested objects
                    if (property.Value.ValueKind == JsonValueKind.Object)
                    {
                        var nested = FlattenJson(property.Value, key);
                        foreach (var kvp in nested)
                        {
                            if (!result.ContainsKey(kvp.Key))
                            {
                                result[kvp.Key] = kvp.Value;
                            }
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Dispose document
        /// </summary>
        public void Dispose()
        {
            _document?.Dispose();
        }
    }
}
