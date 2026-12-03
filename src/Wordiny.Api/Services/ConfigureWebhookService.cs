using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;
using Wordiny.Api.Config;

namespace Wordiny.Api.Services;

public class ConfigureWebhookService : IHostedLifecycleService
{
    private readonly WordinyBotConfig _botConfig;
    private readonly ITelegramBotClient _telegramBotClient;
    private readonly IHostApplicationLifetime _hostApplicationLifetime;
    private readonly ILogger<ConfigureWebhookService> _logger;

    public ConfigureWebhookService(
        IOptions<WordinyBotConfig> botConfig,
        [FromKeyedServices("Wordiny")] ITelegramBotClient telegramBotСlient,
        IHostApplicationLifetime hostApplicationLifetime,
        ILogger<ConfigureWebhookService> logger)
    {
        _botConfig = botConfig.Value;
        _telegramBotClient = telegramBotСlient;
        _hostApplicationLifetime = hostApplicationLifetime;
        _logger = logger;
    }

    public Task StartingAsync(CancellationToken token) => Task.CompletedTask;

    public Task StartAsync(CancellationToken token = default) => Task.CompletedTask;

    public async Task StartedAsync(CancellationToken token)
    {
        _logger.LogInformation("Web hook url: {webHookUrl}", _botConfig.BotWebHookUrl);

        // The HTTP server has started; the host awaits this task and observes failures.
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            token, _hostApplicationLifetime.ApplicationStopping);
        await _telegramBotClient.SetWebhook(
            url: _botConfig.BotWebHookUrl,
            allowedUpdates: [UpdateType.Message, UpdateType.CallbackQuery],
            secretToken: _botConfig.SecretToken,
            cancellationToken: cancellation.Token);

        _logger.LogInformation("Web hook set");
    }

    public Task StoppingAsync(CancellationToken token) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken token) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken token = default)
    {
        await _telegramBotClient.DeleteWebhook(cancellationToken: token);
        _logger.LogInformation($"Web hook deleted");
    }
}
