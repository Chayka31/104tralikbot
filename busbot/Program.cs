using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;


Environment.SetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER", "true");


var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// 1. Создаем веб-эндпоинт для Render и UptimeRobot
app.MapGet("/", () => "Бот 104 автобуса работает!");


app.MapMethods("/", new[] { "GET", "HEAD" }, () => "Бот 104 автобуса работает!");


// 2. Берем токен из переменной окружения Render (если ее нет — берет локальный)
string botToken = Environment.GetEnvironmentVariable("TELEGRAM_TOKEN")
                  ?? "8939448509:AAFx_7VP_mychJxv2Kka2rOy2u1WdtaPx8g";

// 3. Запускаем Telegram-бота в фоновом потоке
_ = Task.Run(async () =>
{
    var botClient = new TelegramBotClient(botToken);
    using var cts = new CancellationTokenSource();

    var receiverOptions = new ReceiverOptions
    {
        AllowedUpdates = Array.Empty<UpdateType>()
    };

    botClient.StartReceiving(
        HandleUpdateAsync,
        HandlePollingErrorAsync,
        receiverOptions,
        cts.Token
    );

    try
    {
        var me = await botClient.GetMe();
        Console.WriteLine($"Бот @{me.Username} успешно запущен!");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Ошибка запуска бота: {ex.Message}");
    }

    await Task.Delay(-1, cts.Token);
});

// 4. Запускаем веб-сервер
app.Run();

// =========================================================================
// ЛОГИКА ОБРАБОТКИ СООБЩЕНИЙ И РАСПИСАНИЯ (ТВОЙ КОД)
// =========================================================================

static async Task HandleUpdateAsync(ITelegramBotClient bot, Update update, CancellationToken ct)
{
    if (update.Message == null) return;
    if (string.IsNullOrEmpty(update.Message.Text)) return;

    var message = update.Message;
    string messageText = message.Text;
    long chatId = message.Chat.Id;

    if (messageText == "/start")
    {
        var keyboard = new ReplyKeyboardMarkup(new[]
        {
            new KeyboardButton[] { "Када домой", "Када в город" }
        })
        {
            ResizeKeyboard = true
        };

        await bot.SendMessage(
            chatId: chatId,
            text: "Привет! Выбери направление, чтобы узнать, когда приедет 104-й автобус:",
            replyMarkup: keyboard,
            cancellationToken: ct
        );
        return;
    }

    if (messageText == "Када домой")
    {
        string reply = GetNextBusesMessage(toHome: true);
        await bot.SendMessage(chatId, reply, parseMode: ParseMode.Markdown, cancellationToken: ct);
    }
    else if (messageText == "Када в город")
    {
        string reply = GetNextBusesMessage(toHome: false);
        await bot.SendMessage(chatId, reply, parseMode: ParseMode.Markdown, cancellationToken: ct);
    }
}

static Task HandlePollingErrorAsync(ITelegramBotClient bot, Exception exception, CancellationToken ct)
{
    Console.WriteLine($"Ошибка: {exception.Message}");
    return Task.CompletedTask;
}

static string GetNextBusesMessage(bool toHome)
{
    DateTime belgorodNow = DateTime.UtcNow.AddHours(3);
    TimeSpan currentTime = belgorodNow.TimeOfDay;

    bool isWeekendToday = belgorodNow.DayOfWeek == DayOfWeek.Saturday || belgorodNow.DayOfWeek == DayOfWeek.Sunday;

    var todaySchedule = GetSchedule(toHome, isWeekendToday);

    DateTime tomorrow = belgorodNow.AddDays(1);
    bool isWeekendTomorrow = tomorrow.DayOfWeek == DayOfWeek.Saturday || tomorrow.DayOfWeek == DayOfWeek.Sunday;
    var tomorrowSchedule = GetSchedule(toHome, isWeekendTomorrow);

    var resultList = new List<string>();

    var remainingToday = todaySchedule.Where(t => t > currentTime).ToList();

    foreach (var busTime in remainingToday.Take(2))
    {
        TimeSpan diff = busTime - currentTime;
        resultList.Add($"• **{busTime:hh\\:mm}** (через {FormatTimeSpan(diff)})");
    }

    if (resultList.Count < 2)
    {
        int needed = 2 - resultList.Count;
        foreach (var busTime in tomorrowSchedule.Take(needed))
        {
            TimeSpan diff = (TimeSpan.FromDays(1) - currentTime) + busTime;
            resultList.Add($"• **Завтра в {busTime:hh\\:mm}** (через {FormatTimeSpan(diff)})");
        }
    }

    string directionTitle = toHome
        ? "🏠 **Када домой** (Энергомаш ➔ ул. Мира)"
        : "🏙️ **Када в город** (ул. Мира ➔ Энергомаш)";

    string dayType = isWeekendToday ? "выходной день" : "будний день";

    return $"{directionTitle}\n" +
           $"Текущее время: **{belgorodNow:HH:mm}** ({dayType})\n\n" +
           $"🚌 **Ближайшие автобусы:**\n" +
           string.Join("\n", resultList);
}

static string FormatTimeSpan(TimeSpan ts)
{
    if (ts.Hours > 0)
        return $"{ts.Hours} ч {ts.Minutes} мин";
    return $"{ts.Minutes} мин";
}

static List<TimeSpan> GetSchedule(bool toHome, bool isWeekend)
{
    if (toHome)
    {
        return isWeekend
            ? ParseSchedule("06:45, 07:15, 08:25, 09:05, 10:35, 11:15, 12:55, 13:40, 15:20, 16:30, 17:10, 18:20, 19:00, 20:30, 21:10, 22:10")
            : ParseSchedule("06:45, 07:15, 07:50, 08:25, 09:05, 09:50, 10:35, 11:15, 12:00, 12:55, 13:40, 14:25, 15:20, 16:00, 16:30, 17:10, 17:45, 18:20, 19:00, 19:40, 20:30, 21:10, 22:10");
    }
    else
    {
        return isWeekend
            ? ParseSchedule("06:00, 06:25, 07:30, 08:10, 09:20, 10:00, 11:30, 12:10, 13:50, 14:35, 16:15, 17:25, 18:05, 19:15, 20:15, 21:25, 22:05")
            : ParseSchedule("06:00, 06:25, 06:50, 07:30, 08:10, 08:45, 09:20, 10:00, 10:45, 11:30, 12:10, 12:55, 13:50, 14:35, 15:10, 16:15, 16:55, 17:25, 18:05, 18:40, 19:15, 20:15, 21:25, 22:05");
    }
}

static List<TimeSpan> ParseSchedule(string scheduleStr)
{
    return scheduleStr.Split(',')
                      .Select(s => TimeSpan.Parse(s.Trim()))
                      .ToList();
}