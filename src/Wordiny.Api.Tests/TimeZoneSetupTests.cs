using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Wordiny.Api.Config;
using Wordiny.Api.Models;
using Wordiny.Api.Resources;
using Wordiny.Api.Services;
using Wordiny.Api.Services.Handlers;
using Wordiny.DataAccess.Models;

namespace Wordiny.Api.Tests;

public class TimeZoneSetupTests
{
    private const long UserId = 123;
    private const string MiniAppUrl = "https://example.com/timezone/index.html";
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly ITelegramApiService _telegram = Substitute.For<ITelegramApiService>();
    private readonly IPhraseService _phrases = Substitute.For<IPhraseService>();
    private readonly MessageHandler _handler;

    public TimeZoneSetupTests()
    {
        _users.GetInputStateAsync(UserId).Returns(UserInputState.SetTimeZone);
        _handler = new MessageHandler(NullLogger<MessageHandler>.Instance, _users, _telegram,
            _phrases, Options.Create(new WordinyBotConfig { TimeZoneMiniAppUrl = MiniAppUrl }));
    }

    [Fact]
    public async Task Start_offers_the_mini_app()
    {
        await _handler.HandleAsync(new Message(UserId, "/start"));

        await _users.Received(1).SetInputStateAsync(UserId, UserInputState.SetTimeZone);
        await _telegram.Received(1).SendMessageAsync(UserId,
            string.Format(BotMessages.SetupTimeZone, MiniAppUrl));
    }

    [Theory]
    [InlineData("Europe/Minsk")]
    [InlineData("Europe/Berlin")]
    [InlineData("Asia/Kolkata")]
    [InlineData("Asia/Calcutta")]
    [InlineData("Pacific/Chatham")]
    [InlineData("UTC")]
    public async Task Confirmed_iana_zone_is_saved_and_frequency_setup_starts(string id)
    {
        await _handler.HandleAsync(new Message(UserId, "") { WebAppData = id });

        await _users.Received(1).SetTimeZoneAsync(UserId, TimeZoneInfo.FindSystemTimeZoneById(id).Id);
        await _users.Received(1).SetInputStateAsync(UserId, UserInputState.SetFrequence);
        await _telegram.Received(1).SendMessageAsync(UserId, BotMessages.SetupFrequency);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("+03:00")]
    [InlineData("UTC+03:00")]
    [InlineData("Минск")]
    [InlineData("Europe/Unknown")]
    [InlineData("Russian Standard Time")]
    [InlineData("{\"timeZone\":\"Europe/Minsk\"}")]
    [InlineData("Europe/Minsk\0")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Invalid_payload_keeps_setup_and_offers_retry(string data)
    {
        await _handler.HandleAsync(new Message(UserId, "") { WebAppData = data });

        await _users.DidNotReceive().SetTimeZoneAsync(Arg.Any<long>(), Arg.Any<string?>());
        await _users.DidNotReceive().SetInputStateAsync(Arg.Any<long>(), Arg.Any<UserInputState>());
        await _telegram.Received(1).SendMessageAsync(UserId,
            BotMessages.SetupTimeZone_Failed + "\n\n" + string.Format(BotMessages.SetupTimeZone, MiniAppUrl));
    }

    [Theory]
    [InlineData("Минск")]
    [InlineData("Europe/Minsk")]
    [InlineData("Да")]
    public async Task Text_cannot_replace_mini_app_confirmation(string text)
    {
        await _handler.HandleAsync(new Message(UserId, text));

        await _users.DidNotReceive().SetTimeZoneAsync(Arg.Any<long>(), Arg.Any<string?>());
        await _telegram.Received(1).SendMessageAsync(UserId, string.Format(BotMessages.SetupTimeZone, MiniAppUrl));
    }

    [Theory]
    [InlineData(UserInputState.SetFrequence)]
    [InlineData(UserInputState.AwaitingPhraseAdding)]
    [InlineData(UserInputState.AwaitingPhraseTranslation)]
    public async Task Stale_web_app_event_is_ignored_in_other_steps(UserInputState state)
    {
        _users.GetInputStateAsync(UserId).Returns(state);

        await _handler.HandleAsync(new Message(UserId, "/start") { WebAppData = "Europe/Minsk" });

        await _users.DidNotReceive().SetTimeZoneAsync(Arg.Any<long>(), Arg.Any<string?>());
        await _users.DidNotReceive().AddUserAsync(Arg.Any<long>());
        Assert.Empty(_telegram.ReceivedCalls());
        Assert.Empty(_phrases.ReceivedCalls());
    }

    [Fact]
    public async Task Caller_cancellation_is_propagated()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        _users.GetInputStateAsync(UserId, cancellation.Token)
            .Returns(Task.FromCanceled<UserInputState>(cancellation.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _handler.HandleAsync(
            new Message(UserId, "") { WebAppData = "Europe/Minsk" }, cancellation.Token));

        Assert.Empty(_telegram.ReceivedCalls());
    }

    [Fact]
    public async Task Frequency_setup_continues_after_time_zone()
    {
        _users.GetInputStateAsync(UserId).Returns(UserInputState.SetFrequence);

        await _handler.HandleAsync(new Message(UserId, "3"));

        await _users.Received(1).SetRepeatFrequencyInDayAsync(UserId, RepeatFrequencyInDay.Three);
        await _users.Received(1).SetInputStateAsync(UserId, UserInputState.AwaitingPhraseAdding);
    }
}
