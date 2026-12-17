using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(options => options.AddPolicy("FrontendDev", policy => policy
    .WithOrigins("http://localhost:5500", "http://127.0.0.1:5500", "http://localhost:5501", "http://127.0.0.1:5501")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Chưa cấu hình ConnectionStrings:DefaultConnection trong appsettings.json.");

var dataSource = NpgsqlDataSource.Create(connectionString);
var app = builder.Build();
var sessions = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
var frontendPath = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "frontend"));
app.UseCors("FrontendDev");
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/sensors"))
    {
        var token = context.Request.Headers.Authorization.ToString().Replace("Bearer ", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (!sessions.TryGetValue(token, out var actor) || actor != "administrator")
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Chỉ quản trị viên mới được quản lý cảm biến." });
            return;
        }
    }
    await next();
});

// Khởi tạo bảng khi chạy lần đầu. Chỉ Cha123 được giữ vai trò administrator.
await using (var connection = await dataSource.OpenConnectionAsync())
{
    await using (var command = new NpgsqlCommand("""
        CREATE TABLE IF NOT EXISTS app_users (
            username TEXT PRIMARY KEY,
            email TEXT UNIQUE,
            actor_id TEXT NOT NULL CHECK (actor_id IN ('administrator', 'monitoring_user', 'data_simulator')),
            password_salt TEXT NOT NULL,
            password_hash TEXT NOT NULL,
            created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        """, connection))
        await command.ExecuteNonQueryAsync();

    await using (var normalizeAdmins = new NpgsqlCommand(
        "UPDATE app_users SET actor_id = 'monitoring_user' WHERE actor_id = 'administrator' AND username <> 'Cha123';", connection))
        await normalizeAdmins.ExecuteNonQueryAsync();

    await using (var emailIndex = new NpgsqlCommand(
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_app_users_email_case_insensitive ON app_users (LOWER(email)) WHERE email IS NOT NULL;", connection))
        await emailIndex.ExecuteNonQueryAsync();

    await using (var sensors = new NpgsqlCommand("""
        CREATE TABLE IF NOT EXISTS sensors (
            sensor_code TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            sensor_type TEXT NOT NULL,
            location TEXT NOT NULL,
            unit TEXT NOT NULL,
            alert_min DOUBLE PRECISION,
            alert_max DOUBLE PRECISION,
            status TEXT NOT NULL DEFAULT 'active',
            created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        """, connection))
        await sensors.ExecuteNonQueryAsync();

    var adminSalt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
    var adminHash = HashPassword("Cha123456", adminSalt);
    await using (var seed = new NpgsqlCommand("""
        INSERT INTO app_users (username, email, actor_id, password_salt, password_hash)
        VALUES ('Cha123', NULL, 'administrator', $1, $2)
        ON CONFLICT (username) DO UPDATE SET
            email = NULL, actor_id = 'administrator', password_salt = EXCLUDED.password_salt,
            password_hash = EXCLUDED.password_hash;
        """, connection))
    {
        seed.Parameters.AddWithValue(adminSalt);
        seed.Parameters.AddWithValue(adminHash);
        await seed.ExecuteNonQueryAsync();
    }

    await using var index = new NpgsqlCommand("""
        CREATE UNIQUE INDEX IF NOT EXISTS ux_app_users_single_administrator
        ON app_users (actor_id) WHERE actor_id = 'administrator';
        """, connection);
    await index.ExecuteNonQueryAsync();
}

var actors = new[]
{
    new { id = "administrator", name = "Quản trị viên", type = "user" },
    new { id = "monitoring_user", name = "Người giám sát", type = "user" },
    new { id = "data_simulator", name = "Người mô phỏng dữ liệu", type = "user" }
};

app.MapGet("/", () => Results.File(Path.Combine(frontendPath, "index.html"), "text/html; charset=utf-8"));
app.MapGet("/styles.css", () => Results.File(Path.Combine(frontendPath, "styles.css"), "text/css; charset=utf-8"));
app.MapGet("/app.js", () => Results.File(Path.Combine(frontendPath, "app.js"), "text/javascript; charset=utf-8"));
app.MapGet("/admin", () => Results.File(Path.Combine(frontendPath, "admin.html"), "text/html; charset=utf-8"));
app.MapGet("/admin.css", () => Results.File(Path.Combine(frontendPath, "admin.css"), "text/css; charset=utf-8"));
app.MapGet("/admin.js", () => Results.File(Path.Combine(frontendPath, "admin.js"), "text/javascript; charset=utf-8"));
app.MapGet("/api/actors", () => Results.Ok(new { actors }));

app.MapGet("/api/sensors", async () =>
{
    var rows = new List<object>();
    await using var command = dataSource.CreateCommand("SELECT sensor_code, name, sensor_type, location, unit, alert_min, alert_max, status, created_at FROM sensors ORDER BY created_at DESC");
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync()) rows.Add(new {
        code = reader.GetString(0), name = reader.GetString(1), type = reader.GetString(2), location = reader.GetString(3), unit = reader.GetString(4),
        min = reader.IsDBNull(5) ? (double?)null : reader.GetDouble(5), max = reader.IsDBNull(6) ? (double?)null : reader.GetDouble(6),
        status = reader.GetString(7), createdAt = reader.GetDateTime(8)
    });
    return Results.Ok(rows);
});

app.MapPost("/api/sensors", async (SensorRequest request) =>
{
    var code = request.Code?.Trim().ToUpperInvariant() ?? "";
    var name = request.Name?.Trim() ?? "";
    var type = request.Type?.Trim() ?? "";
    var location = request.Location?.Trim() ?? "";
    var unit = request.Unit?.Trim() ?? "";
    if (code.Length == 0 || name.Length == 0 || type.Length == 0 || location.Length == 0 || unit.Length == 0)
        return Results.BadRequest(new { message = "Vui lòng nhập đầy đủ thông tin cảm biến." });
    if (request.Min is not null && request.Max is not null && request.Min >= request.Max)
        return Results.BadRequest(new { message = "Ngưỡng tối thiểu phải nhỏ hơn ngưỡng tối đa." });
    await using var command = dataSource.CreateCommand("""
        INSERT INTO sensors (sensor_code, name, sensor_type, location, unit, alert_min, alert_max)
        VALUES ($1, $2, $3, $4, $5, $6, $7);
        """);
    command.Parameters.AddWithValue(code); command.Parameters.AddWithValue(name); command.Parameters.AddWithValue(type);
    command.Parameters.AddWithValue(location); command.Parameters.AddWithValue(unit);
    command.Parameters.AddWithValue((object?)request.Min ?? DBNull.Value); command.Parameters.AddWithValue((object?)request.Max ?? DBNull.Value);
    try { await command.ExecuteNonQueryAsync(); return Results.Json(new { message = "Đăng ký cảm biến thành công." }, statusCode: 201); }
    catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
    { return Results.Conflict(new { message = "Mã cảm biến đã tồn tại." }); }
});

app.MapDelete("/api/sensors/{code}", async (string code) =>
{
    await using var command = dataSource.CreateCommand("DELETE FROM sensors WHERE sensor_code = $1");
    command.Parameters.AddWithValue(code.Trim().ToUpperInvariant());
    return await command.ExecuteNonQueryAsync() == 0 ? Results.NotFound(new { message = "Không tìm thấy cảm biến." }) : Results.Ok(new { message = "Đã xóa cảm biến." });
});

app.MapPost("/api/auth/login", async (LoginRequest request) =>
{
    var login = request.Email?.Trim() ?? ""; // Nhận tên đăng nhập hoặc email.
    if (login.Contains('@')) login = login.ToLowerInvariant();
    if (login.Length == 0 || request.Password is null)
        return Results.BadRequest(new { message = "Vui lòng nhập tên đăng nhập và mật khẩu." });

    await using var command = dataSource.CreateCommand("""
        SELECT username, email, actor_id, password_salt, password_hash
        FROM app_users WHERE username = $1 OR email = $1 LIMIT 1;
        """);
    command.Parameters.AddWithValue(login);
    await using var reader = await command.ExecuteReaderAsync();
    if (!await reader.ReadAsync())
        return Results.Json(new { message = "Tên đăng nhập hoặc mật khẩu không chính xác." }, statusCode: 401);

    var user = new User(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4));
    await reader.DisposeAsync();
    var actual = Convert.FromBase64String(HashPassword(request.Password, user.Salt));
    var expected = Convert.FromBase64String(user.PasswordHash);
    if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        return Results.Json(new { message = "Tên đăng nhập hoặc mật khẩu không chính xác." }, statusCode: 401);

    var actorName = actors.First(actor => actor.id == user.ActorId).name;
    var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    sessions[token] = user.ActorId;
    return Results.Ok(new { message = "Đăng nhập thành công!", token, user = new { username = user.Username, email = user.Email, actorId = user.ActorId, actor = actorName } });
});

app.MapPost("/api/auth/register", async (RegisterRequest request) =>
{
    var email = request.Email?.Trim().ToLowerInvariant() ?? "";
    if (!Regex.IsMatch(email, @"^\S+@\S+\.\S+$"))
        return Results.BadRequest(new { message = "Vui lòng nhập email hợp lệ." });
    if (request.Password is null || request.Password.Length < 8)
        return Results.BadRequest(new { message = "Mật khẩu cần có ít nhất 8 ký tự." });

    var salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
    await using var command = dataSource.CreateCommand("""
        INSERT INTO app_users (username, email, actor_id, password_salt, password_hash)
        VALUES ($1, $1, 'monitoring_user', $2, $3);
        """);
    command.Parameters.AddWithValue(email);
    command.Parameters.AddWithValue(salt);
    command.Parameters.AddWithValue(HashPassword(request.Password, salt));
    try
    {
        await command.ExecuteNonQueryAsync();
        return Results.Json(new { message = "Tạo tài khoản thành công. Bạn có thể đăng nhập." }, statusCode: 201);
    }
    catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
    {
        return Results.Json(new { message = "Email này đã được đăng ký." }, statusCode: 409);
    }
});

app.MapPost("/api/auth/forgot-password", (EmailRequest request) =>
{
    if (!Regex.IsMatch(request.Email?.Trim() ?? "", @"^\S+@\S+\.\S+$"))
        return Results.BadRequest(new { message = "Vui lòng nhập email hợp lệ." });
    return Results.Ok(new { message = "Nếu email đã đăng ký, hướng dẫn khôi phục sẽ được gửi đến hộp thư." });
});

app.Lifetime.ApplicationStopped.Register(dataSource.Dispose);
app.Run();

static string HashPassword(string password, string salt) => Convert.ToBase64String(
    Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), 120_000, HashAlgorithmName.SHA256, 32));

record User(string Username, string? Email, string ActorId, string Salt, string PasswordHash);
record LoginRequest(string? Email, string? Password);
record RegisterRequest(string? Email, string? Password);
record EmailRequest(string? Email);
record SensorRequest(string? Code, string? Name, string? Type, string? Location, string? Unit, double? Min, double? Max);
