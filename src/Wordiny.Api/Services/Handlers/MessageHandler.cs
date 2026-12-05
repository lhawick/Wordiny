using Microsoft.Extensions.Options;
using Telegram.Bot.Extensions;
using Wordiny.Api.Config;
using Wordiny.Api.Helpers;
using Wordiny.Api.Models;
using Wordiny.Api.Resources;
using Wordiny.DataAccess.Models;

namespace Wordiny.Api.Services.Handlers;

internal interface IMessageHandler
{
    Task HandleAsync(Message message, CancellationToken token = default);
}

internal class MessageHandler : IMessageHandler
{
    private readonly ILogger<MessageHandler> _logger;
    private readonly IUserService _userService;
    private readonly ITelegramApiService _telegramApiService;
    private readonly IPhraseService _phraseService;
    private readonly string _setupTimeZoneMessage;

    public MessageHandler(
        ILogger<MessageHandler> logger,
        IUserService userService,
        ITelegramApiService telegramApiService,
        IPhraseService phraseService,
        IOptions<WordinyBotConfig> botConfig)
    {
        _logger = logger;
        _userService = userService;
        _telegramApiService = telegramApiService;
        _phraseService = phraseService;
        _setupTimeZoneMessage = string.Format(BotMessages.SetupTimeZone, HtmlText.Escape(botConfig.Value.TimeZoneMiniAppUrl));
    }

    public async Task HandleAsync(Message message, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(message, nameof(message));

        if (message.WebAppData is not null)
        {
            await HandleTimeZoneAsync(message, token);
        }
        else if (BotCommands.IsBotComamand(message.Text))
        {
            await HandleBotCommandAsync(message, token);
        }
        else
        {
            await HandleUserInputAsync(message, token);
        }
    }

    private async Task HandleTimeZoneAsync(Message message, CancellationToken token)
    {
        var userId = message.UserId;
        if (await _userService.GetInputStateAsync(userId, token) != UserInputState.SetTimeZone)
        {
            return;
        }

        // Web App data is client input. Accept only supported IANA names, not Windows IDs or offsets.
        var timeZoneId = message.WebAppData!;
        if (string.IsNullOrWhiteSpace(timeZoneId) || timeZoneId.Length > 64
            || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var timeZone)
            || (!timeZone.HasIanaId && timeZoneId != "UTC"))
        {
            await _telegramApiService.SendMessageAsync(userId,
                BotMessages.SetupTimeZone_Failed + "\n\n" + _setupTimeZoneMessage, token: token);
            return;
        }

        await _userService.SetTimeZoneAsync(userId, timeZone.Id, token);
        await _userService.SetInputStateAsync(userId, UserInputState.SetFrequence, token);
        await _telegramApiService.SendMessageAsync(userId, BotMessages.SetupFrequency, token: token);
    }

    private async Task HandleBotCommandAsync(Message message, CancellationToken token = default)
    {
        var userId = message.UserId;

        switch (message.Text)
        {
            case BotCommands.START:
                {
                    var user = await _userService.GetUserAsync(userId, token);
                    if (user != null)
                    {
                        if (user.IsDisabled)
                        {
                            await _userService.EnableUserAsync(userId, token);
                            await _telegramApiService.SendMessageAsync(userId, BotMessages.UserReturn, token: token);
                        }

                        break;
                    }

                    var newUser = await _userService.AddUserAsync(userId, token);
                    if (newUser is null)
                    {
                        _logger.LogWarning("User {userId} is already exist", userId);
                    }

                    await _telegramApiService.SendMessageAsync(userId, BotMessages.Welcome, token: token);
                    await _userService.SetInputStateAsync(userId, UserInputState.SetTimeZone, token);
                    await _telegramApiService.SendMessageAsync(userId, _setupTimeZoneMessage, token: token);

                    break;
                }
            default:
                {
                    await _telegramApiService.SendMessageAsync(userId, BotMessages.UnknowBotCommand, token: token);
                    break;
                }
        }
    }

    private async Task HandleUserInputAsync(Message message, CancellationToken token = default)
    {
        var userId = message.UserId;
        var userInputState = await _userService.GetInputStateAsync(userId, token);

        switch (userInputState)
        {
            case UserInputState.SetTimeZone:
                await _telegramApiService.SendMessageAsync(userId, _setupTimeZoneMessage, token: token);
                break;
            case UserInputState.SetFrequence:
                {
                    if (!Enum.TryParse<RepeatFrequencyInDay>(message.Text, true, out var frequencyInDay)
                        || !Enum.IsDefined(frequencyInDay))
                    {
                        await _telegramApiService.SendMessageAsync(
                            userId,
                            BotMessages.SetupFrequency_InvalidInput,
                            token: token);

                        break;
                    }

                    await _userService.SetRepeatFrequencyInDayAsync(userId, frequencyInDay, token);
                    await _telegramApiService.SendMessageAsync(userId, BotMessages.SetupFinished, token: token);
                    await _userService.SetInputStateAsync(userId, UserInputState.AwaitingPhraseAdding, token);

                    break;
                }
            case UserInputState.AwaitingPhraseAdding:
                {
                    if (string.IsNullOrWhiteSpace(message.Text))
                    {
                        _logger.LogError("User {userId} send a empty phrase", userId);
                        break;
                    }

                    var addedPhrase = await _phraseService.AddNewPhraseAsync(userId, message.Text, token);
                    await _userService.SetInputStateAsync(userId, UserInputState.AwaitingPhraseTranslation, token);
                    await _telegramApiService.SendMessageAsync(
                        userId, 
                        string.Format(BotMessages.AwaitingPhraseTranslation, message.Text),
                        token: token);

                    break;
                }
            case UserInputState.AwaitingPhraseTranslation:
                {
                    if (string.IsNullOrWhiteSpace(message.Text))
                    {
                        _logger.LogError("User {userId} send a empty translation", userId);
                        break;
                    }

                    if (message.Text == ReplyActions.CANCEL_INPUT)
                    {
                        await _userService.SetInputStateAsync(userId, UserInputState.AwaitingPhraseAdding, token);
                        await _phraseService.RemoveLastPhraseAsync(userId, token);
                        await _telegramApiService.SendMessageAsync(
                            userId, 
                            BotMessages.AwaitingWordTranslation_Cancel, 
                            token: token);

                        break;
                    }

                    var phrase = await _phraseService.AddTranslationToLastPhraseAsync(userId, message.Text, token);
                    await _userService.SetInputStateAsync(userId, UserInputState.AwaitingPhraseAdding, token);

                    var responseMessage = string.Format(
                        BotMessages.AwaitingWordTranslation_Complete, 
                        phrase.NativeText, 
                        phrase.TranslationText);

                    await _telegramApiService.SendMessageAsync(
                        userId, 
                        responseMessage,
                        token: token);

                    break;
                }
            case UserInputState.None:
                _logger.LogWarning("Try handle setup settings while user {userId} has not active setting process", userId);
                return;

            default:
                throw new InvalidOperationException($"No handlers for user input state {userInputState}");
        }
    }
}
