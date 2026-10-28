using Microsoft.Extensions.Logging;
using System.Text;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace TelegramBotLogger;

public sealed class TelegramBotLogger : ILogger, IDisposable
{
    private readonly TelegramBotLoggerProvider _provider;
    private readonly string _loggerName;
    private readonly bool _ownsProvider;

    public TelegramBotLogger(ITelegramBotClient telegramBotClient, ChatId[] usersToSend, string loggerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loggerName);
        _provider = new TelegramBotLoggerProvider(usersToSend, telegramBotClient);
        _loggerName = loggerName;
        _ownsProvider = true;
    }

    internal TelegramBotLogger(TelegramBotLoggerProvider provider, string loggerName)
    {
        _provider = provider;
        _loggerName = loggerName;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _provider.Scopes.Push(state);

    public bool IsEnabled(LogLevel logLevel) => !_provider.IsDisposed &&
        logLevel is LogLevel.Warning or LogLevel.Error or LogLevel.Critical;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
            return;

        ArgumentNullException.ThrowIfNull(formatter);
        var timestamp = DateTimeOffset.UtcNow;
        try
        {
            var message = formatter(state, exception);
            if (string.IsNullOrEmpty(message) && exception is null)
                return;

            var secrets = new List<string>();
            var details = new StringBuilder();
            AppendState(details, state, secrets);
            _provider.Scopes.ForEachScope((scope, _) =>
            {
                details.AppendLine("Scope:");
                AppendState(details, scope, secrets);
            }, 0);

            var text = new StringBuilder()
                .AppendLine($"{timestamp:O} [{logLevel}] {_loggerName}")
                .AppendLine($"EventId: {eventId.Id} {eventId.Name}")
                .AppendLine(message);
            if (exception is not null)
                text.AppendLine(exception.ToString());
            text.Append(details);

            var snapshot = text.ToString();
            foreach (var secret in secrets.OrderByDescending(x => x.Length))
                snapshot = snapshot.Replace(secret, "[REDACTED]", StringComparison.Ordinal);

            // Keep queued records bounded. Values have already been copied and masked.
            _provider.Write(logLevel, Truncate(snapshot, 4000));
        }
        catch (Exception ex)
        {
            _provider.ReportFailure($"Cannot capture log entry ({ex.GetType().Name}).");
        }
    }

    private static void AppendState(StringBuilder text, object? state, List<string> secrets)
    {
        if (state is not IEnumerable<KeyValuePair<string, object?>> properties)
        {
            text.AppendLine(state?.ToString());
            return;
        }

        foreach (var (key, value) in properties)
        {
            if (key == "{OriginalFormat}")
                continue;
            var formatted = value?.ToString();
            var name = new string(key.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            if (new[] { "token", "secret", "password", "authorization", "apikey", "cookie", "connectionstring" }.Any(name.Contains))
            {
                if (!string.IsNullOrEmpty(formatted))
                    secrets.Add(formatted);
                formatted = "[REDACTED]";
            }
            text.AppendLine($"{key}: {formatted}");
        }
    }

    internal static string Truncate(string text, int limit)
    {
        if (text.Length <= limit)
            return text;
        const string suffix = "\n[truncated]";
        var length = limit - suffix.Length;
        if (char.IsHighSurrogate(text[length - 1]))
            length--;
        return text[..length] + suffix;
    }

    public void Dispose()
    {
        if (_ownsProvider)
            _provider.Dispose();
    }
}
