using Telegram.Bot;
using Telegram.Bot.Args;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types;

namespace Wordiny.Api.Services;

// SendHtml has no cancellation parameter in Telegram.Bot 22.10.1.
// This per-operation adapter forwards its token to every request made by the helper.
internal sealed class CancellationTelegramBotClient(ITelegramBotClient client, CancellationToken token) : ITelegramBotClient
{
    public bool LocalBotServer => client.LocalBotServer;
    public long BotId => client.BotId;
    public TimeSpan Timeout { get => client.Timeout; set => client.Timeout = value; }
    public IExceptionParser ExceptionsParser { get => client.ExceptionsParser; set => client.ExceptionsParser = value; }

    public event AsyncEventHandler<ApiRequestEventArgs>? OnMakingApiRequest
    {
        add => client.OnMakingApiRequest += value;
        remove => client.OnMakingApiRequest -= value;
    }

    public event AsyncEventHandler<ApiResponseEventArgs>? OnApiResponseReceived
    {
        add => client.OnApiResponseReceived += value;
        remove => client.OnApiResponseReceived -= value;
    }

    public async Task<TResponse> SendRequest<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
        linked.Token.ThrowIfCancellationRequested();
        return await client.SendRequest(request, linked.Token);
    }

    public async Task<bool> TestApi(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
        return await client.TestApi(linked.Token);
    }

    public async Task DownloadFile(string filePath, Stream destination, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
        await client.DownloadFile(filePath, destination, linked.Token);
    }

    public async Task DownloadFile(TGFile file, Stream destination, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
        await client.DownloadFile(file, destination, linked.Token);
    }
}
