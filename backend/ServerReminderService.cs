using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;

public static class ServerReminder
{
    private static readonly TimeZoneInfo Kyiv = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");

    public static DateOnly? DueMonth(DateTimeOffset utcNow)
    {
        var local = TimeZoneInfo.ConvertTime(utcNow, Kyiv);
        return local.Day == 15 && local.Hour >= 10 ? new DateOnly(local.Year, local.Month, 1) : null;
    }

    public static string? CardNumber(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var digits = new string(input.Where(c => c is >= '0' and <= '9').ToArray());
        return digits.Length is >= 13 and <= 19 && input.All(c => c is >= '0' and <= '9' || c is ' ' or '-') ? digits : null;
    }

    public static string? PaymentUrl(string? card)
    {
        if (card is null) return null;
        var form = JsonSerializer.Serialize(new { form = new { receiver = new { source = "manual", number = card }, amount = "250", currency = "UAH" } });
        return "https://next.privat24.ua/money-transfer/form/" + Uri.EscapeDataString(form);
    }

    public static string? PaymentAppUrl(string? value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment) ||
            !new[] { "privat24.ua", "www.privat24.ua", "next.privat24.ua" }.Contains(uri.Host, StringComparer.OrdinalIgnoreCase) ||
            !Regex.IsMatch(uri.AbsolutePath, @"^/send/[a-zA-Z0-9_-]+/?$")) return null;
        // The app's universal link is registered on www.privat24.ua, not next.privat24.ua.
        return new UriBuilder(uri) { Host = "www.privat24.ua" }.Uri.AbsoluteUri;
    }

    public static bool CanPreview(long? administratorId, long? senderId, long chatId, string? chatType) =>
        administratorId is > 0 && senderId == administratorId && chatId == administratorId && chatType == "private";

    public static object Message(long chatId, string? card, bool preview = false, string? appUrl = null)
    {
        var text = (preview ? "🧪 Пример напоминания\n\n" : "") + "🌷 Напоминание: сегодня нужно оплатить сервер Maison Flowers.\n\nСумма: 250 ₴";
        var buttons = new List<object[]>();
        if (card is not null)
        {
            text += $"\nКарта получателя: {card}";
            var appLink = PaymentAppUrl(appUrl);
            if (appLink is not null)
            {
                text += "\nВ приложении может понадобиться ввести сумму вручную. Перед оплатой проверьте получателя.";
                buttons.Add([new { text = "Открыть в Приват24", url = appLink }]);
            }
            buttons.Add([new { text = appLink is null ? "Оплатить 250 ₴" : "Оплатить 250 ₴ на сайте", url = PaymentUrl(card) }]);
            buttons.Add([new { text = "Скопировать номер карты", copy_text = new { text = card } }]);
        }
        return buttons.Count == 0 ? new { chat_id = chatId, text } : new { chat_id = chatId, text, reply_markup = new { inline_keyboard = buttons } };
    }
}

class ServerReminderService(IConfiguration config, NpgsqlDataSource db, ILogger<ServerReminderService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var token = config["TELEGRAM_BOT_TOKEN"]?.Trim();
        if (string.IsNullOrWhiteSpace(token)) { logger.LogWarning("Server reminders disabled: TELEGRAM_BOT_TOKEN is missing"); return; }
        var card = ServerReminder.CardNumber(config["SERVER_PAYMENT_CARD"]);
        if (card is null) { logger.LogWarning("Server reminders disabled: SERVER_PAYMENT_CARD is missing or invalid"); return; }
        var appUrl = config["SERVER_PAYMENT_APP_URL"];
        if (!string.IsNullOrWhiteSpace(appUrl) && ServerReminder.PaymentAppUrl(appUrl) is null)
            logger.LogWarning("SERVER_PAYMENT_APP_URL is invalid; the app button is disabled");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (ServerReminder.DueMonth(DateTimeOffset.UtcNow) is { } month)
                    await SendDueAsync(month, token, card, appUrl, http, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError("Server reminder failed: {Error}", e.Message.Replace(token, "[redacted]")); }
            var wait = Interval - TimeSpan.FromTicks(DateTimeOffset.UtcNow.Ticks % Interval.Ticks);
            try { await Task.Delay(wait, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    private async Task SendDueAsync(DateOnly month, string token, string? card, string? appUrl, HttpClient http, CancellationToken cancellationToken)
    {
        var recipients = new List<long>();
        await using (var cmd = db.CreateCommand("SELECT chat_id FROM reminder_recipients"))
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken)) recipients.Add(reader.GetInt64(0));

        foreach (var chatId in recipients)
        {
            try { await SendOnceAsync(chatId, month, token, card, appUrl, http, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception e) { logger.LogWarning("Server reminder for a recipient failed: {Error}", e.Message.Replace(token, "[redacted]")); }
        }
    }

    private async Task SendOnceAsync(long chatId, DateOnly month, string token, string? card, string? appUrl, HttpClient http, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(hashtextextended('maison_server_reminder:' || $1::text, 0))", connection, transaction))
        {
            lockCommand.Parameters.AddWithValue(chatId);
            if (!(bool)(await lockCommand.ExecuteScalarAsync(cancellationToken))!) return;
        }
        await using (var check = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM server_reminder_deliveries WHERE chat_id=$1 AND reminder_month=$2)", connection, transaction))
        {
            check.Parameters.AddWithValue(chatId); check.Parameters.AddWithValue(month);
            if ((bool)(await check.ExecuteScalarAsync(cancellationToken))!) return;
        }
        using var response = await http.PostAsJsonAsync($"https://api.telegram.org/bot{token}/sendMessage", ServerReminder.Message(chatId, card, appUrl: appUrl), cancellationToken);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!response.IsSuccessStatusCode || !result.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
        {
            logger.LogWarning("Telegram rejected a server reminder with HTTP {Status}", (int)response.StatusCode);
            return;
        }
        await using var record = new NpgsqlCommand("INSERT INTO server_reminder_deliveries(chat_id, reminder_month) VALUES ($1,$2)", connection, transaction);
        record.Parameters.AddWithValue(chatId); record.Parameters.AddWithValue(month);
        await record.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
