using System.Text.Json;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value);

var delivery = OrderReminder.DeliveryUtc(new DateOnly(2026, 12, 14), new TimeOnly(15, 30));
Check(delivery == Utc("2026-12-14T13:30:00Z"), "Winter delivery time is converted from Kyiv");
Check(!OrderReminder.IsDue(Utc("2026-12-14T11:29:59Z"), delivery!.Value, "new"), "No early reminder");
Check(OrderReminder.IsDue(Utc("2026-12-14T11:30:00Z"), delivery.Value, "new"), "Reminder at exactly two hours");
Check(OrderReminder.IsDue(Utc("2026-12-14T13:29:59Z"), delivery.Value, "ready"), "Retry before delivery");
Check(!OrderReminder.IsDue(Utc("2026-12-14T13:30:00Z"), delivery.Value, "ready"), "No reminder after delivery");
Check(!OrderReminder.IsDue(Utc("2026-12-14T11:30:00Z"), delivery.Value, "done"), "No reminder for completed orders");
Check(!OrderReminder.IsDue(Utc("2026-12-14T11:30:00Z"), delivery.Value, "cancelled"), "No reminder for cancelled orders");
var midnight = OrderReminder.DeliveryUtc(new DateOnly(2026, 12, 14), new TimeOnly(0, 30));
Check(OrderReminder.IsDue(Utc("2026-12-13T20:30:00Z"), midnight!.Value, "work"), "Two-hour window crosses midnight");
var summer = OrderReminder.DeliveryUtc(new DateOnly(2026, 7, 14), new TimeOnly(15, 30));
Check(summer == Utc("2026-07-14T12:30:00Z"), "Summer delivery time is converted from Kyiv");
Check(OrderReminder.DeliveryUtc(new DateOnly(2027, 3, 28), new TimeOnly(3, 30)) is null, "Nonexistent DST time is rejected");

var order = new ReminderOrder(Guid.NewGuid(), 123, "Букет из роз", "Анна", "+380123456789", new DateOnly(2026, 12, 14),
    new TimeOnly(15, 30), 4800m, 2100m, "work", "Доставка к офису", 1500m);
using var message = JsonDocument.Parse(JsonSerializer.Serialize(OrderReminder.Message(order)));
var root = message.RootElement;
var text = root.GetProperty("text").GetString()!;
Check(root.GetProperty("chat_id").GetInt64() == 123, "Reminder goes to the order owner");
foreach (var expected in new[] { "Букет из роз", "14.12.2026", "15:30", "Анна", "+380123456789", "В работе", "4800 ₴", "2100 ₴", "1500 ₴", "3300 ₴", "Доставка к офису" })
    Check(text.Contains(expected), $"Reminder must contain {expected}");
Console.WriteLine("Order reminder checks passed: timing, Kyiv time zone, statuses and message details.");
