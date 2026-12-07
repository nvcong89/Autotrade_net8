using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MimeKit;
using AutoTrade.Models;

namespace AutoTrade.Utils
{
    /// <summary>
    /// Đọc OTP từ email Yandex qua IMAP
    /// </summary>
    public class MailReader
    {
        // ========== CONFIG ==========
        private const string IMAP_SERVER = "imap.yandex.com";
        private const int IMAP_PORT = 993;
        private const string FROM_FILTER = "noreply@mail.dnse.com.vn";
        private const string SUBJECT_KEYWORD = "Email OTP";
        private const string OTP_REGEX = @"\b\d{6}\b";
        private const int TOTAL_TIMEOUT_SEC = 6 * 60;
        private const int POLL_INTERVAL_SEC = 15;
        private const int FALLBACK_LOOKBACK_MIN = 30;
        // ============================

        private readonly string _username;
        private readonly string _appPassword;

        public MailReader(string username, string appPassword)
        {
            _username = username;
            _appPassword = appPassword;
        }

        /// <summary>
        /// Lấy OTP từ email Yandex
        /// </summary>
        /// <param name="sentAfter">Thời điểm bắt đầu tìm (UTC)</param>
        /// <returns>OTP hoặc null nếu không tìm thấy</returns>
        public async Task<string?> GetOTPAsync(DateTime? sentAfter = null)
        {
            if (string.IsNullOrEmpty(_username))
            {
                Logger.Error("[MAIL] Thiếu usernameYandex (email).");
                return null;
            }

            if (string.IsNullOrEmpty(_appPassword))
            {
                Logger.Error("[MAIL] Thiếu apppasswordYandex (app password IMAP).");
                return null;
            }

            // Chuẩn hóa sentAfter sang UTC
            DateTime? sentAfterUtc = sentAfter?.ToUniversalTime();

            using var client = new ImapClient();

            try
            {
                // Kết nối và xác thực
                await client.ConnectAsync(IMAP_SERVER, IMAP_PORT, true);
                await client.AuthenticateAsync(_username, _appPassword);

                Logger.Success("[MAIL] Đã kết nối tới Yandex IMAP.");

                // Tìm OTP
                var otp = await GetOtpFromYandexAsync(client, sentAfterUtc);
                return otp;
            }
            catch (Exception ex)
            {
                Logger.Error($"[MAIL] Lỗi kết nối IMAP: {ex.Message}");
                return null;
            }
            finally
            {
                if (client.IsConnected)
                {
                    await client.DisconnectAsync(true);
                }
            }
        }

        private async Task<string?> GetOtpFromYandexAsync(ImapClient client, DateTime? sentAfterUtc)
        {
            var startTime = DateTime.UtcNow;
            int attempt = 0;

            while ((DateTime.UtcNow - startTime).TotalSeconds < TOTAL_TIMEOUT_SEC)
            {
                attempt++;
                try
                {
                    Logger.Log($"[OTP] Lần thử {attempt}...");

                    // Mở INBOX
                    var inbox = client.Inbox;
                    await inbox.OpenAsync(FolderAccess.ReadWrite);

                    // 1) Tìm email UNSEEN từ sender với subject chứa keyword
                    var query = SearchQuery.NotSeen
                        .And(SearchQuery.FromContains(FROM_FILTER))
                        .And(SearchQuery.SubjectContains(SUBJECT_KEYWORD));

                    var uids = await inbox.SearchAsync(query);

                    // 2) Fallback: tìm trong lookback window
                    if (uids.Count == 0)
                    {
                        var sinceDate = DateTime.UtcNow.AddMinutes(-FALLBACK_LOOKBACK_MIN);
                        var fallbackQuery = SearchQuery.DeliveredAfter(sinceDate);
                        uids = await inbox.SearchAsync(fallbackQuery);
                    }

                    if (uids.Count == 0)
                    {
                        Logger.Log("[OTP] Chưa thấy email phù hợp. Chờ thêm...");
                        await Task.Delay(TimeSpan.FromSeconds(POLL_INTERVAL_SEC));
                        continue;
                    }

                    // Duyệt từ mới đến cũ
                    var sortedUids = uids.OrderByDescending(u => u.Id).ToList();

                    foreach (var uid in sortedUids)
                    {
                        var message = await inbox.GetMessageAsync(uid);

                        // Kiểm tra From và Subject
                        if (!MessageMatches(message))
                            continue;

                        // Lọc theo thời điểm
                        if (sentAfterUtc.HasValue)
                        {
                            var msgDate = message.Date.UtcDateTime;
                            if (msgDate < sentAfterUtc.Value)
                                continue;
                        }

                        // Trích xuất body
                        var body = ExtractTextFromMessage(message);
                        var otp = ExtractOtpFromBody(body);

                        if (!string.IsNullOrEmpty(otp))
                        {
                            // Đánh dấu đã đọc
                            try
                            {
                                await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true);
                            }
                            catch { }

                            Logger.Success($"[OTP] Tìm thấy OTP: {otp}");
                            return otp;
                        }
                    }

                    Logger.Log("[OTP] Chưa tìm thấy OTP trong thư phù hợp. Chờ thêm...");
                    await Task.Delay(TimeSpan.FromSeconds(POLL_INTERVAL_SEC));
                }
                catch (ImapProtocolException ex)
                {
                    Logger.Warning($"[OTP] Lỗi IMAP protocol, thử lại: {ex.Message}");
                    await Task.Delay(TimeSpan.FromSeconds(5));

                    // Thử kết nối lại
                    if (!client.IsConnected)
                    {
                        try
                        {
                            await client.ConnectAsync(IMAP_SERVER, IMAP_PORT, true);
                            await client.AuthenticateAsync(_username, _appPassword);
                        }
                        catch (Exception reconnectEx)
                        {
                            Logger.Error($"[OTP] Không thể kết nối lại: {reconnectEx.Message}");
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"[OTP] Lỗi khi đọc email: {ex.Message}");
                    await Task.Delay(TimeSpan.FromSeconds(POLL_INTERVAL_SEC));
                }
            }

            Logger.Warning("[OTP] Không tìm thấy OTP trong khoảng thời gian chờ.");
            return null;
        }

        private bool MessageMatches(MimeMessage message)
        {
            var from = message.From.ToString().ToLower();
            var subject = message.Subject?.ToLower() ?? "";

            if (!string.IsNullOrEmpty(FROM_FILTER) && !from.Contains(FROM_FILTER.ToLower()))
                return false;

            if (!string.IsNullOrEmpty(SUBJECT_KEYWORD) && !subject.Contains(SUBJECT_KEYWORD.ToLower()))
                return false;

            return true;
        }

        private string ExtractTextFromMessage(MimeMessage message)
        {
            var textParts = new List<string>();
            var htmlParts = new List<string>();

            // Duyệt qua tất cả các parts
            foreach (var part in message.BodyParts)
            {
                if (part is TextPart textPart)
                {
                    if (textPart.IsPlain)
                    {
                        textParts.Add(textPart.Text);
                    }
                    else if (textPart.IsHtml)
                    {
                        htmlParts.Add(textPart.Text);
                    }
                }
            }

            // Ưu tiên text/plain
            if (textParts.Count > 0)
            {
                return string.Join("\n", textParts);
            }

            // Fallback sang HTML (loại bỏ tags)
            if (htmlParts.Count > 0)
            {
                var html = string.Join(" ", htmlParts);
                return Regex.Replace(html, @"<[^>]+>", " ");
            }

            return string.Empty;
        }

        private string? ExtractOtpFromBody(string body)
        {
            if (string.IsNullOrEmpty(body))
                return null;

            var match = Regex.Match(body, OTP_REGEX);
            return match.Success ? match.Value : null;
        }
    }

    /// <summary>
    /// Extension methods cho MailReader
    /// </summary>
    public static class MailReaderExtensions
    {
        /// <summary>
        /// Tạo MailReader từ AccountInfo
        /// </summary>
        public static MailReader CreateMailReader(this AccountInfo accountInfo)
        {
            return new MailReader(
                accountInfo.UsernameYandex,
                accountInfo.AppPasswordYandex
            );
        }
    }
}
