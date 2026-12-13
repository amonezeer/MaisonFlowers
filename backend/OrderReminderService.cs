using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;

public sealed record ReminderOrder(Guid Id, long UserId, string Title, string Client, string Phone,
    DateOnly Date, TimeOnly Time, decimal Price, decimal Cost, string Status, string Notes, decimal Paid);

public static class OrderReminder
{
    private static readonly TimeZoneInfo Kyiv = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");

    public static DateOnly KyivDate(DateTimeOffset utcNow) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, Kyiv).DateTime);

    public static DateTimeOffset? DeliveryUtc(DateOnly date, TimeOnly time)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        if (Kyiv.IsInvalidTime(local)) return null;
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, Kyiv));
    }

    public static bool IsDue(DateTimeOffset now, DateTimeOffset delivery, string status) =>
        (status is "new" or "work" or "ready") && now >= delivery.AddHours(-2) && now < delivery;

    public static object Message(ReminderOrder order)
    {
        var status = order.Status switch { "new" => "Новый", "work" => "В работе", "ready" => "Готов", _ => order.Status };
        static string Money(decimal n) => n.ToString("0.##", CultureInfo.InvariantCulture) + " ₴";
        var text = new StringBuilder("🌷 Скоро выдача заказа\n\n")
            .Append("Заказ: ").Append(order.Title)
            .Append("\nВыдача: ").Append(order.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture))
            .Append(" в ").Append(order.Time.ToString("HH:mm", CultureInfo.InvariantCulture)).Append(" (Киев)")
            .Append("\nКлиент: ").Append(string.IsNullOrWhiteSpace(order.Client) ? "не указан" : order.Client)
            .Append("\nКонтакт: ").Append(string.IsNullOrWhiteSpace(order.Phone) ? "не указан" : order.Phone)
            .Append("\nСтатус: ").Append(status)
            .Append("\nСтоимость: ").Append(Money(order.Price))
            .Append("\nСебестоимость: ").Append(Money(order.Cost))
            .Append("\nОплачено: ").Append(Money(order.Paid))
            .Append("\nОсталось оплатить: ").Append(Money(Math.Max(0, order.Price - order.Paid)));
        if (!string.IsNullOrWhiteSpace(order.Notes)) text.Append("\n\nЗаметка: ").Append(order.Notes);
        return new { chat_id = order.UserId, text = text.ToString() };
    }
}

class OrderReminderService(IConfiguration config, NpgsqlDataSource db, ILogger<OrderReminderService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var token = config["TELEGRAM_BOT_TOKEN"]?.Trim();
        if (string.IsNullOrWhiteSpace(token)) { logger.LogWarning("Order reminders disabled: TELEGRAM_BOT_TOKEN is missing"); return; }
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await SendDueAsync(token, http, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError("Order reminders failed: {Error}", e.Message.Replace(token, "[redacted]")); }
            var wait = Interval - TimeSpan.FromTicks(DateTimeOffset.UtcNow.Ticks % Interval.Ticks);
            try { await Task.Delay(wait, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    private async Task SendDueAsync(string token, HttpClient http, CancellationToken cancellationToken)
    {
        var today = OrderReminder.KyivDate(DateTimeOffset.UtcNow);
        var ids = new List<Guid>();
        await using (var cmd = db.CreateCommand("""
SELECT id FROM orders
WHERE delivery_time IS NOT NULL AND status IN ('new','work','ready') AND order_date BETWEEN $1 AND $2
  AND (order_date + delivery_time) AT TIME ZONE 'Europe/Kyiv' > now()
  AND (order_date + delivery_time) AT TIME ZONE 'Europe/Kyiv' <= now() + interval '2 hours'
"""))
        {
            cmd.Parameters.AddWithValue(today); cmd.Parameters.AddWithValue(today.AddDays(1));
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) ids.Add(reader.GetGuid(0));
        }
        foreach (var id in ids)
        {
            try { await SendOnceAsync(id, token, http, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception e) { logger.LogWarning("Order reminder failed: {Error}", e.Message.Replace(token, "[redacted]")); }
        }
    }

    private async Task SendOnceAsync(Guid id, string token, HttpClient http, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        ReminderOrder? order = null;
        await using (var cmd = new NpgsqlCommand("""
SELECT o.id,o.user_id,o.title,o.client,o.phone,o.order_date,o.delivery_time,o.price,o.cost,o.status,o.notes,
       COALESCE((SELECT sum(p.amount) FROM payments p WHERE p.order_id=o.id AND p.user_id=o.user_id),0)
FROM orders o WHERE o.id=$1 AND o.delivery_time IS NOT NULL FOR UPDATE OF o
""", connection, transaction))
        {
            cmd.Parameters.AddWithValue(id);
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            if (await r.ReadAsync(cancellationToken))
                order = new ReminderOrder(r.GetGuid(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetFieldValue<DateOnly>(5), r.GetFieldValue<TimeOnly>(6), r.GetDecimal(7), r.GetDecimal(8), r.GetString(9), r.GetString(10), r.GetDecimal(11));
        }
        if (order is null || OrderReminder.DeliveryUtc(order.Date, order.Time) is not { } delivery ||
            !OrderReminder.IsDue(DateTimeOffset.UtcNow, delivery, order.Status)) return;

        await using (var check = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM order_reminder_deliveries WHERE order_id=$1 AND delivery_at=$2)", connection, transaction))
        {
            check.Parameters.AddWithValue(id); check.Parameters.AddWithValue(delivery);
            if ((bool)(await check.ExecuteScalarAsync(cancellationToken))!) return;
        }
        using var response = await http.PostAsJsonAsync($"https://api.telegram.org/bot{token}/sendMessage", OrderReminder.Message(order), cancellationToken);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!response.IsSuccessStatusCode || !result.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
        {
            logger.LogWarning("Telegram rejected an order reminder with HTTP {Status}", (int)response.StatusCode);
            return;
        }
        await using var record = new NpgsqlCommand("INSERT INTO order_reminder_deliveries(order_id, delivery_at) VALUES ($1,$2)", connection, transaction);
        record.Parameters.AddWithValue(id); record.Parameters.AddWithValue(delivery);
        await record.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
