using System.Text.Json;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}

static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value);

Check(ServerReminder.DueMonth(Utc("2026-12-15T07:59:59Z")) is null, "Winter reminder must wait until 10:00 Kyiv time");
Check(ServerReminder.DueMonth(Utc("2026-12-15T08:00:00Z")) == new DateOnly(2026, 12, 1), "Winter reminder time");
Check(ServerReminder.DueMonth(Utc("2026-07-15T06:59:59Z")) is null, "Summer reminder must wait until 10:00 Kyiv time");
Check(ServerReminder.DueMonth(Utc("2026-07-15T07:00:00Z")) == new DateOnly(2026, 7, 1), "Summer reminder time");
Check(ServerReminder.DueMonth(Utc("2026-07-16T07:00:00Z")) is null, "Reminders must not be sent after the 15th");
Check(ServerReminder.CardNumber(" 1234-5678 9012 3456 ") == "1234567890123456", "Card normalization");
Check(ServerReminder.CardNumber("1234<script>567890123456") is null, "Invalid card must be rejected");

using var message = JsonDocument.Parse(JsonSerializer.Serialize(ServerReminder.Message(123, "1234567890123456")));
var root = message.RootElement;
Check(root.GetProperty("chat_id").GetInt64() == 123, "Correct recipient");
Check(root.GetProperty("text").GetString()!.Contains("250 ₴"), "Reminder amount");
var keyboard = root.GetProperty("reply_markup").GetProperty("inline_keyboard");
Check(keyboard[1][0].GetProperty("copy_text").GetProperty("text").GetString() == "1234567890123456", "Copy button card");
var url = new Uri(keyboard[0][0].GetProperty("url").GetString()!);
Check(url.Host == "next.privat24.ua" && url.Scheme == "https", "Payment link uses PrivatBank HTTPS");
using var form = JsonDocument.Parse(Uri.UnescapeDataString(url.AbsolutePath.Split('/').Last()));
var payment = form.RootElement.GetProperty("form");
Check(payment.GetProperty("receiver").GetProperty("number").GetString() == "1234567890123456", "Payment link recipient");
Check(payment.GetProperty("amount").GetString() == "250" && payment.GetProperty("currency").GetString() == "UAH", "Payment link amount and currency");
using var noCard = JsonDocument.Parse(JsonSerializer.Serialize(ServerReminder.Message(123, null)));
Check(!noCard.RootElement.TryGetProperty("reply_markup", out _), "No payment button without a card");
Console.WriteLine("Server reminder checks passed: schedule, Kyiv DST, card and message buttons.");
