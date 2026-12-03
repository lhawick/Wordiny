using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Extensions;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Wordiny.Api.Models;
using Wordiny.Api.Services;
using Wordiny.Api.Services.Handlers;
using Wordiny.DataAccess.Models;

namespace Wordiny.Api.Tests;

public class HtmlEscapingTests
{
    private const long UserId = 123;
    private const string Input = "<img src=\"https://example.com/image.jpg\"> & <b>hello</b>";

    [Fact]
    public async Task Phrase_is_escaped_in_reply_but_saved_unchanged()
    {
        var users = Substitute.For<IUserService>();
        users.GetInputStateAsync(UserId, default).Returns(UserInputState.AwaitingPhraseAdding);
        var telegram = Substitute.For<ITelegramApiService>();
        var phrases = Substitute.For<IPhraseService>();
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            phrases, Substitute.For<IOxilorApiService>());

        await handler.HandleAsync(new Message(UserId, Input));

        await phrases.Received(1).AddNewPhraseAsync(UserId, Input, default);
        await telegram.Received(1).SendMessageAsync(UserId,
            Arg.Is<string>(x => x.Contains(HtmlText.Escape(Input)) && !x.Contains("<img") && x.Contains("<keyboard reply>")),
            null, default);
    }

    [Fact]
    public async Task Phrase_and_translation_are_escaped_in_confirmation()
    {
        var users = Substitute.For<IUserService>();
        users.GetInputStateAsync(UserId, default).Returns(UserInputState.AwaitingPhraseTranslation);
        var telegram = Substitute.For<ITelegramApiService>();
        var phrases = Substitute.For<IPhraseService>();
        phrases.AddTranslationToLastPhraseAsync(UserId, Input, default).Returns(new Phrase(UserId, Input, Input));
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            phrases, Substitute.For<IOxilorApiService>());

        await handler.HandleAsync(new Message(UserId, Input));

        await telegram.Received(1).SendMessageAsync(UserId,
            Arg.Is<string>(x => x.Contains(HtmlText.Escape(Input)) && !x.Contains("<img")), null, default);
    }

    [Fact]
    public async Task City_names_are_escaped_in_candidate_list()
    {
        var users = Substitute.For<IUserService>();
        users.GetInputStateAsync(UserId, default).Returns(UserInputState.SetTimeZone);
        var telegram = Substitute.For<ITelegramApiService>();
        var oxilor = Substitute.For<IOxilorApiService>();
        oxilor.FindCitiesByNameAsync("city", default).Returns([new CityData(Input, "UTC"), new CityData("Other", "UTC")]);
        var handler = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            Substitute.For<IPhraseService>(), oxilor);

        await handler.HandleAsync(new Message(UserId, "city"));

        await telegram.Received(1).SendMessageAsync(UserId,
            Arg.Is<string>(x => x.Contains(HtmlText.Escape(Input)) && !x.Contains("<img")),
            Arg.Any<IEnumerable<InlineButton>>(), default);
    }

    [Fact]
    public async Task Button_attributes_round_trip_without_injecting_another_button()
    {
        var client = Substitute.For<ITelegramBotClient>();
        SendMessageRequest? sent = null;
        client.SendRequest(Arg.Any<IRequest<Telegram.Bot.Types.Message>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sent = Assert.IsType<SendMessageRequest>(call[0]);
                return Task.FromResult(new Telegram.Bot.Types.Message());
            });
        var service = new TelegramApiService(client);
        const string text = "\"><button text=\"injected\" callback=\"bad\"> & <";

        await service.SendMessageAsync(UserId, "<b>Trusted template</b>", [new InlineButton(text, text)]);

        Assert.NotNull(sent);
        Assert.Equal("<b>Trusted template</b>", sent.Text.Trim());
        var markup = Assert.IsType<Telegram.Bot.Types.ReplyMarkups.InlineKeyboardMarkup>(sent.ReplyMarkup);
        var button = Assert.Single(Assert.Single(markup.InlineKeyboard));
        Assert.Equal(text, button.Text);
        Assert.Equal(text, button.CallbackData);
    }
}
