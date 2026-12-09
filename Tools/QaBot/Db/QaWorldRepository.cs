using MySqlConnector;

namespace QaBot.Db;

public sealed record MapRow(uint Id, string Name, uint MapDoc, string FileName, uint RebornMap);

/// <summary>Un portal: casilla <see cref="SourceIndex"/> del mapa origen que lleva a cq_portal (TargetMap, TargetPortalIndex).</summary>
public sealed record PasswayRow(
    uint Id,
    uint SourceMap,
    int SourceIndex,
    uint TargetMap,
    int TargetPortalIndex,
    bool TargetFound,
    uint ArriveMap,
    ushort ArriveX,
    ushort ArriveY);

public sealed record BossSpawnRow(
    uint GeneratorId,
    uint MonsterType,
    string MonsterName,
    uint Lookface,
    int Level,
    uint MapId,
    int BoundX,
    int BoundY,
    int BoundW,
    int BoundH,
    int MaxNpc,
    int RestSecs);

public sealed record BossTypeRow(uint Id, string Name, uint Lookface, int Level);

/// <summary>Lecturas del mundo (mapas, portales, bosses) y la colocación del personaje de pruebas.</summary>
public sealed class QaWorldRepository
{
    private readonly DbSettings _settings;

    public QaWorldRepository(DbSettings settings) => _settings = settings;

    private async Task<MySqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new MySqlConnection(_settings.ConnectionString("zf"));
        await conn.OpenAsync(ct);
        return conn;
    }

    private static string Str(MySqlDataReader r, string col)
    {
        int i = r.GetOrdinal(col);
        return r.IsDBNull(i) ? string.Empty : Convert.ToString(r.GetValue(i))?.Trim() ?? string.Empty;
    }

    private static long Num(MySqlDataReader r, string col)
    {
        int i = r.GetOrdinal(col);
        return r.IsDBNull(i) ? 0 : Convert.ToInt64(r.GetValue(i));
    }

    public async Task<List<MapRow>> FetchMapsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand("SELECT id, name, mapdoc, file_name, reborn_map FROM cq_map ORDER BY id;", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<MapRow>();
        while (await r.ReadAsync(ct))
            list.Add(new MapRow((uint)Num(r, "id"), Str(r, "name"), (uint)Num(r, "mapdoc"), Str(r, "file_name"), (uint)Num(r, "reborn_map")));
        return list;
    }

    /// <summary>Filas de cq_goods: la tienda (NPC ownerid) vende itemtype.</summary>
    public async Task<List<(uint OwnerId, uint ItemType, uint MoneyType)>> FetchGoodsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand("SELECT ownerid, itemtype, moneytype FROM cq_goods ORDER BY ownerid, id;", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(uint, uint, uint)>();
        while (await r.ReadAsync(ct))
            list.Add(((uint)Num(r, "ownerid"), (uint)Num(r, "itemtype"), (uint)Num(r, "moneytype")));
        return list;
    }

    public async Task<HashSet<uint>> FetchItemTypeIdsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand("SELECT id FROM cq_itemtype;", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var set = new HashSet<uint>();
        while (await r.ReadAsync(ct))
            set.Add((uint)Num(r, "id"));
        return set;
    }

    public async Task<List<PasswayRow>> FetchPasswaysAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand(@"
            SELECT p.id, p.mapid, p.passway_idx, p.passway_mapid, p.passway_mapportal,
                   t.mapid AS arrive_map, t.portal_x, t.portal_y, (t.id IS NOT NULL) AS found
            FROM cq_passway p
            LEFT JOIN cq_portal t ON t.mapid = p.passway_mapid AND t.portal_idx = p.passway_mapportal
            ORDER BY p.mapid, p.passway_idx;", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<PasswayRow>();
        while (await r.ReadAsync(ct))
        {
            list.Add(new PasswayRow(
                (uint)Num(r, "id"), (uint)Num(r, "mapid"), (int)Num(r, "passway_idx"),
                (uint)Num(r, "passway_mapid"), (int)Num(r, "passway_mapportal"),
                Num(r, "found") != 0,
                (uint)Num(r, "arrive_map"), (ushort)Num(r, "portal_x"), (ushort)Num(r, "portal_y")));
        }
        return list;
    }

    public async Task<List<BossTypeRow>> FetchBossTypesAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand("SELECT id, name, lookface, level FROM cq_monstertype WHERE boss <> 0 ORDER BY level DESC;", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<BossTypeRow>();
        while (await r.ReadAsync(ct))
            list.Add(new BossTypeRow((uint)Num(r, "id"), Str(r, "name"), (uint)Num(r, "lookface"), (int)Num(r, "level")));
        return list;
    }

    public async Task<List<BossSpawnRow>> FetchBossSpawnsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand(@"
            SELECT g.id, g.npctype, m.name, m.lookface, m.level, g.mapid,
                   g.bound_x, g.bound_y, g.bound_cx, g.bound_cy, g.max_npc, g.rest_secs
            FROM cq_generator g
            JOIN cq_monstertype m ON m.id = g.npctype
            WHERE m.boss <> 0
            ORDER BY m.level DESC, g.id;", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<BossSpawnRow>();
        while (await r.ReadAsync(ct))
        {
            list.Add(new BossSpawnRow(
                (uint)Num(r, "id"), (uint)Num(r, "npctype"), Str(r, "name"), (uint)Num(r, "lookface"), (int)Num(r, "level"),
                (uint)Num(r, "mapid"), (int)Num(r, "bound_x"), (int)Num(r, "bound_y"),
                (int)Num(r, "bound_cx"), (int)Num(r, "bound_cy"), (int)Num(r, "max_npc"), (int)Num(r, "rest_secs")));
        }
        return list;
    }

    /// <summary>Coloca al personaje de pruebas (debe estar desconectado; si no, el servidor lo pisa al salir).</summary>
    public async Task SetCharacterPositionAsync(uint charId, uint mapId, int x, int y, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new MySqlCommand(
            "UPDATE cq_user SET recordmap_id = @m, recordx = @x, recordy = @y, life = 500 WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@m", mapId);
        cmd.Parameters.AddWithValue("@x", x);
        cmd.Parameters.AddWithValue("@y", y);
        cmd.Parameters.AddWithValue("@id", charId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
