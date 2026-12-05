using Wordiny.Api.Models;
using Wordiny.Api.Resources;

namespace Wordiny.Api.Services.Handlers;

public interface ICallbackQueryHandler
{
    Task HandleAsync(CallbackQuery callback, CancellationToken token = default);
}

public class CallbackQueryHandler : ICallbackQueryHandler
{
    private readonly ILogger<CallbackQueryHandler> _logger;
    private readonly ITelegramApiService _telegramApiService;

    public CallbackQueryHandler(
        ILogger<CallbackQueryHandler> logger,
        ITelegramApiService telegramApiService)
    {
        _logger = logger;
        _telegramApiService = telegramApiService;
    }

    public async Task HandleAsync(CallbackQuery callback, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(callback, nameof(callback));

        var userId = callback.UserId;

        if (string.IsNullOrWhiteSpace(callback.Data))
        {
            _logger.LogError("No callback data (userId: {userId})", userId);

            return;
        }

        await _telegramApiService.SendMessageAsync(userId, BotMessages.UnknowCallbackType, token: token);
    }
}
