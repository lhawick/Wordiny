using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Wordiny.Api.Config;
using Wordiny.Api.Services;

namespace Wordiny.Api.Tests;

public class WebhookShutdownTests
{
    [Fact]
    public async Task Stopping_old_instance_preserves_webhook_registered_by_new_instance()
    {
        var client = Substitute.For<ITelegramBotClient>();
        var oldInstance = new ConfigureWebhookService(Options.Create(new WordinyBotConfig()), client,
            Substitute.For<IHostApplicationLifetime>(), NullLogger<ConfigureWebhookService>.Instance);
        await client.SetWebhook("https://example.com/new-instance");
        client.ClearReceivedCalls();

        await oldInstance.StopAsync();

        await client.DidNotReceive().SendRequest(Arg.Any<IRequest<bool>>(), Arg.Any<CancellationToken>());
    }
}
