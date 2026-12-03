using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Wordiny.Api.Models;
using Wordiny.Api.Resources;
using Wordiny.Api.Services;
using Wordiny.Api.Services.Handlers;
using Wordiny.DataAccess.Models;

namespace Wordiny.Api.Tests;

public class CitySearchTimeoutTests
{
    [Fact]
    public async Task Timeout_keeps_setup_state_and_explains_how_to_retry()
    {
        var users = Substitute.For<IUserService>();
        users.GetInputStateAsync(123, default).Returns(UserInputState.SetTimeZone);
        var telegram = Substitute.For<ITelegramApiService>();
        var oxilor = Substitute.For<IOxilorApiService>();
        oxilor.FindCitiesByNameAsync("Минск", default).Returns(Task.FromException<CityData[]>(new TaskCanceledException()));
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            Substitute.For<IPhraseService>(), oxilor);

        await handler.HandleAsync(new Message(123, "Минск"));

        await telegram.Received(1).SendMessageAsync(123, BotMessages.CitySearchTimedOut, null, default);
        await users.DidNotReceive().SetInputStateAsync(Arg.Any<long>(), Arg.Any<UserInputState>(), Arg.Any<CancellationToken>());
        await users.DidNotReceive().SetTimeZoneAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Caller_cancellation_is_propagated_instead_of_reporting_search_timeout()
    {
        using var cancellation = new CancellationTokenSource();
        var users = Substitute.For<IUserService>();
        users.GetInputStateAsync(123, cancellation.Token).Returns(UserInputState.SetTimeZone);
        var telegram = Substitute.For<ITelegramApiService>();
        var oxilor = Substitute.For<IOxilorApiService>();
        oxilor.FindCitiesByNameAsync("Минск", cancellation.Token).Returns(_ =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<CityData[]>(cancellation.Token);
        });
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            Substitute.For<IPhraseService>(), oxilor);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.HandleAsync(new Message(123, "Минск"), cancellation.Token));

        Assert.Empty(telegram.ReceivedCalls());
    }
}
