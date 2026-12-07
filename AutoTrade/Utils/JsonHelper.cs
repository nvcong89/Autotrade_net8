using System;
using System.Text.Json;

namespace AutoTrade.Utils
{
    /// <summary>
    /// Helper class để parse JSON an toàn
    /// </summary>
    public static class JsonHelper
    {
        /// <summary>
        /// Lấy giá trị String hoặc Number (convert sang String)
        /// </summary>
        public static string GetStringOrNumber(JsonElement element, string propertyName, string defaultValue = "")
        {
            if (!element.TryGetProperty(propertyName, out var prop))
                return defaultValue;

            return prop.ValueKind switch
            {
                JsonValueKind.String => prop.GetString() ?? defaultValue,
                JsonValueKind.Number => prop.GetInt64().ToString(),
                JsonValueKind.Null => defaultValue,
                _ => prop.GetRawText()
            };
        }

        /// <summary>
        /// Lấy giá trị String an toàn
        /// </summary>
        public static string GetString(JsonElement element, string propertyName, string defaultValue = "")
        {
            if (!element.TryGetProperty(propertyName, out var prop))
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Null)
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.String)
                return prop.GetString() ?? defaultValue;

            // Fallback: convert to string
            return prop.GetRawText().Trim('"');
        }

        /// <summary>
        /// Lấy giá trị Decimal an toàn
        /// </summary>
        public static decimal GetDecimal(JsonElement element, string propertyName, decimal defaultValue = 0)
        {
            if (!element.TryGetProperty(propertyName, out var prop))
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Null)
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Number)
            {
                try
                {
                    return prop.GetDecimal();
                }
                catch
                {
                    try
                    {
                        return (decimal)prop.GetDouble();
                    }
                    catch
                    {
                        return defaultValue;
                    }
                }
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                var str = prop.GetString();
                if (decimal.TryParse(str, out var result))
                    return result;
            }

            return defaultValue;
        }

        /// <summary>
        /// Lấy giá trị Int32 an toàn
        /// </summary>
        public static int GetInt32(JsonElement element, string propertyName, int defaultValue = 0)
        {
            if (!element.TryGetProperty(propertyName, out var prop))
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Null)
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Number)
            {
                try
                {
                    return prop.GetInt32();
                }
                catch
                {
                    try
                    {
                        return (int)prop.GetInt64();
                    }
                    catch
                    {
                        return defaultValue;
                    }
                }
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                var str = prop.GetString();
                if (int.TryParse(str, out var result))
                    return result;
            }

            return defaultValue;
        }

        /// <summary>
        /// Lấy giá trị Int64 an toàn
        /// </summary>
        public static long GetInt64(JsonElement element, string propertyName, long defaultValue = 0)
        {
            if (!element.TryGetProperty(propertyName, out var prop))
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Null)
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Number)
            {
                try
                {
                    return prop.GetInt64();
                }
                catch
                {
                    return defaultValue;
                }
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                var str = prop.GetString();
                if (long.TryParse(str, out var result))
                    return result;
            }

            return defaultValue;
        }

        /// <summary>
        /// Lấy giá trị Double an toàn
        /// </summary>
        public static double GetDouble(JsonElement element, string propertyName, double defaultValue = 0)
        {
            if (!element.TryGetProperty(propertyName, out var prop))
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Null)
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Number)
            {
                try
                {
                    return prop.GetDouble();
                }
                catch
                {
                    return defaultValue;
                }
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                var str = prop.GetString();
                if (double.TryParse(str, out var result))
                    return result;
            }

            return defaultValue;
        }

        /// <summary>
        /// Lấy giá trị Boolean an toàn
        /// </summary>
        public static bool GetBoolean(JsonElement element, string propertyName, bool defaultValue = false)
        {
            if (!element.TryGetProperty(propertyName, out var prop))
                return defaultValue;

            if (prop.ValueKind == JsonValueKind.Null)
                return defaultValue;

            return prop.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => prop.GetInt32() != 0,
                JsonValueKind.String => bool.TryParse(prop.GetString(), out var b) && b,
                _ => defaultValue
            };
        }

        /// <summary>
        /// Lấy giá trị DateTime an toàn
        /// </summary>
        public static DateTime GetDateTime(JsonElement element, string propertyName, DateTime? defaultValue = null)
        {
            var fallback = defaultValue ?? DateTime.MinValue;

            if (!element.TryGetProperty(propertyName, out var prop))
                return fallback;

            if (prop.ValueKind == JsonValueKind.Null)
                return fallback;

            // ISO 8601 string format
            if (prop.ValueKind == JsonValueKind.String)
            {
                var str = prop.GetString();

                if (string.IsNullOrEmpty(str))
                    return fallback;

                // Try parse ISO 8601
                if (DateTime.TryParse(str, out var dt))
                    return dt;

                // Try parse custom formats
                var formats = new[]
                {
                    "yyyy-MM-dd",
                    "yyyy-MM-ddTHH:mm:ss",
                    "yyyy-MM-ddTHH:mm:ssZ",
                    "yyyy-MM-ddTHH:mm:ss.fff",
                    "yyyy-MM-ddTHH:mm:ss.fffZ",
                    "dd/MM/yyyy",
                    "dd/MM/yyyy HH:mm:ss"
                };

                foreach (var format in formats)
                {
                    if (DateTime.TryParseExact(str, format,
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var result))
                    {
                        return result;
                    }
                }

                return fallback;
            }

            // Unix timestamp (seconds)
            if (prop.ValueKind == JsonValueKind.Number)
            {
                try
                {
                    var timestamp = prop.GetInt64();

                    // Check if milliseconds or seconds
                    if (timestamp > 10000000000) // Milliseconds
                    {
                        return DateTimeOffset.FromUnixTimeMilliseconds(timestamp).DateTime;
                    }
                    else // Seconds
                    {
                        return DateTimeOffset.FromUnixTimeSeconds(timestamp).DateTime;
                    }
                }
                catch
                {
                    return fallback;
                }
            }

            return fallback;
        }

        /// <summary>
        /// Lấy giá trị DateTimeOffset an toàn
        /// </summary>
        public static DateTimeOffset GetDateTimeOffset(JsonElement element, string propertyName, DateTimeOffset? defaultValue = null)
        {
            var fallback = defaultValue ?? DateTimeOffset.MinValue;

            if (!element.TryGetProperty(propertyName, out var prop))
                return fallback;

            if (prop.ValueKind == JsonValueKind.Null)
                return fallback;

            if (prop.ValueKind == JsonValueKind.String)
            {
                var str = prop.GetString();
                if (DateTimeOffset.TryParse(str, out var dto))
                    return dto;
            }

            if (prop.ValueKind == JsonValueKind.Number)
            {
                try
                {
                    var timestamp = prop.GetInt64();

                    if (timestamp > 10000000000)
                        return DateTimeOffset.FromUnixTimeMilliseconds(timestamp);
                    else
                        return DateTimeOffset.FromUnixTimeSeconds(timestamp);
                }
                catch
                {
                    return fallback;
                }
            }

            return fallback;
        }

        /// <summary>
        /// Kiểm tra property có tồn tại không
        /// </summary>
        public static bool HasProperty(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out _);
        }

        /// <summary>
        /// Lấy JsonElement an toàn
        /// </summary>
        public static JsonElement? GetElement(JsonElement element, string propertyName)
        {
            if (element.TryGetProperty(propertyName, out var prop))
                return prop;

            return null;
        }

        /// <summary>
        /// Lấy array an toàn
        /// </summary>
        public static JsonElement.ArrayEnumerator GetArray(JsonElement element, string propertyName)
        {
            if (element.TryGetProperty(propertyName, out var prop) &&
                prop.ValueKind == JsonValueKind.Array)
            {
                return prop.EnumerateArray();
            }

            return new JsonElement().EnumerateArray(); // Empty array
        }

        /// <summary>
        /// Lấy object an toàn
        /// </summary>
        public static JsonElement.ObjectEnumerator GetObject(JsonElement element, string propertyName)
        {
            if (element.TryGetProperty(propertyName, out var prop) &&
                prop.ValueKind == JsonValueKind.Object)
            {
                return prop.EnumerateObject();
            }

            return new JsonElement().EnumerateObject(); // Empty object
        }

        /// <summary>
        /// Parse JSON string an toàn
        /// </summary>
        public static JsonElement? ParseJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                var doc = JsonDocument.Parse(json);
                return doc.RootElement;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Convert JsonElement to pretty JSON string
        /// </summary>
        public static string ToPrettyJson(JsonElement element)
        {
            try
            {
                using var stream = new System.IO.MemoryStream();
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
                element.WriteTo(writer);
                writer.Flush();
                return System.Text.Encoding.UTF8.GetString(stream.ToArray());
            }
            catch
            {
                return element.GetRawText();
            }
        }
    }
}
