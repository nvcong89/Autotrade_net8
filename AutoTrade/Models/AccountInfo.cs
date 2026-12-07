using System.Text.Json.Serialization;

namespace AutoTrade.Models
{
    /// <summary>
    /// Thông tin tài khoản giao dịch cho DNSE và Entrade
    /// </summary>
    public class AccountInfo
    {
        // ==========================================
        // Thông tin tài khoản DNSE
        // ==========================================

        /// <summary>
        /// Email đăng nhập DNSE
        /// </summary>
        [JsonPropertyName("EmailDNSE")]
        public string EmailDNSE { get; set; } = string.Empty;

        /// <summary>
        /// Mật khẩu DNSE
        /// </summary>
        [JsonPropertyName("PasswordDNSE")]
        public string PasswordDNSE { get; set; } = string.Empty;

        /// <summary>
        /// Mã nhà đầu tư DNSE (investor ID)
        /// </summary>
        [JsonPropertyName("InvestorIdDNSE")]
        public string InvestorIdDNSE { get; set; } = string.Empty;

        /// <summary>
        /// Mã tiểu khoản DNSE (investor account ID)
        /// </summary>
        [JsonPropertyName("InvestorAccountIdDNSE")]
        public string InvestorAccountIdDNSE { get; set; } = string.Empty;

        /// <summary>
        /// Mã gói vay DNSE
        /// </summary>
        [JsonPropertyName("LoanPackageIdDNSE")]
        public int LoanPackageIdDNSE { get; set; } = 1306;

        // ==========================================
        // Thông tin tài khoản Entrade
        // ==========================================

        /// <summary>
        /// Username đăng nhập Entrade
        /// </summary>
        [JsonPropertyName("UsernameEntrade")]
        public string UsernameEntrade { get; set; } = string.Empty;

        /// <summary>
        /// Mật khẩu Entrade
        /// </summary>
        [JsonPropertyName("PasswordEntrade")]
        public string PasswordEntrade { get; set; } = string.Empty;

        /// <summary>
        /// Mã nhà đầu tư Entrade (investor ID)
        /// </summary>
        [JsonPropertyName("InvestorIdEntrade")]
        public string InvestorIdEntrade { get; set; } = string.Empty;

        /// <summary>
        /// Mã tiểu khoản Entrade (investor account ID)
        /// </summary>
        [JsonPropertyName("InvestorAccountIdEntrade")]
        public string InvestorAccountIdEntrade { get; set; } = string.Empty;

        // ==========================================
        // Email Yandex dùng để nhận OTP từ DNSE
        // ==========================================

        /// <summary>
        /// Email Yandex (dùng để nhận OTP từ DNSE)
        /// </summary>
        [JsonPropertyName("UsernameYandex")]
        public string UsernameYandex { get; set; } = string.Empty;

        /// <summary>
        /// App Password của Yandex (dùng cho IMAP)
        /// </summary>
        [JsonPropertyName("AppPasswordYandex")]
        public string AppPasswordYandex { get; set; } = string.Empty;

        // ==========================================
        // Validation Methods
        // ==========================================

        /// <summary>
        /// Kiểm tra thông tin DNSE có đầy đủ không
        /// </summary>
        public bool IsValidDNSE()
        {
            return !string.IsNullOrEmpty(EmailDNSE) &&
                   !string.IsNullOrEmpty(PasswordDNSE);
        }

        /// <summary>
        /// Kiểm tra thông tin Entrade có đầy đủ không
        /// </summary>
        public bool IsValidEntrade()
        {
            return !string.IsNullOrEmpty(UsernameEntrade) &&
                   !string.IsNullOrEmpty(PasswordEntrade);
        }

        /// <summary>
        /// Kiểm tra thông tin Yandex có đầy đủ không
        /// </summary>
        public bool IsValidYandex()
        {
            return !string.IsNullOrEmpty(UsernameYandex) &&
                   !string.IsNullOrEmpty(AppPasswordYandex);
        }

        /// <summary>
        /// Kiểm tra tất cả thông tin có đầy đủ không
        /// </summary>
        public bool IsValid()
        {
            return IsValidDNSE() && IsValidEntrade() && IsValidYandex();
        }

        public override string ToString()
        {
            return $"AccountInfo[DNSE:{EmailDNSE}, Entrade:{UsernameEntrade}, Yandex:{UsernameYandex}]";
        }
    }
}
