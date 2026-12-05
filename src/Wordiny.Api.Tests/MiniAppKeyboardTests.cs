using System.Net;
using System.Text;
using System.Text.Json;
using Telegram.Bot;
using Wordiny.Api.Resources;
using Wordiny.Api.Services;

namespace Wordiny.Api.Tests;

public class MiniAppKeyboardTests
{
    [Fact]
    public async Task Setup_markup_produces_a_reply_web_app_button_in_installed_telegram_library()
    {
        using var transport = new CaptureTransport();
        using var http = new HttpClient(transport);
        var client = new TelegramBotClient("123456:local-test-token", http);
        var service = new TelegramApiService(client);
        const string url = "https://example.com/timezone/index.html";

        await service.SendMessageAsync(123, string.Format(BotMessages.SetupTimeZone, url));

        using var request = JsonDocument.Parse(transport.Body!);
        var markup = request.RootElement.GetProperty("reply_markup");
        var button = markup.GetProperty("keyboard")[0][0];
        Assert.Equal(url, button.GetProperty("web_app").GetProperty("url").GetString());
        Assert.Equal("Настроить местное время", button.GetProperty("text").GetString());
        Assert.False(markup.TryGetProperty("inline_keyboard", out _));
    }

    private sealed class CaptureTransport : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Body = await request.Content!.ReadAsStringAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"ok":true,"result":{"message_id":1,"date":0,"chat":{"id":123,"type":"private"},"text":"Настройка"}}
                    """, Encoding.UTF8, "application/json")
            };
        }
    }
}
