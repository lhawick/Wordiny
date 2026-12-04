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

public class WebhookStartupTests
{
    private static ConfigureWebhookService Create(ITelegramBotClient client, IHostApplicationLifetime lifetime) =>
        new(Options.Create(new WordinyBotConfig { BotWebHookUrl = "https://example.com/update", SecretToken = "test" }),
            client, lifetime, NullLogger<ConfigureWebhookService>.Instance);

    [Fact]
    public async Task Registration_is_awaited_after_server_start()
    {
        var client = Substitute.For<ITelegramBotClient>();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SendRequest(Arg.Any<IRequest<bool>>(), Arg.Any<CancellationToken>()).Returns(completion.Task);
        var service = Create(client, Substitute.For<IHostApplicationLifetime>());

        await service.StartAsync();
        await client.DidNotReceive().SendRequest(Arg.Any<IRequest<bool>>(), Arg.Any<CancellationToken>());
        var registration = service.StartedAsync(default);
        Assert.False(registration.IsCompleted);
        completion.SetResult(true);
        await registration;

        await client.Received(1).SendRequest(Arg.Is<IRequest<bool>>(x => x is SetWebhookRequest), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Registration_failure_is_observable_by_host()
    {
        var client = Substitute.For<ITelegramBotClient>();
        client.SendRequest(Arg.Any<IRequest<bool>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new HttpRequestException("test failure")));

        await Assert.ThrowsAsync<HttpRequestException>(() => Create(client, Substitute.For<IHostApplicationLifetime>()).StartedAsync(default));
    }

    [Fact]
    public async Task Shutdown_cancels_registration()
    {
        var client = Substitute.For<ITelegramBotClient>();
        using var stopping = new CancellationTokenSource();
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStopping.Returns(stopping.Token);
        client.SendRequest(Arg.Any<IRequest<bool>>(), Arg.Any<CancellationToken>())
            .Returns(async call => { await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()); return true; });
        var registration = Create(client, lifetime).StartedAsync(default);

        stopping.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => registration);
    }
}
