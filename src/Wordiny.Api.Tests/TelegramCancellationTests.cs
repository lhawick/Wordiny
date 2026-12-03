using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Wordiny.Api.Models;
using Wordiny.Api.Services;

namespace Wordiny.Api.Tests;

public class TelegramCancellationTests
{
    [Fact]
    public async Task Already_cancelled_send_does_not_call_sdk()
    {
        var client = Substitute.For<ITelegramBotClient>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new TelegramApiService(client).SendMessageAsync(123, "test", token: cancellation.Token));

        Assert.Empty(client.ReceivedCalls());
    }

    [Fact]
    public async Task Inflight_send_observes_cancellation_without_wrapping_it_as_delivery_failure()
    {
        var client = Substitute.For<ITelegramBotClient>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SendRequest(Arg.Any<IRequest<Telegram.Bot.Types.Message>>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
                return new Telegram.Bot.Types.Message();
            });
        using var cancellation = new CancellationTokenSource();
        var send = new TelegramApiService(client).SendMessageAsync(123, "test", token: cancellation.Token);
        await started.Task;

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
    }

    [Fact]
    public async Task Html_and_inline_buttons_are_preserved()
    {
        var client = Substitute.For<ITelegramBotClient>();
        client.SendRequest(Arg.Any<IRequest<Telegram.Bot.Types.Message>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new Telegram.Bot.Types.Message()));

        await new TelegramApiService(client).SendMessageAsync(123, "<b>test</b>", [new InlineButton("Choose", "city:UTC")]);

        await client.Received(1).SendRequest(Arg.Is<IRequest<Telegram.Bot.Types.Message>>(x =>
            x is SendMessageRequest && ((SendMessageRequest)x).Text.Trim() == "<b>test</b>"
                && ((SendMessageRequest)x).ReplyMarkup != null), Arg.Any<CancellationToken>());
    }
}
