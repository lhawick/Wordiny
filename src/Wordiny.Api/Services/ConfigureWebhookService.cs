using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;
using Wordiny.Api.Config;

namespace Wordiny.Api.Services;

public class ConfigureWebhookService : IHostedService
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

    public async Task StartAsync(CancellationToken token = default)
    {
        _logger.LogInformation("Web hook url: {webHookUrl}", _botConfig.BotWebHookUrl);
        
        _hostApplicationLifetime.ApplicationStarted.Register(async () =>
        {
            await _telegramBotClient.SetWebhook(
                url: _botConfig.BotWebHookUrl,
                allowedUpdates: [UpdateType.Message, UpdateType.CallbackQuery],
                secretToken: _botConfig.SecretToken,
                cancellationToken: token);
        });

        _logger.LogInformation($"Web hook set");
    }

    public Task StopAsync(CancellationToken token = default)
    {
        // Webhook registration belongs to the bot, not to this process.
        // Removing it is an explicit administrative action, not part of shutdown.
        return Task.CompletedTask;
    }
}
