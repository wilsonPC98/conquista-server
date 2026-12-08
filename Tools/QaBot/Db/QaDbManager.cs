using System.Diagnostics;
using MySqlConnector;
using ServerCore.Security;

namespace QaBot.Db;

public sealed record DbSettings(string Host, int Port, string User, string Password)
{
    public string ConnectionString(string database) =>
        $"Server={Host};Port={Port};Database={database};Uid={User};Password={Password};SslMode=None;CharSet=utf8mb4;";

    public static DbSettings Load(string repoRoot)
    {
        var cfg = new DbSettings("127.0.0.1", 3306, "root", "conquista123");
        string path = Path.Combine(repoRoot, "Config", "LoginServer", "Login.cfg");
        if (!File.Exists(path)) return cfg;

        string host = cfg.Host, user = cfg.User, pass = cfg.Password;
        int port = cfg.Port;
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
            string k = line[..idx].Trim();
            string v = line[(idx + 1)..].Trim();
            if (k.Equals("Hostname", StringComparison.OrdinalIgnoreCase)) host = v;
            else if (k.Equals("Username", StringComparison.OrdinalIgnoreCase)) user = v;
            else if (k.Equals("Password", StringComparison.OrdinalIgnoreCase)) pass = v;
            else if (k.Equals("Port", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, out int p)) port = p;
        }
        return new DbSettings(host, port, user, pass);
    }
}

public sealed record ItemSnapshot(
    uint Id,
    uint Type,
    ushort Position,
    ushort Amount,
    ushort AmountLimit,
    byte Magic3,
    ushort StackAmount);

public sealed record CharacterDbSnapshot(
    uint CharId,
    string Name,
    byte Level,
    ulong Experience,
    uint Money,
    uint MoneySaved,
    uint Emoney,
    uint BoundEmoney,
    short PkPoints,
    uint MapId,
    ushort MapX,
    ushort MapY,
    ushort Profession,
    IReadOnlyList<ItemSnapshot> Items)
{
    public int InventoryCount => Items.Count(i => i.Position == 0);
    public int EquipmentCount => Items.Count(i => i.Position is > 0 and <= 30);
}

public sealed record ShopGoodInfo(uint NpcId, uint ItemType, uint MoneyType, string ItemName, uint Price, uint EmoneyPrice, uint HonorPrice);
public sealed record NpcInfoRow(uint Id, string Name, uint MapId, ushort X, ushort Y, ushort Type);

/// <summary>
/// Gestiona cuentas/personajes aislados para pruebas, snapshots antes/después en MariaDB
/// y respaldo/restauración SQL para no ensuciar la base de datos.
/// </summary>
public sealed class QaDbManager
{
    private readonly DbSettings _settings;
    private readonly string _repoRoot;
    private readonly string _mariaDbBinDir;

    public QaDbManager(string repoRoot, string mariaDbBinDir = @"C:\Users\elmae\tools\mariadb\bin")
    {
        _repoRoot = repoRoot;
        _settings = DbSettings.Load(repoRoot);
        _mariaDbBinDir = mariaDbBinDir;
    }

    public DbSettings Settings => _settings;

    public async Task<(bool Ok, string Error)> CheckConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = new MySqlConnection(_settings.ConnectionString("zf"));
            await conn.OpenAsync(ct);
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Asegura una cuenta normal de prueba (type=2, sin permisos GM/PM) y su personaje aislado.
    /// Se ejecuta antes de conectar el bot para fijar valores conocidos y deterministas.
    /// </summary>
    public async Task<(uint AccountId, uint CharId)> EnsureTestBotAccountAsync(
        string accountName,
        string password,
        string charName,
        uint startMoney = 100_000,
        uint startEmoney = 500,
        CancellationToken ct = default)
    {
        string pwHash = WhirlpoolHash.Hash(password);

        uint accountId;
        await using (var accConn = new MySqlConnection(_settings.ConnectionString("accountzf")))
        {
            await accConn.OpenAsync(ct);

            await using (var sel = new MySqlCommand("SELECT id FROM account WHERE name = @name LIMIT 1;", accConn))
            {
                sel.Parameters.AddWithValue("@name", accountName);
                object? val = await sel.ExecuteScalarAsync(ct);
                if (val == null || val is DBNull)
                {
                    await using var ins = new MySqlCommand(
                        "INSERT INTO account (name, password, vip, type, `lock`, mac_addr, lock_expire) " +
                        "VALUES (@name, @pw, 0, 2, 0, '001122334455', 0);", accConn);
                    ins.Parameters.AddWithValue("@name", accountName);
                    ins.Parameters.AddWithValue("@pw", pwHash);
                    await ins.ExecuteNonQueryAsync(ct);
                    accountId = (uint)ins.LastInsertedId;
                }
                else
                {
                    accountId = Convert.ToUInt32(val);
                    await using var upd = new MySqlCommand(
                        "UPDATE account SET password = @pw, vip = 0, type = 2, `lock` = 0, lock_expire = 0 WHERE id = @id;", accConn);
                    upd.Parameters.AddWithValue("@pw", pwHash);
                    upd.Parameters.AddWithValue("@id", accountId);
                    await upd.ExecuteNonQueryAsync(ct);
                }
            }
        }

        uint charId;
        await using (var zfConn = new MySqlConnection(_settings.ConnectionString("zf")))
        {
            await zfConn.OpenAsync(ct);
            await using (var sel = new MySqlCommand("SELECT id FROM cq_user WHERE account_id = @accId LIMIT 1;", zfConn))
            {
                sel.Parameters.AddWithValue("@accId", accountId);
                object? val = await sel.ExecuteScalarAsync(ct);
                if (val == null || val is DBNull)
                {
                    await using var ins = new MySqlCommand(@"
                        INSERT INTO cq_user (
                            account_id, name, mate, lookface, hair, money, money_saved, coin_money,
                            emoney, emoney2, level, exp, strength, Speed, health, soul, additional_point,
                            auto_allot, life, mana, profession, first_prof, old_prof, metempsychosis, pk,
                            recordmap_id, recordx, recordy, last_login, time_of_life, virtue, home_id,
                            lock_key, auto_exercise, god_status, last_logout, mete_lev, current_layout_type,
                            flower, donation, business, flower_r, flower_w, flower_lily, flower_tulip,
                            professor_points, study_points, active_subclass, enlight_points, selected_title,
                            exp_multiply, exp_expires, chk_sum, exp_ball_usage, last_daily_update
                        ) VALUES (
                            @accId, @name, 'None', 1003, 410, @money, 0, 0,
                            @emoney, 0, 15, 0, 20, 20, 20, 0, 0,
                            1, 500, 100, 10, 10, 0, 0, 0,
                            1002, 430, 378, 0, 0, 0, 0,
                            0, 0, 0, 0, 0, 0,
                            0, 0, 255, 0, 0, 0, 0,
                            0, 0, 0, 0, 0,
                            1, 0, 0, 0, 0
                        );", zfConn);
                    ins.Parameters.AddWithValue("@accId", accountId);
                    ins.Parameters.AddWithValue("@name", charName);
                    ins.Parameters.AddWithValue("@money", startMoney);
                    ins.Parameters.AddWithValue("@emoney", startEmoney);
                    await ins.ExecuteNonQueryAsync(ct);
                    charId = (uint)ins.LastInsertedId;
                }
                else
                {
                    charId = Convert.ToUInt32(val);
                    await ResetCharacterStateInternalAsync(zfConn, charId, startMoney, startEmoney, ct);
                }
            }
        }

        return (accountId, charId);
    }

    public async Task ResetCharacterStateAsync(uint charId, uint money = 100_000, uint emoney = 500, CancellationToken ct = default)
    {
        await using var conn = new MySqlConnection(_settings.ConnectionString("zf"));
        await conn.OpenAsync(ct);
        await ResetCharacterStateInternalAsync(conn, charId, money, emoney, ct);
    }

    private static async Task ResetCharacterStateInternalAsync(MySqlConnection conn, uint charId, uint money, uint emoney, CancellationToken ct)
    {
        await using (var delItems = new MySqlCommand("DELETE FROM cq_item WHERE player_id = @cid;", conn))
        {
            delItems.Parameters.AddWithValue("@cid", charId);
            await delItems.ExecuteNonQueryAsync(ct);
        }

        await using (var updUser = new MySqlCommand(@"
            UPDATE cq_user SET
                money = @money,
                money_saved = 0,
                emoney = @emoney,
                emoney2 = 0,
                level = 15,
                exp = 0,
                life = 500,
                mana = 100,
                pk = 0,
                profession = 10,
                recordmap_id = 1002,
                recordx = 430,
                recordy = 378
            WHERE id = @cid;", conn))
        {
            updUser.Parameters.AddWithValue("@money", money);
            updUser.Parameters.AddWithValue("@emoney", emoney);
            updUser.Parameters.AddWithValue("@cid", charId);
            await updUser.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<CharacterDbSnapshot?> CaptureSnapshotAsync(uint charId, CancellationToken ct = default)
    {
        await using var conn = new MySqlConnection(_settings.ConnectionString("zf"));
        await conn.OpenAsync(ct);

        string name = string.Empty;
        byte level = 0;
        ulong exp = 0;
        uint money = 0, moneySaved = 0, emoney = 0, boundEmoney = 0, mapId = 0;
        short pk = 0;
        ushort x = 0, y = 0, prof = 0;

        await using (var cmd = new MySqlCommand(@"
            SELECT name, level, exp, money, money_saved, emoney, emoney2, pk, recordmap_id, recordx, recordy, profession
            FROM cq_user WHERE id = @cid LIMIT 1;", conn))
        {
            cmd.Parameters.AddWithValue("@cid", charId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;

            name = r.GetString("name");
            level = r.GetByte("level");
            exp = Convert.ToUInt64(r.GetValue(r.GetOrdinal("exp")));
            money = r.GetUInt32("money");
            moneySaved = r.GetUInt32("money_saved");
            emoney = r.GetUInt32("emoney");
            boundEmoney = r.GetUInt32("emoney2");
            pk = r.GetInt16("pk");
            mapId = r.GetUInt32("recordmap_id");
            x = r.GetUInt16("recordx");
            y = r.GetUInt16("recordy");
            prof = r.GetUInt16("profession");
        }

        var items = new List<ItemSnapshot>();
        await using (var itemCmd = new MySqlCommand(@"
            SELECT id, type, position, amount, amount_limit, magic3, stack_amount
            FROM cq_item WHERE player_id = @cid ORDER BY id;", conn))
        {
            itemCmd.Parameters.AddWithValue("@cid", charId);
            await using var r = await itemCmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                items.Add(new ItemSnapshot(
                    r.GetUInt32("id"),
                    r.GetUInt32("type"),
                    r.GetUInt16("position"),
                    r.GetUInt16("amount"),
                    r.GetUInt16("amount_limit"),
                    r.GetByte("magic3"),
                    r.GetUInt16("stack_amount")));
            }
        }

        return new CharacterDbSnapshot(charId, name, level, exp, money, moneySaved, emoney, boundEmoney, pk, mapId, x, y, prof, items);
    }

    public async Task<List<NpcInfoRow>> FetchNpcsOnMapAsync(uint mapId = 1002, int limit = 40, CancellationToken ct = default)
    {
        var list = new List<NpcInfoRow>();
        await using var conn = new MySqlConnection(_settings.ConnectionString("zf"));
        await conn.OpenAsync(ct);
        await using var cmd = new MySqlCommand(
            "SELECT id, name, mapid, cellx, celly, type FROM cq_npc WHERE mapid = @map LIMIT @lim;", conn);
        cmd.Parameters.AddWithValue("@map", mapId);
        cmd.Parameters.AddWithValue("@lim", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new NpcInfoRow(
                r.GetUInt32("id"),
                r.IsDBNull(r.GetOrdinal("name")) ? "" : r.GetString("name"),
                r.GetUInt32("mapid"),
                r.GetUInt16("cellx"),
                r.GetUInt16("celly"),
                r.GetUInt16("type")));
        }
        return list;
    }

    public async Task<List<ShopGoodInfo>> FetchSampleShopGoodsAsync(int limit = 25, CancellationToken ct = default)
    {
        var list = new List<ShopGoodInfo>();
        await using var conn = new MySqlConnection(_settings.ConnectionString("zf"));
        await conn.OpenAsync(ct);
        await using var cmd = new MySqlCommand(@"
            SELECT g.ownerid, g.itemtype, g.moneytype, t.name, t.price, t.emoney_price, t.honor_price
            FROM cq_goods g
            JOIN cq_itemtype t ON t.id = g.itemtype
            WHERE t.price > 0 OR t.emoney_price > 0
            LIMIT @lim;", conn);
        cmd.Parameters.AddWithValue("@lim", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new ShopGoodInfo(
                r.GetUInt32("ownerid"),
                r.GetUInt32("itemtype"),
                r.GetUInt32("moneytype"),
                r.GetString("name"),
                r.GetUInt32("price"),
                r.GetUInt32("emoney_price"),
                r.GetUInt32("honor_price")));
        }
        return list;
    }

    public async Task<ShopGoodInfo?> FetchSampleHonorItemAsync(CancellationToken ct = default)
    {
        await using var conn = new MySqlConnection(_settings.ConnectionString("zf"));
        await conn.OpenAsync(ct);
        await using var cmd = new MySqlCommand(@"
            SELECT id, name, price, emoney_price, honor_price
            FROM cq_itemtype
            WHERE honor_price > 0
            ORDER BY honor_price ASC
            LIMIT 1;", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new ShopGoodInfo(
            6000,
            r.GetUInt32("id"),
            0,
            r.GetString("name"),
            r.GetUInt32("price"),
            r.GetUInt32("emoney_price"),
            r.GetUInt32("honor_price"));
    }

    /// <summary>
    /// Crea un respaldo SQL ligero de las tablas mutables (accountzf y tablas de personajes/items/sociedades de zf)
    /// para poder restaurarlo íntegro al terminar la corrida.
    /// </summary>
    public async Task<(bool Ok, string BackupDir, string Message)> CreateBackupAsync(CancellationToken ct = default)
    {
        string dumpExe = Path.Combine(_mariaDbBinDir, "mariadb-dump.exe");
        if (!File.Exists(dumpExe))
            return (false, string.Empty, $"No se encontró mariadb-dump.exe en {_mariaDbBinDir}");

        string backupDir = Path.Combine(_repoRoot, "Tools", "QaBot", "backups", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        Directory.CreateDirectory(backupDir);

        string accSql = Path.Combine(backupDir, "accountzf.sql");
        string zfMutableSql = Path.Combine(backupDir, "zf_mutable.sql");

        var (ok1, err1) = await RunProcessToFileAsync(
            dumpExe,
            $"-h {_settings.Host} -P {_settings.Port} -u {_settings.User} -p{_settings.Password} --single-transaction --routines=false accountzf",
            accSql, ct);
        if (!ok1) return (false, backupDir, $"Error respaldando accountzf: {err1}");

        string[] mutableTables =
        [
            "cq_user", "cq_item", "cq_magic", "cq_weapon_skill", "cq_friend", "cq_enemy",
            "cq_syndicate", "cq_synattr", "cq_family", "cq_family_member", "cq_statistic",
            "cq_status", "cq_subclass", "cq_title", "cq_detained_item", "cq_dyna_rank_rec",
            "cq_arena_qualifier"
        ];
        string tableList = string.Join(' ', mutableTables);
        var (ok2, err2) = await RunProcessToFileAsync(
            dumpExe,
            $"-h {_settings.Host} -P {_settings.Port} -u {_settings.User} -p{_settings.Password} --single-transaction zf {tableList}",
            zfMutableSql, ct);
        if (!ok2) return (false, backupDir, $"Error respaldando tablas mutables de zf: {err2}");

        return (true, backupDir, $"Respaldo creado en {backupDir}");
    }

    public async Task<(bool Ok, string Message)> RestoreBackupAsync(string backupDir, CancellationToken ct = default)
    {
        string clientExe = Path.Combine(_mariaDbBinDir, "mariadb.exe");
        if (!File.Exists(clientExe))
            return (false, $"No se encontró mariadb.exe en {_mariaDbBinDir}");

        string accSql = Path.Combine(backupDir, "accountzf.sql");
        string zfSql = Path.Combine(backupDir, "zf_mutable.sql");
        if (!File.Exists(accSql) || !File.Exists(zfSql))
            return (false, "Faltan archivos SQL en el respaldo.");

        var (ok1, err1) = await RunProcessFromFileAsync(
            clientExe,
            $"-h {_settings.Host} -P {_settings.Port} -u {_settings.User} -p{_settings.Password} --default-character-set=utf8mb4 accountzf",
            accSql, ct);
        if (!ok1) return (false, $"Error restaurando accountzf: {err1}");

        var (ok2, err2) = await RunProcessFromFileAsync(
            clientExe,
            $"-h {_settings.Host} -P {_settings.Port} -u {_settings.User} -p{_settings.Password} --default-character-set=utf8mb4 zf",
            zfSql, ct);
        if (!ok2) return (false, $"Error restaurando zf: {err2}");

        return (true, "Base de datos restaurada correctamente desde respaldo.");
    }

    private static async Task<(bool Ok, string Err)> RunProcessToFileAsync(string exe, string args, string outputPath, CancellationToken ct)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        proc.Start();
        await using (var fs = File.Create(outputPath))
        {
            await proc.StandardOutput.BaseStream.CopyToAsync(fs, ct);
        }
        string err = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode == 0, err);
    }

    private static async Task<(bool Ok, string Err)> RunProcessFromFileAsync(string exe, string args, string inputPath, CancellationToken ct)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        proc.Start();
        await using (var fs = File.OpenRead(inputPath))
        {
            await fs.CopyToAsync(proc.StandardInput.BaseStream, ct);
        }
        proc.StandardInput.Close();
        string err = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode == 0, err);
    }
}
