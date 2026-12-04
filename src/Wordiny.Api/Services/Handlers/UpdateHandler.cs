using Wordiny.Api.Exceptions;
using System.Data.Common;
using Telegram.Bot.Types.Enums;
using Wordiny.Api.Extensions;
using Wordiny.Api.Models;
using Wordiny.Api.Resources;
using Wordiny.DataAccess;

namespace Wordiny.Api.Services.Handlers;

public enum UpdateHandleResult
{
    Success = 1,
    RetryNeeded = 2,
    Error = 3,
}

public interface IUpdateHandler
{
    Task<UpdateHandleResult> HandleAsync(Telegram.Bot.Types.Update update, CancellationToken token = default);
}

internal class UpdateHandler : IUpdateHandler
{
    private readonly ILogger<UpdateHandler> _logger;
    private readonly IMessageHandler _messageHandler;
    private readonly ICallbackQueryHandler _callbackQueryHandler;
    private readonly WordinyDbContext _dbContext;
    private readonly IUserService _userService;
    private readonly ITelegramApiService _telegramApiService;
    private readonly ICacheService _cacheService;
    
    private readonly MessageType[] _allowedMessageTypes = [MessageType.Text, MessageType.Location];

    public UpdateHandler(
        ILogger<UpdateHandler> logger,
        IMessageHandler messageHandler,
        ICallbackQueryHandler callbackQueryHandler,
        WordinyDbContext dbContext,
        IUserService userService,
        ITelegramApiService telegramApiService,
        ICacheService cacheService)
    {
        _logger = logger;
        _messageHandler = messageHandler;
        _callbackQueryHandler = callbackQueryHandler;
        _dbContext = dbContext;
        _userService = userService;
        _telegramApiService = telegramApiService;
        _cacheService = cacheService;
    }

    public async Task<UpdateHandleResult> HandleAsync(Telegram.Bot.Types.Update update, CancellationToken token = default)
    {
        // Acknowledge the transport event before database work or potentially slow handlers.
        if (update.CallbackQuery is { } callbackQuery)
        {
            try
            {
                await _telegramApiService.AnswerCallbackQueryAsync(callbackQuery.Id, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // An expired callback or failed acknowledgement must not discard the user's action.
                _logger.LogWarning(ex, "Failed to answer callback query {callbackQueryId}", callbackQuery.Id);
            }
        }

        using var dbTransaction = await _dbContext.Database.BeginTransactionAsync(token);

        try
        {
            await HandleInnerAsync(update, token);
            _cacheService.Flush();
            await dbTransaction.CommitAsync(token);

            return UpdateHandleResult.Success;
        }
        catch (UserUndeliverableException ex)
        {
            _logger.LogError(
                ex, 
                "User {userId} undeliverable: {errorMessage}", ex.UserId, ex.GetFullExceptionMessage());

            _cacheService.Clear();
            await dbTransaction.RollbackAsync(token);
            _dbContext.ChangeTracker.Clear();

            if (ex.IsDeleted)
            {
                await _userService.DeleteUserAsync(ex.UserId, CancellationToken.None);
            }
            else
            {
                await _userService.DisabledUserAsync(ex.UserId, CancellationToken.None);
            }

            await _dbContext.SaveChangesAsync(CancellationToken.None);

            return UpdateHandleResult.Success;
        }
        catch (TelegramSendMessageException ex)
        {
            _logger.LogError(
                "Failed to send message to user {userId}: {errorMessage}", ex.UserId, ex.GetFullExceptionMessage());

            await dbTransaction.RollbackAsync(token);
            _cacheService.Clear();

            return UpdateHandleResult.RetryNeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception occured: {errorMessage}", ex.GetFullExceptionMessage());

            if (update?.Message?.From != null)
            {
                await _telegramApiService.SendMessageAsync(
                    update.Message.From.Id,
                    BotMessages.UnexpectedError,
                    token: token);
            }

            _cacheService.Clear();
            await dbTransaction.RollbackAsync(token);

            if (ex is DbException)
            {
                return UpdateHandleResult.RetryNeeded;
            }

            return UpdateHandleResult.Error;
        }
    }

    private async Task HandleInnerAsync(Telegram.Bot.Types.Update update, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        switch (update)
        {
            case  { Message: { } msg }:
                {
                    if (msg.From is null)
                    {
                        _logger.LogError("Update message user is null");
                        break;
                    }

                    if (!_allowedMessageTypes.Contains(msg.Type))
                    {
                        _logger.LogError(
                            "Message type {messageType} is not allowed",
                            msg.Type);

                        await _telegramApiService.SendMessageAsync(
                            msg.From.Id, 
                            BotMessages.UnknowMessageType, 
                            token: token);

                        break;
                    }

                    var message = new Message(msg.From.Id, msg.Text ?? string.Empty);
                    if (msg.Location != null)
                    {
                        message.Location = new(msg.Location.Longitude, msg.Location.Latitude);
                    }

                    await _messageHandler.HandleAsync(message, token);

                    break;
                }
            case { CallbackQuery: { } callbackQuery }:
                {
                    if (string.IsNullOrWhiteSpace(callbackQuery.Data))
                    {
                        _logger.LogError("Callback query data is empty");
                        break;
                    }

                    if (callbackQuery.Message is null)
                    {
                        _logger.LogError("Callback message id is null");
                        break;
                    }

                    var callback = new CallbackQuery(
                        callbackQuery.From.Id, 
                        callbackQuery.Message.Id, 
                        callbackQuery.Data);

                    await _callbackQueryHandler.HandleAsync(callback, token);

                    break;
                }
            default:
                {
                    _logger.LogError("No handlers for update type: {updateType}", update.Type);
                    break;
                }
        }
    }
}
