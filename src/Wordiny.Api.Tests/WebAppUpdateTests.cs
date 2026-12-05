using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Wordiny.Api.Config;
using Wordiny.Api.Resources;
using Wordiny.Api.Services;
using Wordiny.Api.Services.Handlers;
using Wordiny.DataAccess;
using Wordiny.DataAccess.Models;

namespace Wordiny.Api.Tests;

public class WebAppUpdateTests
{
    [Fact]
    public async Task Web_app_update_persists_iana_zone_and_repeated_delivery_does_not_change_state()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new WordinyDbContext(new DbContextOptionsBuilder<WordinyDbContext>().UseSqlite(connection).Options);
        db.Users.Add(new Wordiny.DataAccess.Models.User(123) { InputState = UserInputState.SetTimeZone });
        await db.SaveChangesAsync();
        var users = new UserService(db, NullLogger<UserService>.Instance);
        var telegram = Substitute.For<ITelegramApiService>();
        var messages = new MessageHandler(NullLogger<MessageHandler>.Instance, users, telegram,
            Substitute.For<IPhraseService>(), Options.Create(new WordinyBotConfig
            {
                TimeZoneMiniAppUrl = "https://example.com/timezone/index.html"
            }));
        var handler = new UpdateHandler(NullLogger<UpdateHandler>.Instance, messages,
            Substitute.For<ICallbackQueryHandler>(), db, users, telegram, Substitute.For<ICacheService>());
        var update = new Update
        {
            Message = new Telegram.Bot.Types.Message
            {
                From = new Telegram.Bot.Types.User { Id = 123, FirstName = "Test" },
                Chat = new Chat { Id = 123, Type = ChatType.Private },
                WebAppData = new WebAppData { Data = "Europe/Berlin", ButtonText = "Настроить местное время" }
            }
        };

        Assert.Equal(UpdateHandleResult.Success, await handler.HandleAsync(update));
        db.ChangeTracker.Clear();
        Assert.Equal("Europe/Berlin", (await db.UserSettings.SingleAsync()).TimeZone);
        Assert.Equal(UserInputState.SetFrequence, (await db.Users.SingleAsync()).InputState);

        Assert.Equal(UpdateHandleResult.Success, await handler.HandleAsync(update));
        await telegram.Received(1).SendMessageAsync(123, BotMessages.SetupFrequency);
    }

    [Theory]
    [InlineData(ChatType.Private, false)]
    [InlineData(ChatType.Group, true)]
    public async Task Location_and_web_app_data_outside_private_chat_are_not_forwarded(ChatType chatType, bool webApp)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new WordinyDbContext(new DbContextOptionsBuilder<WordinyDbContext>().UseSqlite(connection).Options);
        var messages = Substitute.For<IMessageHandler>();
        var handler = new UpdateHandler(NullLogger<UpdateHandler>.Instance, messages,
            Substitute.For<ICallbackQueryHandler>(), db, Substitute.For<IUserService>(),
            Substitute.For<ITelegramApiService>(), Substitute.For<ICacheService>());
        var update = new Update
        {
            Message = new Telegram.Bot.Types.Message
            {
                From = new Telegram.Bot.Types.User { Id = 123, FirstName = "Test" },
                Chat = new Chat { Id = 123, Type = chatType },
                Location = webApp ? null : new Telegram.Bot.Types.Location { Latitude = 53.9, Longitude = 27.56 },
                WebAppData = webApp ? new WebAppData { Data = "Europe/Minsk", ButtonText = "Настройка" } : null
            }
        };

        Assert.Equal(UpdateHandleResult.Success, await handler.HandleAsync(update));
        Assert.Empty(messages.ReceivedCalls());
    }
}
