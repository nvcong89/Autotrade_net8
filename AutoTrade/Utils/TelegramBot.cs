using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace AutoTrade.Utils
{
    public class TelegramBot
    {
        public string Token { get; private set; }
        public string ChatId { get; private set; }

        private static readonly HttpClient httpClient = new HttpClient();

        public TelegramBot(string token, string chatId)
        {
            Token = token;
            ChatId = chatId;
        }

        public async Task <bool> Send(string message, string parseMode = "HTML")
        {
            try
            {
                string url = $"https://api.telegram.org/bot{Token}/sendMessage?chat_id={ChatId}&text={Uri.EscapeDataString(message)}&parse_mode={parseMode}";
                var response = httpClient.GetAsync(url).Result;
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Error sending message: " + ex.Message);
                return false;
            }
        }

        public async Task<bool> SendPhotoAsync(string filePath, string caption = "", string parseMode = "HTML")
        {
            try
            {
                string url = $"https://api.telegram.org/bot{Token}/sendPhoto";

                using (var form = new MultipartFormDataContent())
                {
                    form.Add(new StringContent(ChatId), "chat_id");
                    form.Add(new StringContent(caption), "caption");
                    form.Add(new StringContent(parseMode), "parse_mode");

                    var imageContent = new ByteArrayContent(File.ReadAllBytes(filePath));
                    imageContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                    form.Add(imageContent, "photo", Path.GetFileName(filePath));

                    var response = await httpClient.PostAsync(url, form);
                    return response.IsSuccessStatusCode;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Error sending photo: " + ex.Message);
                return false;
            }
        }
    }
}
