using System.Net.Sockets;
using MySqlConnector;
using ServerCore.Security;

string repoRoot = FindRepoRoot();
string webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (!Directory.Exists(webRoot))
    webRoot = Path.Combine(repoRoot, "Tools", "AdminPanel", "wwwroot");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = webRoot
});
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

var dbConfig = DbConfig.Load(repoRoot);

app.MapGet("/api/status", async () =>
{
    bool dbOk = await CheckPortAsync(dbConfig.Host, dbConfig.Port);
    bool loginOk = await CheckPortAsync("127.0.0.1", 9958);
    bool msgOk = await CheckPortAsync("127.0.0.1", 5816);
    return Results.Ok(new
    {
        mariadb = dbOk,
        loginServer = loginOk,
        msgServer = msgOk,
        dbHost = dbConfig.Host,
        dbPort = dbConfig.Port
    });
});

app.MapGet("/api/accounts", async (string? q) =>
{
    await using var conn = new MySqlConnection(dbConfig.ConnectionString("accountzf"));
    await conn.OpenAsync();

    string filter = string.IsNullOrWhiteSpace(q) ? "" : "WHERE a.name LIKE @q OR c.name LIKE @q";
    string sql = $@"
        SELECT a.id, a.name, a.vip, a.type, a.`lock`, a.last_login,
               c.id AS char_id, c.name AS char_name, c.level, c.profession,
               c.money, c.emoney, c.emoney2, c.pk
        FROM accountzf.account a
        LEFT JOIN zf.cq_user c ON c.account_id = a.id
        {filter}
        ORDER BY a.id DESC
        LIMIT 100;";

    await using var cmd = new MySqlCommand(sql, conn);
    if (!string.IsNullOrWhiteSpace(q))
        cmd.Parameters.AddWithValue("@q", $"%{q.Trim()}%");

    var rows = new List<object>();
    await using var reader = await cmd.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        rows.Add(new
        {
            id = reader.GetInt64("id"),
            name = reader.GetString("name"),
            vip = reader.GetUInt32("vip"),
            type = reader.GetInt32("type"),
            locked = reader.GetBoolean("lock"),
            charId = reader.IsDBNull(reader.GetOrdinal("char_id")) ? (uint?)null : reader.GetUInt32("char_id"),
            charName = reader.IsDBNull(reader.GetOrdinal("char_name")) ? null : reader.GetString("char_name"),
            level = reader.IsDBNull(reader.GetOrdinal("level")) ? (byte?)null : reader.GetByte("level"),
            profession = reader.IsDBNull(reader.GetOrdinal("profession")) ? (byte?)null : reader.GetByte("profession"),
            money = reader.IsDBNull(reader.GetOrdinal("money")) ? (uint?)null : reader.GetUInt32("money"),
            emoney = reader.IsDBNull(reader.GetOrdinal("emoney")) ? (uint?)null : reader.GetUInt32("emoney"),
            boundEmoney = reader.IsDBNull(reader.GetOrdinal("emoney2")) ? (uint?)null : reader.GetUInt32("emoney2"),
            pk = reader.IsDBNull(reader.GetOrdinal("pk")) ? (short?)null : reader.GetInt16("pk")
        });
    }
    return Results.Ok(rows);
});

app.MapPost("/api/accounts", async (CreateAccountRequest req) =>
{
    string username = (req.Username ?? "").Trim();
    string password = req.Password ?? "";

    if (username.Length < 3 || username.Length > 20 || username.Any(ch => char.IsWhiteSpace(ch)))
        return Results.BadRequest(new { error = "El usuario debe tener entre 3 y 20 caracteres sin espacios." });
    if (password.Length < 4 || password.Length > 32)
        return Results.BadRequest(new { error = "La contraseña debe tener entre 4 y 32 caracteres." });

    string hash = WhirlpoolHash.Hash(password);

    await using var conn = new MySqlConnection(dbConfig.ConnectionString("accountzf"));
    await conn.OpenAsync();

    await using (var checkCmd = new MySqlCommand("SELECT COUNT(*) FROM account WHERE name = @name;", conn))
    {
        checkCmd.Parameters.AddWithValue("@name", username);
        long exists = Convert.ToInt64(await checkCmd.ExecuteScalarAsync());
        if (exists > 0)
            return Results.Conflict(new { error = $"La cuenta '{username}' ya existe." });
    }

    await using (var insertCmd = new MySqlCommand(
        "INSERT INTO account (name, password, vip, type, `lock`, mac_addr, lock_expire) VALUES (@name, @pw, @vip, @type, 0, '000000000000', 0);",
        conn))
    {
        insertCmd.Parameters.AddWithValue("@name", username);
        insertCmd.Parameters.AddWithValue("@pw", hash);
        insertCmd.Parameters.AddWithValue("@vip", Math.Clamp(req.Vip, 0, 6));
        insertCmd.Parameters.AddWithValue("@type", req.Type is 2 or 4 or 5 ? req.Type : 2);
        await insertCmd.ExecuteNonQueryAsync();
    }

    return Results.Ok(new { message = $"Cuenta '{username}' creada con hash Whirlpool." });
});

app.MapPost("/api/accounts/{id:long}/update", async (long id, UpdateAccountRequest req) =>
{
    await using var conn = new MySqlConnection(dbConfig.ConnectionString("accountzf"));
    await conn.OpenAsync();

    if (!string.IsNullOrWhiteSpace(req.NewPassword))
    {
        string hash = WhirlpoolHash.Hash(req.NewPassword);
        await using var pwCmd = new MySqlCommand("UPDATE account SET password = @pw WHERE id = @id;", conn);
        pwCmd.Parameters.AddWithValue("@pw", hash);
        pwCmd.Parameters.AddWithValue("@id", id);
        await pwCmd.ExecuteNonQueryAsync();
    }

    await using var cmd = new MySqlCommand(
        "UPDATE account SET vip = @vip, type = @type, `lock` = @lock WHERE id = @id;",
        conn);
    cmd.Parameters.AddWithValue("@vip", Math.Clamp(req.Vip, 0, 6));
    cmd.Parameters.AddWithValue("@type", req.Type is 2 or 4 or 5 ? req.Type : 2);
    cmd.Parameters.AddWithValue("@lock", req.Locked ? 1 : 0);
    cmd.Parameters.AddWithValue("@id", id);
    await cmd.ExecuteNonQueryAsync();

    return Results.Ok(new { message = "Cuenta actualizada." });
});

app.MapPost("/api/characters/{id:long}/update", async (long id, UpdateCharacterRequest req) =>
{
    await using var conn = new MySqlConnection(dbConfig.ConnectionString("zf"));
    await conn.OpenAsync();

    await using var cmd = new MySqlCommand(
        "UPDATE cq_user SET level = @lev, money = @money, emoney = @emoney, emoney2 = @emoney2, pk = @pk WHERE id = @id;",
        conn);
    cmd.Parameters.AddWithValue("@lev", Math.Clamp(req.Level, 1, 140));
    cmd.Parameters.AddWithValue("@money", Math.Max(0, req.Money));
    cmd.Parameters.AddWithValue("@emoney", Math.Max(0, req.Emoney));
    cmd.Parameters.AddWithValue("@emoney2", Math.Max(0, req.BoundEmoney));
    cmd.Parameters.AddWithValue("@pk", Math.Clamp(req.Pk, (short)0, (short)30000));
    cmd.Parameters.AddWithValue("@id", id);
    await cmd.ExecuteNonQueryAsync();

    return Results.Ok(new { message = "Personaje actualizado (si está conectado, debe reloguear para ver cambios directos en BD)." });
});

app.Run("http://127.0.0.1:5050");

static async Task<bool> CheckPortAsync(string host, int port)
{
    try
    {
        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(450));
        await client.ConnectAsync(host, port, cts.Token);
        return true;
    }
    catch
    {
        return false;
    }
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "FoxConquer5517.sln")))
            return dir.FullName;
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}

sealed record CreateAccountRequest(string Username, string Password, int Type, int Vip);
sealed record UpdateAccountRequest(int Type, int Vip, bool Locked, string? NewPassword);
sealed record UpdateCharacterRequest(int Level, long Money, long Emoney, long BoundEmoney, short Pk);

sealed class DbConfig
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 3306;
    public string User { get; set; } = "root";
    public string Password { get; set; } = "conquista123";

    public string ConnectionString(string database) =>
        $"Server={Host};Port={Port};Database={database};Uid={User};Password={Password};SslMode=None;CharSet=utf8mb4;";

    public static DbConfig Load(string repoRoot)
    {
        var cfg = new DbConfig();
        string path = Path.Combine(repoRoot, "Config", "LoginServer", "Login.cfg");
        if (!File.Exists(path)) return cfg;

        bool inMysql = false;
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith(";")) continue;
            if (line.StartsWith("["))
            {
                inMysql = line.Equals("[MySQL]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inMysql) continue;
            int idx = line.IndexOf('=');
            if (idx <= 0) continue;
            string key = line[..idx].Trim();
            string val = line[(idx + 1)..].Trim();
            if (key.Equals("Hostname", StringComparison.OrdinalIgnoreCase)) cfg.Host = val;
            else if (key.Equals("Username", StringComparison.OrdinalIgnoreCase)) cfg.User = val;
            else if (key.Equals("Password", StringComparison.OrdinalIgnoreCase)) cfg.Password = val;
            else if (key.Equals("Port", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int p)) cfg.Port = p;
        }
        return cfg;
    }
}
