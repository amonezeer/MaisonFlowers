using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

const decimal PackagingFee = 150m;
const decimal MaxOrderAmount = 100000000m;
const decimal MaxOrderTotal = MaxOrderAmount * 2 + PackagingFee;

var builder = WebApplication.CreateBuilder(args);
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port)) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
var dbUrl = builder.Configuration["DATABASE_URL"] ?? throw new Exception("DATABASE_URL is required");
var connectionString = dbUrl.StartsWith("postgres", StringComparison.OrdinalIgnoreCase) ? FromUrl(dbUrl) : dbUrl;
var dataSource = NpgsqlDataSource.Create(connectionString);
builder.Services.AddSingleton(dataSource);
builder.Services.AddHostedService<TelegramBot>();
builder.Services.AddHostedService<ServerReminderService>();
builder.Services.AddHostedService<OrderReminderService>();
var app = builder.Build();
await using (var cmd = dataSource.CreateCommand("""
CREATE TABLE IF NOT EXISTS orders (id uuid PRIMARY KEY, user_id bigint NOT NULL, title text NOT NULL, client text NOT NULL DEFAULT '', phone text NOT NULL DEFAULT '', order_date date NOT NULL, price numeric(14,2) NOT NULL, cost numeric(14,2) NOT NULL, status text NOT NULL, notes text NOT NULL DEFAULT '');
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_time time;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS packaging_fee numeric(14,2) NOT NULL DEFAULT 0;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_method text;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS taxi_fee numeric(14,2) NOT NULL DEFAULT 0;
CREATE TABLE IF NOT EXISTS showcase (id uuid PRIMARY KEY, user_id bigint NOT NULL, title text NOT NULL, price numeric(14,2) NOT NULL, cost numeric(14,2) NOT NULL, photo text NOT NULL, created_at timestamptz NOT NULL DEFAULT now());
CREATE INDEX IF NOT EXISTS showcase_user_idx ON showcase(user_id, created_at DESC);
CREATE TABLE IF NOT EXISTS expenses (id uuid PRIMARY KEY, user_id bigint NOT NULL, title text NOT NULL, category text NOT NULL, amount numeric(14,2) NOT NULL, expense_date date NOT NULL, kind text NOT NULL, notes text NOT NULL DEFAULT '');
CREATE TABLE IF NOT EXISTS payments (id uuid PRIMARY KEY, user_id bigint NOT NULL, order_id uuid NOT NULL REFERENCES orders(id) ON DELETE CASCADE, amount numeric(14,2) NOT NULL, payment_date date NOT NULL);
CREATE INDEX IF NOT EXISTS orders_user_idx ON orders(user_id, order_date);
CREATE INDEX IF NOT EXISTS expenses_user_idx ON expenses(user_id, expense_date);
CREATE INDEX IF NOT EXISTS payments_user_idx ON payments(user_id, payment_date);
CREATE TABLE IF NOT EXISTS reminder_recipients (chat_id bigint PRIMARY KEY);
CREATE TABLE IF NOT EXISTS server_reminder_deliveries (chat_id bigint NOT NULL, reminder_month date NOT NULL, sent_at timestamptz NOT NULL DEFAULT now(), PRIMARY KEY(chat_id, reminder_month));
CREATE TABLE IF NOT EXISTS order_reminder_deliveries (order_id uuid NOT NULL REFERENCES orders(id) ON DELETE CASCADE, delivery_at timestamptz NOT NULL, sent_at timestamptz NOT NULL DEFAULT now(), PRIMARY KEY(order_id, delivery_at));
CREATE INDEX IF NOT EXISTS orders_reminder_idx ON orders(order_date) WHERE delivery_time IS NOT NULL AND status IN ('new', 'work', 'ready');
INSERT INTO reminder_recipients(chat_id)
SELECT user_id FROM orders UNION SELECT user_id FROM expenses UNION SELECT user_id FROM payments
ON CONFLICT DO NOTHING;
""")) await cmd.ExecuteNonQueryAsync();

app.UseDefaultFiles();
app.UseStaticFiles();
app.Use(async (ctx, next) => {
    if (!ctx.Request.Path.StartsWithSegments("/api")) { await next(); return; }
    var userId = TelegramAuth.Validate(ctx.Request.Headers["X-Telegram-Init-Data"].ToString(), builder.Configuration["TELEGRAM_BOT_TOKEN"]);
    if (userId is null && app.Environment.IsDevelopment() && builder.Configuration["ALLOW_DEV_AUTH"] == "true") userId = 1;
    if (userId is null) { ctx.Response.StatusCode = 401; await ctx.Response.WriteAsJsonAsync(new { error = "Откройте приложение через Telegram" }); return; }
    ctx.Items["userId"] = userId.Value;
    if (userId > 0 && !string.IsNullOrEmpty(ctx.Request.Headers["X-Telegram-Init-Data"])) {
        await using var recipient = dataSource.CreateCommand("INSERT INTO reminder_recipients(chat_id) VALUES ($1) ON CONFLICT DO NOTHING");
        recipient.Parameters.AddWithValue(userId.Value);
        await recipient.ExecuteNonQueryAsync(ctx.RequestAborted);
    }
    await next();
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/data", async (HttpContext ctx, NpgsqlDataSource db) => {
    var uid = (long)ctx.Items["userId"]!;
    var orders = new List<object>(); var expenses = new List<object>(); var payments = new List<object>(); var showcase = new List<object>();
    await using (var c = db.CreateCommand("SELECT id,title,client,phone,order_date,price,cost,status,notes,delivery_time,packaging_fee,delivery_method,taxi_fee FROM orders WHERE user_id=$1 ORDER BY order_date DESC")) {
        c.Parameters.AddWithValue(uid); await using var r = await c.ExecuteReaderAsync();
        while (await r.ReadAsync()) {
            var price = r.GetDecimal(5);
            var packagingFee = r.GetDecimal(10);
            var taxiFee = r.GetDecimal(12);
            orders.Add(new {
                id=r.GetGuid(0), title=r.GetString(1), client=r.GetString(2), phone=r.GetString(3), date=r.GetFieldValue<DateOnly>(4),
                price, basePrice=price-packagingFee-taxiFee, cost=r.GetDecimal(6), status=r.GetString(7), notes=r.GetString(8),
                time=r.IsDBNull(9) ? null : r.GetFieldValue<TimeOnly>(9).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                packaging=packagingFee > 0, packagingFee, deliveryMethod=r.IsDBNull(11) ? null : r.GetString(11), taxiFee
            });
        }
    }
    await using (var c = db.CreateCommand("SELECT id,title,category,amount,expense_date,kind,notes FROM expenses WHERE user_id=$1 ORDER BY expense_date DESC")) {
        c.Parameters.AddWithValue(uid); await using var r = await c.ExecuteReaderAsync();
        while (await r.ReadAsync()) expenses.Add(new { id=r.GetGuid(0), title=r.GetString(1), category=r.GetString(2), amount=r.GetDecimal(3), date=r.GetFieldValue<DateOnly>(4), kind=r.GetString(5), notes=r.GetString(6) });
    }
    await using (var c = db.CreateCommand("SELECT id,order_id,amount,payment_date FROM payments WHERE user_id=$1 ORDER BY payment_date DESC")) {
        c.Parameters.AddWithValue(uid); await using var r = await c.ExecuteReaderAsync();
        while (await r.ReadAsync()) payments.Add(new { id=r.GetGuid(0), orderId=r.GetGuid(1), amount=r.GetDecimal(2), date=r.GetFieldValue<DateOnly>(3) });
    }
    await using (var c = db.CreateCommand("SELECT id,title,price,cost,photo FROM showcase WHERE user_id=$1 ORDER BY created_at DESC")) {
        c.Parameters.AddWithValue(uid); await using var r = await c.ExecuteReaderAsync();
        while (await r.ReadAsync()) showcase.Add(new { id=r.GetGuid(0), title=r.GetString(1), price=r.GetDecimal(2), cost=r.GetDecimal(3), photo=r.GetString(4) });
    }
    return Results.Ok(new { orders, expenses, payments, showcase });
});
app.MapPost("/api/showcase", async (ShowcaseInput x, HttpContext ctx, NpgsqlDataSource db) => {
    if (string.IsNullOrWhiteSpace(x.Title) || x.Title.Length > 200 || x.Price < 0.01m || x.Price > 100000000 || x.Cost < 0 || x.Cost > 100000000 || decimal.Round(x.Price,2) != x.Price || decimal.Round(x.Cost,2) != x.Cost || !ValidPhoto(x.Photo)) return Results.BadRequest(new { error="Проверьте название, цену, себестоимость и фотографию букета" });
    var id=x.Id ?? Guid.NewGuid();
    var sql=x.Id is null
        ? "INSERT INTO showcase(id,user_id,title,price,cost,photo) VALUES($1,$2,$3,$4,$5,$6)"
        : "UPDATE showcase SET title=$3,price=$4,cost=$5,photo=$6 WHERE id=$1 AND user_id=$2";
    await using var c=db.CreateCommand(sql);
    c.Parameters.AddWithValue(id); c.Parameters.AddWithValue((long)ctx.Items["userId"]!); c.Parameters.AddWithValue(x.Title.Trim()); c.Parameters.AddWithValue(x.Price); c.Parameters.AddWithValue(x.Cost); c.Parameters.AddWithValue(x.Photo);
    return await c.ExecuteNonQueryAsync()==1 ? Results.Ok(new { id }) : Results.NotFound();
});
app.MapPost("/api/showcase/{id:guid}/sell", async (Guid id, SaleInput x, HttpContext ctx, NpgsqlDataSource db) => {
    if (x.Date == default) return Results.BadRequest(new { error="Проверьте дату продажи" });
    await using var c=db.CreateCommand("""
WITH sold AS (DELETE FROM showcase WHERE id=$1 AND user_id=$2 RETURNING title,price,cost),
new_order AS (INSERT INTO orders(id,user_id,title,order_date,price,cost,status,notes)
    SELECT $3,$2,title,$4,price,cost,'done','Продажа с витрины' FROM sold RETURNING id,price)
INSERT INTO payments(id,user_id,order_id,amount,payment_date)
SELECT $5,$2,id,price,$4 FROM new_order
""");
    c.Parameters.AddWithValue(id); c.Parameters.AddWithValue((long)ctx.Items["userId"]!); c.Parameters.AddWithValue(Guid.NewGuid()); c.Parameters.AddWithValue(x.Date); c.Parameters.AddWithValue(Guid.NewGuid());
    return await c.ExecuteNonQueryAsync()==1 ? Results.NoContent() : Results.NotFound();
});
app.MapPost("/api/orders", async (OrderInput x, HttpContext ctx, NpgsqlDataSource db) => {
    var basePrice = x.BasePrice ?? x.Price;
    if (string.IsNullOrWhiteSpace(x.Title) || x.Title.Length > 200 || basePrice < 0 || x.Cost < 0 || basePrice > MaxOrderAmount || x.Cost > MaxOrderAmount || x.Date == default || !new[]{"new","work","ready","done","cancelled"}.Contains(x.Status) || (x.Client?.Length ?? 0)>200 || (x.Phone?.Length ?? 0)>100 || (x.Notes?.Length ?? 0)>2000) return Results.BadRequest(new { error="Проверьте данные заказа" });
    if (x.Time is { } orderTime && (orderTime.Ticks % TimeSpan.TicksPerMinute != 0 || OrderReminder.DeliveryUtc(x.Date, orderTime) is null)) return Results.BadRequest(new { error="Проверьте время выдачи по Киеву" });
    if (x.DeliveryMethod is not (null or "pickup" or "taxi")) return Results.BadRequest(new { error="Выберите самовывоз или такси" });
    if (x.DeliveryMethod == "taxi" &&
        (x.TaxiFee is not { } fee || fee < 0 || fee > MaxOrderAmount || decimal.Round(fee, 2) != fee))
        return Results.BadRequest(new { error="Проверьте стоимость такси для клиента" });
    var packagingFee = x.Packaging ? PackagingFee : 0m;
    var taxiFee = x.DeliveryMethod == "taxi" ? x.TaxiFee.GetValueOrDefault() : 0m;
    var total = basePrice + packagingFee + taxiFee;
    var id = x.Id ?? Guid.NewGuid();
    await using var c = db.CreateCommand("""
INSERT INTO orders(id,user_id,title,client,phone,order_date,price,cost,status,notes,delivery_time,packaging_fee,delivery_method,taxi_fee)
VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14)
ON CONFLICT(id) DO UPDATE SET title=EXCLUDED.title,client=EXCLUDED.client,phone=EXCLUDED.phone,order_date=EXCLUDED.order_date,price=EXCLUDED.price,cost=EXCLUDED.cost,status=EXCLUDED.status,notes=EXCLUDED.notes,delivery_time=EXCLUDED.delivery_time,packaging_fee=EXCLUDED.packaging_fee,delivery_method=EXCLUDED.delivery_method,taxi_fee=EXCLUDED.taxi_fee WHERE orders.user_id=EXCLUDED.user_id
""");
    c.Parameters.AddWithValue(id); c.Parameters.AddWithValue((long)ctx.Items["userId"]!); c.Parameters.AddWithValue(x.Title.Trim()); c.Parameters.AddWithValue(x.Client?.Trim() ?? ""); c.Parameters.AddWithValue(x.Phone?.Trim() ?? ""); c.Parameters.AddWithValue(x.Date); c.Parameters.AddWithValue(total); c.Parameters.AddWithValue(x.Cost); c.Parameters.AddWithValue(x.Status); c.Parameters.AddWithValue(x.Notes?.Trim() ?? "");
    c.Parameters.Add(new NpgsqlParameter { NpgsqlDbType=NpgsqlTypes.NpgsqlDbType.Time, Value=x.Time is { } time ? time : DBNull.Value });
    c.Parameters.AddWithValue(packagingFee);
    c.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Text, (object?)x.DeliveryMethod ?? DBNull.Value);
    c.Parameters.AddWithValue(taxiFee);
    return await c.ExecuteNonQueryAsync() == 1 ? Results.Ok(new { id }) : Results.NotFound();
});
app.MapPost("/api/expenses", async (ExpenseInput x, HttpContext ctx, NpgsqlDataSource db) => {
    if (string.IsNullOrWhiteSpace(x.Title) || x.Title.Length > 200 || string.IsNullOrWhiteSpace(x.Category) || x.Category.Length>100 || x.Amount <= 0 || x.Amount > 100000000 || x.Date == default || !new[]{"stock","overhead"}.Contains(x.Kind) || (x.Notes?.Length ?? 0)>2000) return Results.BadRequest(new { error="Проверьте данные расхода" });
    var id=x.Id ?? Guid.NewGuid(); await using var c=db.CreateCommand("""
INSERT INTO expenses(id,user_id,title,category,amount,expense_date,kind,notes) VALUES($1,$2,$3,$4,$5,$6,$7,$8)
ON CONFLICT(id) DO UPDATE SET title=EXCLUDED.title,category=EXCLUDED.category,amount=EXCLUDED.amount,expense_date=EXCLUDED.expense_date,kind=EXCLUDED.kind,notes=EXCLUDED.notes WHERE expenses.user_id=EXCLUDED.user_id
""");
    c.Parameters.AddWithValue(id); c.Parameters.AddWithValue((long)ctx.Items["userId"]!); c.Parameters.AddWithValue(x.Title.Trim()); c.Parameters.AddWithValue(x.Category); c.Parameters.AddWithValue(x.Amount); c.Parameters.AddWithValue(x.Date); c.Parameters.AddWithValue(x.Kind); c.Parameters.AddWithValue(x.Notes?.Trim() ?? "");
    return await c.ExecuteNonQueryAsync()==1 ? Results.Ok(new { id }) : Results.NotFound();
});
app.MapPost("/api/payments", async (PaymentInput x, HttpContext ctx, NpgsqlDataSource db) => {
    if (x.Amount <= 0 || x.Amount > MaxOrderTotal || x.Date == default) return Results.BadRequest(new { error="Проверьте сумму и дату оплаты" });
    var uid=(long)ctx.Items["userId"]!; var id=Guid.NewGuid();
    await using var c=db.CreateCommand("INSERT INTO payments(id,user_id,order_id,amount,payment_date) SELECT $1,$2,id,$4,$5 FROM orders WHERE id=$3 AND user_id=$2");
    c.Parameters.AddWithValue(id); c.Parameters.AddWithValue(uid); c.Parameters.AddWithValue(x.OrderId); c.Parameters.AddWithValue(x.Amount); c.Parameters.AddWithValue(x.Date);
    return await c.ExecuteNonQueryAsync()==1 ? Results.Ok(new { id }) : Results.NotFound();
});
app.MapDelete("/api/{kind}/{id:guid}", async (string kind, Guid id, HttpContext ctx, NpgsqlDataSource db) => {
    var table=kind switch { "orders"=>"orders", "expenses"=>"expenses", "payments"=>"payments", "showcase"=>"showcase", _=>null };
    if(table is null) return Results.NotFound();
    await using var c=db.CreateCommand($"DELETE FROM {table} WHERE id=$1 AND user_id=$2"); c.Parameters.AddWithValue(id); c.Parameters.AddWithValue((long)ctx.Items["userId"]!);
    return await c.ExecuteNonQueryAsync()==1 ? Results.NoContent() : Results.NotFound();
});
app.MapFallbackToFile("index.html");
app.Run();

static string FromUrl(string url) {
    var uri=new Uri(url); var user=uri.UserInfo.Split(':',2); var b=new NpgsqlConnectionStringBuilder { Host=uri.Host, Port=uri.Port, Database=uri.AbsolutePath.TrimStart('/'), Username=Uri.UnescapeDataString(user[0]), Password=user.Length>1 ? Uri.UnescapeDataString(user[1]) : "" };
    return b.ConnectionString;
}
static bool ValidPhoto(string? photo) {
    if (string.IsNullOrEmpty(photo) || photo.Length > 2_000_000) return false;
    const string prefix = "data:image/jpeg;base64,";
    if (!photo.StartsWith(prefix, StringComparison.Ordinal)) return false;
    try { var bytes=Convert.FromBase64String(photo[prefix.Length..]); return bytes.Length >= 3 && bytes[0]==0xff && bytes[1]==0xd8 && bytes[2]==0xff; }
    catch (FormatException) { return false; }
}
record ShowcaseInput(Guid? Id, string Title, decimal Price, decimal Cost, string Photo);
record SaleInput(DateOnly Date);
record OrderInput(Guid? Id, string Title, string? Client, string? Phone, DateOnly Date, decimal Price, decimal Cost, string Status, string? Notes, TimeOnly? Time,
    decimal? BasePrice = null, bool Packaging = false, string? DeliveryMethod = null, decimal? TaxiFee = null);
record ExpenseInput(Guid? Id, string Title, string Category, decimal Amount, DateOnly Date, string Kind, string? Notes);
record PaymentInput(Guid OrderId, decimal Amount, DateOnly Date);

static class TelegramAuth {
    public static long? Validate(string initData, string? token) {
        if (string.IsNullOrEmpty(initData) || string.IsNullOrWhiteSpace(token)) return null;
        token = token.Trim();
        try {
            var pairs=initData.Split('&').Select(s=>s.Split('=',2)).ToDictionary(p=>Uri.UnescapeDataString(p[0]), p=>Uri.UnescapeDataString(p.Length>1 ? p[1].Replace('+',' ') : ""));
            if (!pairs.Remove("hash", out var hash) || !pairs.TryGetValue("auth_date",out var date) || !long.TryParse(date,out var seconds)) return null;
            var age=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-seconds; if(age< -60 || age>86400) return null;
            var check=string.Join('\n',pairs.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>$"{p.Key}={p.Value}"));
            var secret=HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(token));
            var expected=HMACSHA256.HashData(secret,Encoding.UTF8.GetBytes(check));
            if(!CryptographicOperations.FixedTimeEquals(expected,Convert.FromHexString(hash))) return null;
            using var json=JsonDocument.Parse(pairs["user"]); return json.RootElement.GetProperty("id").GetInt64();
        } catch { return null; }
    }
}

class TelegramBot(IConfiguration config, NpgsqlDataSource db, ILogger<TelegramBot> logger) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        var token=config["TELEGRAM_BOT_TOKEN"]?.Trim();
        if(string.IsNullOrWhiteSpace(token)) { logger.LogError("Telegram bot disabled: TELEGRAM_BOT_TOKEN is missing in application service variables"); return; }
        var url=config["APP_URL"]?.Trim().TrimEnd('/');
        if(!IsHttpsUrl(url) && !string.IsNullOrWhiteSpace(config["RAILWAY_PUBLIC_DOMAIN"])) url="https://"+config["RAILWAY_PUBLIC_DOMAIN"]!.Trim().TrimEnd('/');
        if(!IsHttpsUrl(url)) {
            logger.LogWarning("Telegram Mini App URL is missing or invalid. Set APP_URL to the public HTTPS URL, or generate a Railway domain. The bot will reply without an app button until configured.");
            url=null;
        }
        using var http=new HttpClient { Timeout=TimeSpan.FromSeconds(40) }; var api=$"https://api.telegram.org/bot{token}/"; long offset=0;
        logger.LogInformation("Telegram bot polling started. Mini App URL configured: {Configured}", url is not null);
        while(!stoppingToken.IsCancellationRequested) {
            try {
                using var response=await http.GetAsync(api+$"getUpdates?timeout=25&offset={offset}",stoppingToken);
                var responseBody=await response.Content.ReadAsStringAsync(stoppingToken);
                if(!response.IsSuccessStatusCode) {
                    logger.LogError("Telegram getUpdates failed ({Status}): {Details}. A 409 can mean an existing webhook or another bot instance; 401 or 404 can mean an invalid token.", (int)response.StatusCode, SafeTelegramError(responseBody).Replace(token,"[redacted]"));
                    await Task.Delay(5000,stoppingToken); continue;
                }
                using var json=JsonDocument.Parse(responseBody);
                foreach(var update in json.RootElement.GetProperty("result").EnumerateArray()) {
                    offset=update.GetProperty("update_id").GetInt64()+1;
                    if(!update.TryGetProperty("message",out var message) || !message.TryGetProperty("text",out var text)) continue;
                    var command=(text.GetString()??"").Split(' ',2)[0].Split('@',2)[0];
                    var chat=message.GetProperty("chat");
                    var chatId=chat.GetProperty("id").GetInt64();
                    var chatType=chat.TryGetProperty("type",out var chatTypeValue) ? chatTypeValue.GetString() : null;
                    if(command=="/oplata") {
                        long? admin=long.TryParse(config["SERVER_ADMIN_TELEGRAM_ID"],out var adminId) ? adminId : null;
                        long? sender=message.TryGetProperty("from",out var from) && from.TryGetProperty("id",out var senderId) ? senderId.GetInt64() : null;
                        if(admin is not > 0 && chatType=="private" && sender is > 0 && sender==chatId) {
                            using var setup=await http.PostAsJsonAsync(api+"sendMessage",new { chat_id=chatId, text=$"Для включения примера укажите в Railway переменную SERVER_ADMIN_TELEGRAM_ID со значением {chatId}." },stoppingToken);
                            if(!setup.IsSuccessStatusCode) logger.LogWarning("Telegram preview setup reply failed ({Status})", (int)setup.StatusCode);
                            continue;
                        }
                        if(!ServerReminder.CanPreview(admin,sender,chatId,chatType)) continue;
                        var card=ServerReminder.CardNumber(config["SERVER_PAYMENT_CARD"]);
                        object preview=card is null
                            ? new { chat_id=chatId, text="Не удалось показать напоминание: укажите корректный SERVER_PAYMENT_CARD в настройках Railway." }
                            : ServerReminder.Message(chatId,card,preview:true);
                        using var previewResponse=await http.PostAsJsonAsync(api+"sendMessage",preview,stoppingToken);
                        if(!previewResponse.IsSuccessStatusCode) logger.LogError("Telegram preview sendMessage failed ({Status}): {Details}", (int)previewResponse.StatusCode, SafeTelegramError(await previewResponse.Content.ReadAsStringAsync(stoppingToken)).Replace(token,"[redacted]"));
                        continue;
                    }
                    if(command!="/start") continue;
                    if(chatType=="private") {
                        await using var recipient=db.CreateCommand("INSERT INTO reminder_recipients(chat_id) VALUES ($1) ON CONFLICT DO NOTHING");
                        recipient.Parameters.AddWithValue(chatId);
                        await recipient.ExecuteNonQueryAsync(stoppingToken);
                    }
                    object payload = url is null
                        ? new { chat_id=chatId, text="Привет! 🌷 Maison Flowers пока настраивается. Попробуйте немного позже." }
                        : new { chat_id=chatId, text="Привет! 🌷\nMaison Flowers поможет вести заказы, расходы и видеть прибыль в одном месте.", reply_markup=new { inline_keyboard=new[] { new[] { new { text="Открыть Maison Flowers", web_app=new { url } } } } } };
                    using var sent=await http.PostAsJsonAsync(api+"sendMessage",payload,stoppingToken);
                    if(!sent.IsSuccessStatusCode) logger.LogError("Telegram sendMessage failed ({Status}): {Details}", (int)sent.StatusCode, SafeTelegramError(await sent.Content.ReadAsStringAsync(stoppingToken)).Replace(token,"[redacted]"));
                }
            } catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch(Exception e) { logger.LogWarning("Telegram polling error: {Message}", e.Message.Replace(token,"[redacted]")); await Task.Delay(5000,stoppingToken); }
        }
    }
    private static bool IsHttpsUrl(string? url) => Uri.TryCreate(url,UriKind.Absolute,out var uri) && uri.Scheme==Uri.UriSchemeHttps;
    private static string SafeTelegramError(string response) {
        try { using var json=JsonDocument.Parse(response); return json.RootElement.TryGetProperty("description",out var description) ? description.GetString() ?? "Unknown Telegram error" : "Unknown Telegram error"; }
        catch { return "Unable to read Telegram error response"; }
    }
}
