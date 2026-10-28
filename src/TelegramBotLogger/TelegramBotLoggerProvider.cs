using Microsoft.Extensions.Logging;
using System.Threading.Channels;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;

namespace TelegramBotLogger;

public sealed class TelegramBotLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly Dictionary<string, TelegramBotLogger> _loggers = new();
    private readonly object _gate = new();
    private readonly ChatId[] _usersToSend;
    private readonly ITelegramBotClient _telegramBotClient;
    private readonly CancellationTokenSource _cts = new();
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(1000)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.Wait,
        AllowSynchronousContinuations = false
    });
    private readonly Task _sender;
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();
    private volatile bool _disposed;
    private long _dropped;
    private TimeSpan _sendDelay = TimeSpan.FromSeconds(3.1);

    public TelegramBotLoggerProvider(ChatId[] usersToSend, ITelegramBotClient telegramBotClient)
    {
        ArgumentNullException.ThrowIfNull(usersToSend);
        ArgumentNullException.ThrowIfNull(telegramBotClient);
        _usersToSend = usersToSend.Distinct().ToArray();
        _telegramBotClient = telegramBotClient;
        _sender = Task.Run(SendLogsAsync);
    }

    internal bool IsDisposed => _disposed;
    internal IExternalScopeProvider Scopes => Volatile.Read(ref _scopes);
    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
    {
        ArgumentNullException.ThrowIfNull(scopeProvider);
        Volatile.Write(ref _scopes, scopeProvider);
    }

    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryName);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_loggers.TryGetValue(categoryName, out var logger))
                _loggers[categoryName] = logger = new TelegramBotLogger(this, categoryName);
            return logger;
        }
    }

    internal void Write(LogLevel level, string text)
    {
        if (level is not (LogLevel.Warning or LogLevel.Error or LogLevel.Critical))
            return;

        lock (_gate)
        {
            if (_disposed)
                return;
            // Never block the caller while waiting for Telegram or space in its queue.
            if (_usersToSend.Length > 0 && !_queue.Writer.TryWrite(text))
                Interlocked.Increment(ref _dropped);
        }
    }

    private async Task SendLogsAsync()
    {
        var token = _cts.Token;
        try
        {
            await foreach (var text in _queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                ReportDropped();
                foreach (var userId in _usersToSend)
                    await SendAsync(userId, text, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ReportFailure("Telegram shutdown timeout reached. Remaining notifications were not sent.");
        }
        catch (Exception ex)
        {
            ReportFailure($"Telegram sender stopped ({ex.GetType().Name}). Remaining notifications were not sent.");
        }
        finally
        {
            _queue.Writer.TryComplete();
            ReportDropped();
        }
    }

    private async Task SendAsync(ChatId userId, string text, CancellationToken token)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            // Applied before every request, including retries and failed deliveries.
            await Task.Delay(_sendDelay, token).ConfigureAwait(false);
            _sendDelay = TimeSpan.FromSeconds(3.1);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                // Plain text needs no HTML escaping and cannot break Telegram markup.
                await _telegramBotClient.SendMessage(userId, text, cancellationToken: timeout.Token)
                    .WaitAsync(timeout.Token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (ApiRequestException ex) when (ex.ErrorCode == 429)
            {
                _sendDelay = TimeSpan.FromSeconds(Math.Max(3.1, ex.Parameters?.RetryAfter ?? 5));
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException ||
                                       ex is ApiRequestException { ErrorCode: >= 500 })
            {
                _sendDelay = TimeSpan.FromSeconds(Math.Max(3.1, attempt * 2));
            }
            catch (Exception ex)
            {
                // A failed recipient must not prevent delivery to the others.
                ReportFailure($"Telegram delivery to {userId} failed ({ex.GetType().Name}).");
                return;
            }
        }
        ReportFailure($"Telegram delivery to {userId} failed after 3 attempts. Notification was not delivered.");
    }

    private void ReportDropped()
    {
        var count = Interlocked.Exchange(ref _dropped, 0);
        if (count > 0)
            ReportFailure($"Telegram queue full: {count} notifications skipped.");
    }

    internal void ReportFailure(string message)
    {
        // Do not send these diagnostics through ILoggerFactory: that would recurse.
        WriteError(message);
    }

    private static void WriteError(string message)
    {
        // Network exception messages can contain a bot token, so only types are logged above.
        try { Console.Error.WriteLine($"TelegramBotLogger: {message}"); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _queue.Writer.TryComplete();
            _cts.CancelAfter(TimeSpan.FromSeconds(5));
        }
        _sender.GetAwaiter().GetResult();
        lock (_gate)
        {
            _cts.Dispose();
            _loggers.Clear();
            while (_queue.Reader.TryRead(out _)) { }
        }
    }

}
