using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Wordiny.Api.Services;
using Wordiny.Api.Services.Handlers;
using Wordiny.DataAccess;
using BotCallback = Wordiny.Api.Models.CallbackQuery;

namespace Wordiny.Api.Tests;

public class CallbackAcknowledgementTests
{
    [Theory]
    [InlineData("SpecityCity:UTC", true)]
    [InlineData("unknown", true)]
    [InlineData("", true)]
    [InlineData("unknown", false)]
    public async Task Every_callback_is_acknowledged_before_business_handler(string data, bool hasMessage)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new WordinyDbContext(new DbContextOptionsBuilder<WordinyDbContext>().UseSqlite(connection).Options);
        var telegram = Substitute.For<ITelegramApiService>();
        var callbacks = Substitute.For<ICallbackQueryHandler>();
        var acknowledged = false;
        telegram.AnswerCallbackQueryAsync("query-123", default).Returns(_ => { acknowledged = true; return Task.CompletedTask; });
        callbacks.HandleAsync(Arg.Any<BotCallback>(), default).Returns(_ =>
        {
            Assert.True(acknowledged);
            return Task.CompletedTask;
        });
        var handler = Create(db, telegram, callbacks);
        var update = CreateUpdate(data, hasMessage);

        Assert.Equal(UpdateHandleResult.Success, await handler.HandleAsync(update));

        await telegram.Received(1).AnswerCallbackQueryAsync("query-123", default);
        if (!string.IsNullOrEmpty(data) && hasMessage)
            await callbacks.Received(1).HandleAsync(Arg.Any<BotCallback>(), default);
        else
            await callbacks.DidNotReceive().HandleAsync(Arg.Any<BotCallback>(), default);
    }

    [Fact]
    public async Task Expired_acknowledgement_does_not_discard_valid_action()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new WordinyDbContext(new DbContextOptionsBuilder<WordinyDbContext>().UseSqlite(connection).Options);
        var telegram = Substitute.For<ITelegramApiService>();
        telegram.AnswerCallbackQueryAsync("query-123", default)
            .Returns(Task.FromException(new ApiRequestException("query is too old", 400)));
        var callbacks = Substitute.For<ICallbackQueryHandler>();

        Assert.Equal(UpdateHandleResult.Success, await Create(db, telegram, callbacks).HandleAsync(CreateUpdate("unknown", true)));

        await callbacks.Received(1).HandleAsync(Arg.Any<BotCallback>(), default);
    }

    [Fact]
    public async Task Api_service_passes_callback_id_and_cancellation_to_sdk()
    {
        var client = Substitute.For<ITelegramBotClient>();
        using var cancellation = new CancellationTokenSource();

        await new TelegramApiService(client).AnswerCallbackQueryAsync("query-123", cancellation.Token);

        await client.Received(1).SendRequest(Arg.Is<IRequest<bool>>(x => x is AnswerCallbackQueryRequest
            && ((AnswerCallbackQueryRequest)x).CallbackQueryId == "query-123"), cancellation.Token);
    }

    private static UpdateHandler Create(WordinyDbContext db, ITelegramApiService telegram, ICallbackQueryHandler callbacks) =>
        new(NullLogger<UpdateHandler>.Instance, Substitute.For<IMessageHandler>(), callbacks, db,
            Substitute.For<IUserService>(), telegram, Substitute.For<ICacheService>());

    private static Update CreateUpdate(string data, bool hasMessage) => new()
    {
        CallbackQuery = new Telegram.Bot.Types.CallbackQuery
        {
            Id = "query-123", From = new User { Id = 123, FirstName = "Test" }, Data = data,
            Message = hasMessage ? new Message { Id = 77, Chat = new Chat { Id = 123, Type = ChatType.Private } } : null
        }
    };
}
