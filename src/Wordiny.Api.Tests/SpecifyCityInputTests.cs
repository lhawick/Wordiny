using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Wordiny.Api.Models;
using Wordiny.Api.Resources;
using Wordiny.Api.Services;
using Wordiny.Api.Services.Handlers;
using Wordiny.DataAccess.Models;

namespace Wordiny.Api.Tests;

public class SpecifyCityInputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Input_while_choosing_city_explains_buttons_without_changing_state(bool withLocation)
    {
        var users = Substitute.For<IUserService>();
        users.GetInputStateAsync(123, default).Returns(UserInputState.SpecifyCity);
        var telegram = Substitute.For<ITelegramApiService>();
        var oxilor = Substitute.For<IOxilorApiService>();
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            Substitute.For<IPhraseService>(), oxilor);
        var message = new Message(123, withLocation ? "" : "1")
        {
            Location = withLocation ? new Location(27.5, 53.9) : null
        };

        await handler.HandleAsync(message);

        await telegram.Received(1).SendMessageAsync(123, BotMessages.SpecifyCity_ChooseButton, null, default);
        await users.DidNotReceive().SetInputStateAsync(Arg.Any<long>(), Arg.Any<UserInputState>(), Arg.Any<CancellationToken>());
        await users.DidNotReceive().SetTimeZoneAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await oxilor.DidNotReceive().FindCitiesByNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
