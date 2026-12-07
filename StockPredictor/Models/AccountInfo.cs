// File: StockPredictor/Models/AccountInfo.cs
using System.Text.Json.Serialization;

namespace StockPredictor.Models
{
    /// <summary>
    /// Thông tin tài khoản DNSE
    /// </summary>
    public class AccountInfo
    {
        [JsonPropertyName("EmailDNSE")]
        public string EmailDNSE { get; set; } = string.Empty;

        [JsonPropertyName("PasswordDNSE")]
        public string PasswordDNSE { get; set; } = string.Empty;

        /// <summary>
        /// Validate thông tin tài khoản
        /// </summary>
        public bool IsValid()
        {
            return !string.IsNullOrWhiteSpace(EmailDNSE) &&
                   !string.IsNullOrWhiteSpace(PasswordDNSE);
        }
    }
}
