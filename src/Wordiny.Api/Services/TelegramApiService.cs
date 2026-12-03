using System.Text;
using Telegram.Bot;
using Telegram.Bot.Extensions;
using Wordiny.Api.Exceptions;
using Wordiny.Api.Extensions;
using Wordiny.Api.Models;

namespace Wordiny.Api.Services;

public interface ITelegramApiService
{
    public Task<Telegram.Bot.Types.Message> SendMessageAsync(
        long userId, 
        string message,
        IEnumerable<InlineButton>? inlineButtons = null,
        CancellationToken token = default);

    public Task DeleteMessageAsync(
        long userId,
        int messageId,
        CancellationToken token = default);
}

public class TelegramApiService : ITelegramApiService
{
    private readonly ITelegramBotClient _botClient;

    public TelegramApiService([FromKeyedServices("Wordiny")] ITelegramBotClient botClient)
    {
        _botClient = botClient;
    }

    public async Task<Telegram.Bot.Types.Message> SendMessageAsync(
        long userId, 
        string message,
        IEnumerable<InlineButton>? inlineButtons = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(message, nameof(message));

        if (inlineButtons != null)
        {
            message = AddInlineButtonsToMessage(message, inlineButtons);            
        }

        try
        {
            var sentMessages = await new CancellationTelegramBotClient(_botClient, token).SendHtml(userId, message);

            return sentMessages.First();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // https://stackoverflow.com/questions/35263618/how-can-i-detect-whether-a-user-deletes-the-telegram-bot-chat
            if (ex.Message.Contains("blocked"))
            {
                throw new UserUndeliverableException(userId, isDeleted: false, ex.Message);
            }
            else if (ex.Message.Contains("deactivated"))
            {
                throw new UserUndeliverableException(userId, isDeleted: true, ex.Message);
            }

            throw new TelegramSendMessageException(userId, ex.GetFullExceptionMessage());
        }
    }

    private static string AddInlineButtonsToMessage(string message, IEnumerable<InlineButton> inlineButtons)
    {
        ArgumentNullException.ThrowIfNull(inlineButtons, nameof(inlineButtons));

        var sb = new StringBuilder(message);
        sb.AppendLine("<keyboard>");

        foreach (var inlineButton in inlineButtons)
        {
            sb.AppendLine($"<button text=\"{inlineButton.Text}\" callback=\"{inlineButton.Data}\">");
        }

        sb.AppendLine("</keyboard>");

        return sb.ToString();
    }

    public async Task DeleteMessageAsync(long userId, int messageId, CancellationToken token = default)
    {
        await _botClient.DeleteMessage(userId, messageId, token);
    }
}
