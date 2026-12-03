using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Wordiny.Api.Models;
using Wordiny.Api.Resources;
using Wordiny.Api.Services;
using Wordiny.Api.Services.Handlers;
using Wordiny.DataAccess.Models;

namespace Wordiny.Api.Tests;

public class StartResumeTests
{
    [Theory]
    [InlineData(UserInputState.SetTimeZone)]
    [InlineData(UserInputState.SpecifyCity)]
    [InlineData(UserInputState.ConfirmTimeZone)]
    [InlineData(UserInputState.SetFrequence)]
    [InlineData(UserInputState.AwaitingPhraseAdding)]
    [InlineData(UserInputState.AwaitingPhraseTranslation)]
    public async Task Start_resumes_current_step_without_resetting_user_data(UserInputState state)
    {
        var users = Substitute.For<IUserService>();
        users.GetUserAsync(123, default).Returns(new User(123) { InputState = state });
        var telegram = Substitute.For<ITelegramApiService>();
        var phrases = Substitute.For<IPhraseService>();
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            phrases, Substitute.For<IOxilorApiService>());
        var expected = state switch
        {
            UserInputState.SetTimeZone => BotMessages.SetupTimeZone,
            UserInputState.SpecifyCity => BotMessages.StartSpecifyCity,
            UserInputState.ConfirmTimeZone => BotMessages.StartConfirmTimeZone,
            UserInputState.SetFrequence => BotMessages.SetupFrequency,
            UserInputState.AwaitingPhraseAdding => BotMessages.StartAwaitingPhrase,
            _ => BotMessages.StartAwaitingTranslation
        };

        await handler.HandleAsync(new Message(123, "/start"));

        await telegram.Received(1).SendMessageAsync(123, expected, null, default);
        await users.DidNotReceive().SetInputStateAsync(Arg.Any<long>(), Arg.Any<UserInputState>(), Arg.Any<CancellationToken>());
        await users.DidNotReceive().SetTimeZoneAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await users.DidNotReceive().AddUserAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        Assert.Empty(phrases.ReceivedCalls());
    }

    [Fact]
    public async Task Returning_disabled_user_is_enabled_and_resumes_current_step()
    {
        var user = new User(123) { InputState = UserInputState.AwaitingPhraseTranslation };
        user.Disable();
        var users = Substitute.For<IUserService>();
        users.GetUserAsync(123, default).Returns(user);
        var telegram = Substitute.For<ITelegramApiService>();
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            Substitute.For<IPhraseService>(), Substitute.For<IOxilorApiService>());

        await handler.HandleAsync(new Message(123, "/start"));

        await users.Received(1).EnableUserAsync(123, default);
        await telegram.Received(1).SendMessageAsync(123, BotMessages.UserReturn, null, default);
        await telegram.Received(1).SendMessageAsync(123, BotMessages.StartAwaitingTranslation, null, default);
    }

    [Fact]
    public async Task Existing_user_without_active_step_starts_setup()
    {
        var users = Substitute.For<IUserService>();
        users.GetUserAsync(123, default).Returns(new User(123));
        var telegram = Substitute.For<ITelegramApiService>();
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            Substitute.For<IPhraseService>(), Substitute.For<IOxilorApiService>());

        await handler.HandleAsync(new Message(123, "/start"));

        await users.Received(1).SetInputStateAsync(123, UserInputState.SetTimeZone, default);
        await telegram.Received(1).SendMessageAsync(123, BotMessages.SetupTimeZone, null, default);
    }
}
