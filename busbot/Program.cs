using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

Environment.SetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER", "true");
Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE", "false");

var builder = WebApplication.CreateBuilder(args);

// Render передает порт через переменную окружения PORT (обычно 10000).
// ASP.NET Core сам её не читает, поэтому привязываемся явно.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

builder.Services.AddSingleton<BotStatus>();
builder.Services.AddHostedService<TelegramBotWorker>();

var app = builder.Build();

// Веб-эндпоинты для Render и сервисов пинга (UptimeRobot, cron-job и т.д.).
// Один маршрут на "/" с поддержкой и GET, и HEAD — без дубликата MapGet, который вызывал 500 AmbiguousMatchException.
app.MapMethods("/", new[] { "GET", "HEAD" }, (BotStatus status) =>
{
    var message = status.HasToken
        ? "Бот 104 и 223 автобусов работает!"
        : "Веб-сервер работает, но не задана переменная окружения TELEGRAM_TOKEN.";

    return Results.Text(message, "text/plain; charset=utf-8");
});

app.MapMethods("/health", new[] { "GET", "HEAD" }, (BotStatus status) =>
    Results.Ok(new
    {
        status = "ok",
        hasToken = status.HasToken,
        botRunning = status.IsRunning,
        botUsername = status.BotUsername,
        lastError = status.LastError
    }));

app.Run();

// =========================================================================
// СОСТОЯНИЕ И ФОНОВЫЙ СЕРВИС TELEGRAM-БОТА
// =========================================================================

sealed class BotStatus
{
    public bool HasToken { get; set; }
    public bool IsRunning { get; set; }
    public string? BotUsername { get; set; }
    public string? LastError { get; set; }
}

sealed class TelegramBotWorker(
    IConfiguration configuration,
    BotStatus status,
    ILogger<TelegramBotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var botToken = Environment.GetEnvironmentVariable("TELEGRAM_TOKEN")
                       ?? configuration["TELEGRAM_TOKEN"]
                       ?? "8939448509:AAFx_7VP_mychJxv2Kka2rOy2u1WdtaPx8g";

        if (string.IsNullOrWhiteSpace(botToken))
        {
            status.HasToken = false;
            status.IsRunning = false;
            status.LastError = "Не задана переменная окружения TELEGRAM_TOKEN.";
            logger.LogError(
                "Переменная окружения TELEGRAM_TOKEN не задана! " +
                "Добавьте TELEGRAM_TOKEN в настройках Environment на Render (или локально) и перезапустите сервис.");
            return;
        }

        status.HasToken = true;

        var botClient = new TelegramBotClient(botToken);
        var receiverOptions = new ReceiverOptions
        {
            AllowedUpdates = [UpdateType.Message],
            DropPendingUpdates = true
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // На случай, если на боте раньше висел webhook — снимаем его перед long polling.
                await botClient.DeleteWebhook(dropPendingUpdates: false, cancellationToken: stoppingToken);

                var me = await botClient.GetMe(stoppingToken);
                status.BotUsername = me.Username;
                status.IsRunning = true;
                status.LastError = null;
                logger.LogInformation("Бот @{Username} успешно запущен!", me.Username);

                // ReceiveAsync работает до остановки приложения (SIGTERM от Render) или критической ошибки.
                await botClient.ReceiveAsync(
                    HandleUpdateAsync,
                    HandlePollingErrorAsync,
                    receiverOptions,
                    stoppingToken
                );
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                logger.LogInformation("Остановка Telegram-бота по сигналу завершения приложения.");
                break;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode == 401)
            {
                status.IsRunning = false;
                status.LastError = "401 Unauthorized: токен бота недействителен или отозван.";
                logger.LogError(ex,
                    "Ошибка авторизации Telegram (401). Токен недействителен или отозван в @BotFather. " +
                    "Обновите TELEGRAM_TOKEN в настройках Render.");
                return;
            }
            catch (Exception ex)
            {
                status.IsRunning = false;
                status.LastError = "Ошибка работы polling (подробности в логах Render).";
                logger.LogError(ex, "Сбой работы Telegram-бота. Повторный запуск через 5 секунд...");

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        status.IsRunning = false;
    }

    private static ReplyKeyboardMarkup CreateMainKeyboard() =>
        new(new[]
        {
            new KeyboardButton[] { "Када домой 104", "Када в город 104" },
            new KeyboardButton[] { "Када домой 223", "Када в город 223" }
        })
        {
            ResizeKeyboard = true
        };

    private async Task HandleUpdateAsync(ITelegramBotClient bot, Update update, CancellationToken ct)
    {
        if (update.Message is not { Text: { Length: > 0 } messageText } message)
            return;

        long chatId = message.Chat.Id;
        string normalizedText = messageText.Trim();

        if (normalizedText.StartsWith("/start", StringComparison.OrdinalIgnoreCase))
        {
            await bot.SendMessage(
                chatId: chatId,
                text: "Привет! Выбери маршрут и направление, чтобы узнать, когда приедет 104-й или 223-й автобус:",
                replyMarkup: CreateMainKeyboard(),
                cancellationToken: ct
            );
            return;
        }

        if (normalizedText.Equals("Када домой 104", StringComparison.OrdinalIgnoreCase))
        {
            string reply = BusSchedule.GetNextBusesMessage(BusRoute.Bus104, toHome: true);
            await bot.SendMessage(chatId, reply, parseMode: ParseMode.Html, cancellationToken: ct);
        }
        else if (normalizedText.Equals("Када в город 104", StringComparison.OrdinalIgnoreCase))
        {
            string reply = BusSchedule.GetNextBusesMessage(BusRoute.Bus104, toHome: false);
            await bot.SendMessage(chatId, reply, parseMode: ParseMode.Html, cancellationToken: ct);
        }
        else if (normalizedText.Equals("Када домой 223", StringComparison.OrdinalIgnoreCase))
        {
            string reply = BusSchedule.GetNextBusesMessage(BusRoute.Bus223, toHome: true);
            await bot.SendMessage(chatId, reply, parseMode: ParseMode.Html, cancellationToken: ct);
        }
        else if (normalizedText.Equals("Када в город 223", StringComparison.OrdinalIgnoreCase))
        {
            string reply = BusSchedule.GetNextBusesMessage(BusRoute.Bus223, toHome: false);
            await bot.SendMessage(chatId, reply, parseMode: ParseMode.Html, cancellationToken: ct);
        }
        // Поддержка старых кнопок у пользователей, которые ещё не нажимали /start заново
        else if (normalizedText.Equals("Када домой", StringComparison.OrdinalIgnoreCase))
        {
            string reply = BusSchedule.GetNextBusesMessage(BusRoute.Bus104, toHome: true);
            await bot.SendMessage(chatId, reply, parseMode: ParseMode.Html, replyMarkup: CreateMainKeyboard(), cancellationToken: ct);
        }
        else if (normalizedText.Equals("Када в город", StringComparison.OrdinalIgnoreCase))
        {
            string reply = BusSchedule.GetNextBusesMessage(BusRoute.Bus104, toHome: false);
            await bot.SendMessage(chatId, reply, parseMode: ParseMode.Html, replyMarkup: CreateMainKeyboard(), cancellationToken: ct);
        }
    }

    private Task HandlePollingErrorAsync(ITelegramBotClient bot, Exception exception, CancellationToken ct)
    {
        if (exception is ApiRequestException apiEx)
        {
            if (apiEx.ErrorCode == 409)
            {
                status.LastError = "409 Conflict: запущен второй экземпляр бота с тем же токеном.";
                logger.LogWarning(
                    "Telegram 409 Conflict: другой экземпляр бота уже опрашивает getUpdates (часто бывает кратковременно при деплое Render).");
            }
            else
            {
                status.LastError = $"Ошибка Telegram API ({apiEx.ErrorCode}).";
                logger.LogError(apiEx, "Ошибка Telegram API [{Code}]: {Message}", apiEx.ErrorCode, apiEx.Message);
            }
        }
        else
        {
            status.LastError = "Ошибка polling (подробности в логах Render).";
            logger.LogError(exception, "Ошибка polling: {Message}", exception.Message);
        }

        return Task.CompletedTask;
    }
}

// =========================================================================
// ЛОГИКА РАСПИСАНИЯ АВТОБУСОВ 104 И 223
// =========================================================================

enum BusRoute
{
    Bus104,
    Bus223
}

static class BusSchedule
{
    private const int UpcomingBusesCount = 5;

    public static string GetNextBusesMessage(BusRoute route, bool toHome)
    {
        DateTime belgorodNow = DateTime.UtcNow.AddHours(3);
        TimeSpan currentTime = belgorodNow.TimeOfDay;

        bool isWeekendToday = belgorodNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        var todaySchedule = GetSchedule(route, toHome, isWeekendToday);

        DateTime tomorrow = belgorodNow.AddDays(1);
        bool isWeekendTomorrow = tomorrow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        var tomorrowSchedule = GetSchedule(route, toHome, isWeekendTomorrow);

        var resultList = new List<string>();
        var remainingToday = todaySchedule.Where(t => t > currentTime).ToList();

        foreach (var busTime in remainingToday.Take(UpcomingBusesCount))
        {
            TimeSpan diff = busTime - currentTime;
            resultList.Add($"• <b>{busTime:hh\\:mm}</b> (через {FormatTimeSpan(diff)})");
        }

        if (resultList.Count < UpcomingBusesCount)
        {
            int needed = UpcomingBusesCount - resultList.Count;
            foreach (var busTime in tomorrowSchedule.Take(needed))
            {
                TimeSpan diff = (TimeSpan.FromDays(1) - currentTime) + busTime;
                resultList.Add($"• <b>Завтра в {busTime:hh\\:mm}</b> (через {FormatTimeSpan(diff)})");
            }
        }

        string directionTitle = (route, toHome) switch
        {
            (BusRoute.Bus104, true)  => "🏠 <b>Када домой 104</b> (Энергомаш ➔ Новосадовое, ул. Мира)",
            (BusRoute.Bus104, false) => "🏙️ <b>Када в город 104</b> (Новосадовое, ул. Мира ➔ Энергомаш)",
            (BusRoute.Bus223, true)  => "🏠 <b>Када домой 223</b> (Рынок «Салют» ➔ Пушкарное 78)",
            (BusRoute.Bus223, false) => "🏙️ <b>Када в город 223</b> (Пушкарное 78 ➔ Рынок «Салют»)",
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };

        string dayType = isWeekendToday ? "выходной день" : "будний день";

        return $"{directionTitle}\n" +
               $"Текущее время: <b>{belgorodNow:HH:mm}</b> ({dayType})\n\n" +
               $"🚌 <b>Ближайшие {UpcomingBusesCount} автобусов:</b>\n" +
               string.Join("\n", resultList);
    }

    private static string FormatTimeSpan(TimeSpan ts)
    {
        if (ts.TotalMinutes < 1)
            return "меньше минуты";
        if (ts.Hours > 0)
            return $"{ts.Hours} ч {ts.Minutes} мин";
        return $"{ts.Minutes} мин";
    }

    private static List<TimeSpan> GetSchedule(BusRoute route, bool toHome, bool isWeekend)
    {
        return (route, toHome, isWeekend) switch
        {
            // 104: Энергомаш -> Новосадовое (ул. Мира)
            (BusRoute.Bus104, true, true) =>
                ParseSchedule("06:45, 07:15, 08:25, 09:05, 10:35, 11:15, 12:55, 13:40, 15:20, 16:30, 17:10, 18:20, 19:00, 20:30, 21:10, 22:10"),
            (BusRoute.Bus104, true, false) =>
                ParseSchedule("06:45, 07:15, 07:50, 08:25, 09:05, 09:50, 10:35, 11:15, 12:00, 12:55, 13:40, 14:25, 15:20, 16:00, 16:30, 17:10, 17:45, 18:20, 19:00, 19:40, 20:30, 21:10, 22:10"),

            // 104: Новосадовое (ул. Мира) -> Энергомаш
            (BusRoute.Bus104, false, true) =>
                ParseSchedule("06:00, 06:25, 07:30, 08:10, 09:20, 10:00, 11:30, 12:10, 13:50, 14:35, 16:15, 17:25, 18:05, 19:15, 20:15, 21:25, 22:05"),
            (BusRoute.Bus104, false, false) =>
                ParseSchedule("06:00, 06:25, 06:50, 07:30, 08:10, 08:45, 09:20, 10:00, 10:45, 11:30, 12:10, 12:55, 13:50, 14:35, 15:10, 16:15, 16:55, 17:25, 18:05, 18:40, 19:15, 20:15, 21:25, 22:05"),

            // 223: Рынок «Салют» -> Пушкарное 78 (домой)
            (BusRoute.Bus223, true, true) =>
                ParseSchedule("08:20, 10:35, 12:45, 15:35, 18:05, 20:20, 22:30"),
            (BusRoute.Bus223, true, false) =>
                ParseSchedule("07:00, 08:20, 09:20, 10:35, 11:35, 12:45, 14:20, 15:35, 17:00, 18:05, 19:05, 20:20, 22:30"),

            // 223: Пушкарное 78 -> Рынок «Салют» (в город)
            (BusRoute.Bus223, false, true) =>
                ParseSchedule("07:10, 09:15, 11:30, 13:40, 16:30, 19:00, 21:10"),
            (BusRoute.Bus223, false, false) =>
                ParseSchedule("06:05, 07:10, 07:55, 09:15, 10:15, 11:30, 12:30, 13:40, 15:15, 16:30, 17:55, 19:00, 20:00, 21:10"),

            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };
    }

    private static List<TimeSpan> ParseSchedule(string scheduleStr)
    {
        return scheduleStr.Split(',')
                          .Select(s => TimeSpan.Parse(s.Trim()))
                          .ToList();
    }
}
