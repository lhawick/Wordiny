using System.Text;
using GeoTimeZone;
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
    private readonly IOxilorApiService _oxilorApiService;

    public MessageHandler(
        ILogger<MessageHandler> logger,
        IUserService userService,
        ITelegramApiService telegramApiService,
        IPhraseService phraseService,
        IOxilorApiService oxilorApiService)
    {
        _logger = logger;
        _userService = userService;
        _telegramApiService = telegramApiService;
        _phraseService = phraseService;
        _oxilorApiService = oxilorApiService;
    }

    public async Task HandleAsync(Message message, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(message, nameof(message));

        if (BotCommands.IsBotComamand(message.Text))
        {
            await HandleBotCommandAsync(message, token);
        }
        else
        {
            await HandleUserInputAsync(message, token);
        }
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

                        await ResumeDialogAsync(userId, user.InputState, token);
                        break;
                    }

                    var newUser = await _userService.AddUserAsync(userId, token);
                    if (newUser is null)
                    {
                        _logger.LogWarning("User {userId} is already exist", userId);
                    }

                    await _telegramApiService.SendMessageAsync(userId, BotMessages.Welcome, token: token);
                    await _userService.SetInputStateAsync(userId, UserInputState.SetTimeZone, token);
                    await _telegramApiService.SendMessageAsync(userId, BotMessages.SetupTimeZone, token: token);

                    break;
                }
            default:
                {
                    await _telegramApiService.SendMessageAsync(userId, BotMessages.UnknowBotCommand, token: token);
                    break;
                }
        }
    }

    private async Task ResumeDialogAsync(long userId, UserInputState state, CancellationToken token)
    {
        var prompt = state switch
        {
            UserInputState.None or UserInputState.SetTimeZone => BotMessages.SetupTimeZone,
            UserInputState.SpecifyCity => BotMessages.StartSpecifyCity,
            UserInputState.ConfirmTimeZone => BotMessages.StartConfirmTimeZone,
            UserInputState.SetFrequence => BotMessages.SetupFrequency,
            UserInputState.AwaitingPhraseAdding => BotMessages.StartAwaitingPhrase,
            UserInputState.AwaitingPhraseTranslation => BotMessages.StartAwaitingTranslation,
            _ => throw new InvalidOperationException($"No resume prompt for user input state {state}")
        };

        if (state == UserInputState.None)
        {
            await _userService.SetInputStateAsync(userId, UserInputState.SetTimeZone, token);
        }

        await _telegramApiService.SendMessageAsync(userId, prompt, token: token);
    }

    private async Task HandleUserInputAsync(Message message, CancellationToken token = default)
    {
        var userId = message.UserId;
        var userInputState = await _userService.GetInputStateAsync(userId, token);

        switch (userInputState)
        {
            case UserInputState.SetTimeZone:
                {
                    if (message.Location is not null)
                    {
                        var tzResult = TimeZoneLookup.GetTimeZone(message.Location.Latitude, message.Location.Longitude);
                        if (string.IsNullOrWhiteSpace(tzResult.Result))
                        {
                            await _telegramApiService.SendMessageAsync(
                                userId,
                                BotMessages.SetupTimeZone_Failed,
                                token: token);

                            break;
                        }

                        var ianaTzId = tzResult.Result;

                        await _userService.SetTimeZoneAsync(userId, ianaTzId, token);
                        await _userService.SetInputStateAsync(userId, UserInputState.ConfirmTimeZone, token);

                        var tzInfo = TimeZoneInfo.FindSystemTimeZoneById(ianaTzId);

                        await _telegramApiService.SendMessageAsync(
                            userId, 
                            string.Format(BotMessages.ConfirmTimeZone, tzInfo.DisplayName), 
                            token: token);

                        break;
                    }
                    else if (!string.IsNullOrWhiteSpace(message.Text))
                    {
                        CityData[] foundCities;
                        try
                        {
                            foundCities = await _oxilorApiService.FindCitiesByNameAsync(message.Text, token);
                        }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested)
                        {
                            _logger.LogWarning("City search timed out for user {userId}", userId);
                            await _telegramApiService.SendMessageAsync(userId, BotMessages.CitySearchTimedOut, token: token);
                            break;
                        }
                        if (!foundCities.Any())
                        {
                            await _telegramApiService.SendMessageAsync(
                                userId,
                                BotMessages.SetupTimeZone_CitiesNotFound,
                                token: token
                            );

                            break;
                        }

                        // Нашли один город
                        if (foundCities.Length == 1)
                        {
                            var foundCity = foundCities.Single();

                            await _userService.SetTimeZoneAsync(userId, foundCity.TimeZone, token);
                            await _userService.SetInputStateAsync(userId, UserInputState.ConfirmTimeZone, token);

                            var tzInfo = TimeZoneInfo.FindSystemTimeZoneById(foundCity.TimeZone);

                            await _telegramApiService.SendMessageAsync(
                                userId, 
                                string.Format(BotMessages.ConfirmTimeZone, tzInfo.DisplayName), 
                                token: token);

                            break;
                        }

                        var messageBuilder = new StringBuilder("Уточни свой город:\n");
                        
                        var messageToSend = foundCities
                            .Select((city, i) => $"{++i}. {city.Name}")
                            .Aggregate(messageBuilder, (builder, city) => builder.AppendLine(city))
                            .ToString();

                        await _telegramApiService.SendMessageAsync(
                            userId,
                            messageToSend,
                            foundCities.Select((x, i) => 
                                new InlineButton((++i).ToString(), CallbackCommands.SpecifyCity(x.TimeZone))),
                            token);

                        await _userService.SetInputStateAsync(userId, UserInputState.SpecifyCity, token);
                    }
                    else
                    {
                        await _telegramApiService.SendMessageAsync(userId, BotMessages.SetupTimeZone, token: token);

                        break;
                    }
                    
                    break;
                }
            case UserInputState.ConfirmTimeZone:
                {
                    switch (message.Text.ToLower())
                    {
                        case "да":
                            await _userService.SetInputStateAsync(userId, UserInputState.SetFrequence, token);
                            await _telegramApiService.SendMessageAsync(userId, BotMessages.SetupFrequency, token: token);

                            break;
                        case "нет":
                            await _userService.SetTimeZoneAsync(userId, null, token);
                            await _userService.SetInputStateAsync(userId, UserInputState.SetTimeZone, token);
                            await _telegramApiService.SendMessageAsync(userId, BotMessages.SetupTimeZone, token: token);

                            break;
                        default:
                            {
                                await _telegramApiService.SendMessageAsync(
                                    userId, 
                                    BotMessages.ConfirmTimeZone_InvalidInput, 
                                    token: token);
                                break;
                            }
                    }

                    break;
                }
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
