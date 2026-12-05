# Контекст приложения Wordiny

Wordiny представляет собой Telegram-бота для сохранения фраз и их переводов с настройками повторения. Это карта текущей реализации для разработчиков и ИИ-агентов. Правила работы с репозиторием находятся в [AGENTS.md](../AGENTS.md). Перед изменениями нужно сверять затрагиваемый раздел с кодом; при расхождении источником истины о поведении служит код.

## Реализованные сценарии

- Новый пользователь отправляет `/start`, выбирает часовой пояс через Telegram Mini App, затем частоту повторений.
- Пользователь отправляет фразу, затем её перевод. Можно отменить ввод перевода с удалением последней добавленной фразы.
- При повторном `/start` отключённый пользователь включается снова.
- При невозможности доставки из-за блокировки бота пользователь отключается, при деактивации аккаунта удаляется.

Частота повторений и состояние запоминания хранятся в БД, но планировщика напоминаний и сценария повторения фраз в текущем коде нет. `CallbackQueryHandler` пока отвечает сообщением о неизвестном типе callback.

## Решение и проекты

Все проекты решения [Wordiny.sln](Wordiny.sln) используют .NET 10, nullable reference types и implicit usings.

| Проект | Назначение | Зависимости от проектов |
| --- | --- | --- |
| [Wordiny.Api](Wordiny.Api/Wordiny.Api.csproj) | ASP.NET Core Minimal API, webhook Telegram, обработчики диалога, прикладные сервисы, статическая Mini App | Wordiny.DataAccess, TelegramBotLogger |
| [Wordiny.DataAccess](Wordiny.DataAccess/Wordiny.DataAccess.csproj) | EF Core: контекст БД, сущности и конфигурации отображения на PostgreSQL через Npgsql | Нет |
| [TelegramBotLogger](TelegramBotLogger/TelegramBotLogger.csproj) | Провайдер Microsoft.Extensions.Logging для отправки предупреждений и ошибок через отдельного Telegram-бота | Нет |
| [Wordiny.Api.Tests](Wordiny.Api.Tests/Wordiny.Api.Tests.csproj) | xUnit и NSubstitute; проверки настройки часового пояса, клавиатуры и обработки WebAppData. Рядом находятся тесты JavaScript для Node.js | Wordiny.Api |

Приложение запускается одним экземпляром. Обработчики и прикладные сервисы регистрируются как scoped; Telegram-клиенты и провайдер логирования как singleton. Отдельных проектов доменного слоя, фонового планировщика или клиентского приложения нет.

## Входящий update и границы ответственности

1. [Program.cs](Wordiny.Api/Program.cs) собирает DI, логирование, PostgreSQL, статические файлы и endpoint `POST /update`. Перед передачей update обработчику проверяет заголовок `X-Telegram-Bot-Api-Secret-Token` по настройке `WordinyBotConfig:SecretToken`; неверный секрет даёт HTTP 401.
2. [ConfigureWebhookService](Wordiny.Api/Services/ConfigureWebhookService.cs) регистрирует webhook при старте приложения для `Message` и `CallbackQuery`, удаляет его при остановке. Запуск приложения меняет внешний webhook.
3. [UpdateHandler](Wordiny.Api/Services/Handlers/UpdateHandler.cs) открывает транзакцию БД и направляет сообщение в `MessageHandler`, callback в `CallbackQueryHandler`. Допустимы текст и `WebAppData`; данные Mini App принимаются только из личного чата. Telegram-типы преобразуются во внутренние модели из `Wordiny.Api/Models`.
4. [MessageHandler](Wordiny.Api/Services/Handlers/MessageHandler.cs) обрабатывает команды и ввод в зависимости от сохранённого `UserInputState`. [UserService](Wordiny.Api/Services/UserService.cs) работает с пользователем и настройками, [PhraseService](Wordiny.Api/Services/PhraseService.cs) с фразами. Сервисы сами вызывают `SaveChangesAsync`, оставаясь внутри транзакции update.
5. [TelegramApiService](Wordiny.Api/Services/TelegramApiService.cs) отправляет ответы через `Telegram.Bot.SendHtml`, добавляет inline-кнопки и преобразует ошибки доставки в исключения приложения. Тексты и разметка клавиатур находятся в [BotMessages.resx](Wordiny.Api/Resources/BotMessages.resx), команды и действия в `Wordiny.Api/Helpers`. `BotMessages.Designer.cs` генерируется из ресурса.

При успехе `UpdateHandler` вызывает `CacheService.Flush()` перед коммитом транзакции. При ошибках очищает буфер кэша и откатывает транзакцию. Ошибки БД (`DbException`) и отправки (`TelegramSendMessageException`) возвращают `RetryNeeded`, который endpoint преобразует в HTTP 500 для повторной доставки. Обычная ошибка возвращает `Error` и HTTP 200; `Success` тоже даёт HTTP 200. Необработанные исключения endpoint перехватывает [ExceptionFilter](Wordiny.Api/Filters/ExceptionFilter.cs) с HTTP 500.

`UserUndeliverableException` обрабатывается отдельно: после отката и очистки EF ChangeTracker пользователь отключается или удаляется с `CancellationToken.None`, результат считается успешным. Отправка Telegram-сообщения является внешним действием и не откатывается вместе с БД; транзакция не гарантирует однократную доставку ответа.

[CacheService](Wordiny.Api/Services/CacheService.cs) содержит буфер текущего scope поверх общего `IMemoryCache`. `Clear()` очищает только буфер. Это локальный кэш процесса, распределённого кэша нет.

## Состояния диалога

Состояние хранится в `User.InputState`, а не в памяти обработчика:

```text
/start для нового пользователя
  -> SetTimeZone
  -> SetFrequence
  -> AwaitingPhraseAdding
  -> AwaitingPhraseTranslation
  -> AwaitingPhraseAdding
```

Имя `SetFrequence` соответствует существующему enum. Ввод перевода завершает добавление фразы, отмена удаляет последнюю фразу. Часовой пояс принимается через `WebAppData` только на шаге `SetTimeZone`, проверяется как поддерживаемый IANA-идентификатор (также допускается `UTC`) длиной до 64 символов.

## Хранение данных

[WordinyDbContext](Wordiny.DataAccess/WordinyDbContext.cs) применяет конфигурации из сборки `Wordiny.DataAccess`. Таблицы отображаются в схему `public`, названия колонок заданы явно в `Configs`.

| Сущность / таблица | Основные данные и связи |
| --- | --- |
| `User` / `users` | Telegram user ID как первичный ключ, признак отключения, состояние диалога, даты создания и обновления |
| `UserSettings` / `user_settings` | Связь 1:1 с пользователем по `UserId`, часовой пояс, частота повторений, дата обновления |
| `Phrase` / `phrases` | Связь N:1 с пользователем, исходный текст и перевод до 200 символов каждый, состояние запоминания, даты добавления и обновления |

При удалении пользователя настройки и фразы удаляются каскадно. Модель использует `DateTimeOffset` с UTC. `MemoryState`: `NoShowed`, `Learning`, `Repeating`, `Learned`; добавление перевода устанавливает `Learning`. Частота задаётся enum `RepeatFrequencyInDay`: `None`, `Two`, `Three`, `Four`, `Five`.

Конструктор контекста вызывает `Database.EnsureCreated()`: даже создание контекста может изменить выбранную БД. Миграций EF в текущем дереве нет. Рабочий провайдер PostgreSQL; SQLite используется в тестах с изолированной БД в памяти, а не как рабочее хранилище. Правила доступа к текущей БД и запрет чтения `.secrets/` см. в AGENTS.md.

## Mini App часового пояса

Статические HTML, CSS и JavaScript находятся в [wwwroot/timezone](Wordiny.Api/wwwroot/timezone/index.html) и отдаются тем же приложением через `UseStaticFiles()`. Страница определяет часовой пояс устройства, показывает местные дату и время и после подтверждения вызывает `Telegram.WebApp.sendData`.

Страница открывается кнопкой обычной reply-клавиатуры бота. Отдельного API записи настроек нет: данные возвращаются в webhook, пользователь определяется по `Message.From`, а содержимое проверяется как недоверенный ввод. Нужен публичный HTTPS-адрес `/timezone/index.html` и доступ к статике через прокси. Подробности и ограничения описаны в [Wordiny.Api/README.md](Wordiny.Api/README.md).

## Конфигурация и логирование

Основная конфигурация собирается стандартными средствами ASP.NET Core из `appsettings*.json`, переменных окружения и локальных user-secrets в Development. В документацию нужно включать только имена параметров, без значений секретов.

| Ключ | Назначение |
| --- | --- |
| `ConnectionStrings:WordinyDb` | Подключение к PostgreSQL, обязательно |
| `WordinyBotConfig:BotToken` | Токен основного бота |
| `WordinyBotConfig:BotWebHookUrl` | Публичный адрес webhook `/update` |
| `WordinyBotConfig:SecretToken` | Секрет проверки входящих updates |
| `WordinyBotConfig:TimeZoneMiniAppUrl` | Абсолютный HTTPS-адрес Mini App, проверяется при старте |
| `WordinyLoggerBotConfig:BotToken` | Токен отдельного бота логирования |
| `WordinyLoggerBotConfig:UsersGettingLogs` | Массив ID получателей логов, обязателен для создания провайдера |

В DI Telegram-клиенты различаются ключами `Wordiny` и `WordinyLogger`. Для клиента логирования отключены HTTP-логгеры и встроенные повторы Telegram-клиента.

[TelegramBotLoggerProvider](TelegramBotLogger/TelegramBotLoggerProvider.cs) отправляет Warning, Error и Critical из ограниченной очереди в фоне, с задержками и обработкой повторов. При переполнении новые записи пропускаются. Ошибки самого провайдера пишутся в stderr, чтобы избежать рекурсии. [TelegramBotLogger](TelegramBotLogger/TelegramBotLogger.cs) добавляет категорию, scope и структурированные свойства, маскирует свойства с именами секретов и ограничивает размер записи. Такая маскировка не заменяет запрет передавать секреты в произвольный текст логов.

## Сборка и проверки

Из каталога `src`:

```sh
dotnet build Wordiny.sln --no-restore
dotnet test Wordiny.sln --no-restore
node --test Wordiny.Api.Tests/timezone-page.test.cjs
```

Если зависимости ещё не восстановлены, сначала выполнить `dotnet restore Wordiny.sln`. .NET-тесты используют подмены сервисов и SQLite в памяти; JavaScript-тесты запускаются встроенным test runner Node.js без npm-зависимостей. Эти проверки не требуют запуска основного приложения, рабочей БД и настоящих Telegram-сообщений.

Для контейнерной сборки есть [Wordiny.Api/Dockerfile](Wordiny.Api/Dockerfile), контекст сборки `src`, образы SDK и ASP.NET .NET 10. Живой запуск может затронуть БД и webhook; правила проверки отдельным тестовым ботом находятся в AGENTS.md.

## Как поддерживать контекст

Обновляйте затронутые разделы вместе с изменениями проектов и зависимостей между ними, обработчиков и сценариев, модели данных, интеграций, конфигурации, запуска и проверок. Сохраняйте ссылки на исходники и различайте реализованное поведение и планы. Исправление внутренней детали, не меняющее описанное здесь поведение, не требует формального обновления файла. Не превращайте его в журнал изменений и не добавляйте секреты.
