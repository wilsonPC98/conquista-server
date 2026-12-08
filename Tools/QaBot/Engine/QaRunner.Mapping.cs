using System.Text;
using QaBot.Db;
using QaBot.Mapping;
using QaBot.Protocol;
using ServerCore.Networking.Packets;

namespace QaBot.Engine;

/// <summary>
/// Suite "mapping": revisa mapas, portales y bosses.
/// 1) Auditoría completa contra la BD y los archivos de mapa que usa MsgServer (Maps\*.DMap).
/// 2) Prueba en vivo de una muestra: el bot se para junto a cada portal, lo cruza y comprueba dónde llega;
///    y visita las zonas de bosses para ver si están en pantalla.
/// </summary>
public sealed partial class QaRunner
{
    private const int MaxExamples = 12;

    private sealed record PortalAudit(PasswayRow Pw, string Status, (int X, int Y)? Entrance, (int X, int Y)? Stand, string Live = "");
    private sealed record BossAudit(BossSpawnRow Spawn, string Status, (int X, int Y)? Stand, string Live = "");

    private readonly Dictionary<string, MapGrid?> _gridCache = new(StringComparer.OrdinalIgnoreCase);

    private string? FindMapsDir()
    {
        foreach (string cfg in new[] { "Debug", "Release" })
        {
            string dir = Path.Combine(_repoRoot, "MsgServer", "bin", cfg, "net8.0", "Maps");
            if (Directory.Exists(dir)) return dir;
        }
        return null;
    }

    private MapGrid? GetGrid(string? mapsDir, MapRow? map)
    {
        if (mapsDir == null || map == null || string.IsNullOrWhiteSpace(map.FileName))
            return null;
        if (_gridCache.TryGetValue(map.FileName, out var cached))
            return cached;
        MapGrid? grid = null;
        try { grid = MapGrid.Load(Path.Combine(mapsDir, map.FileName)); }
        catch (Exception ex) { Log($"[mapping] No se pudo leer {map.FileName}: {ex.Message}"); }
        _gridCache[map.FileName] = grid;
        return grid;
    }

    private static string MapLabel(Dictionary<uint, MapRow> maps, uint id) =>
        maps.TryGetValue(id, out var m) && !string.IsNullOrWhiteSpace(m.Name) && !m.Name.Contains('Ã') ? $"{id} {m.Name}" : id.ToString();

    private static bool SameMap(Dictionary<uint, MapRow> maps, uint seen, uint expected) =>
        seen == expected || (maps.TryGetValue(expected, out var m) && m.MapDoc == seen);

    private async Task RunMappingSuiteAsync(ConquerBotClient bot, uint charId, int livePortals, int liveBosses, CancellationToken ct)
    {
        SetPhase("Suite: Mapeo de mapas, portales y bosses");
        var repo = new QaWorldRepository(_db.Settings);
        string? mapsDir = FindMapsDir();

        var mapList = await repo.FetchMapsAsync(ct);
        var maps = mapList.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        var passways = await repo.FetchPasswaysAsync(ct);
        var bossTypes = await repo.FetchBossTypesAsync(ct);
        var bossSpawns = await repo.FetchBossSpawnsAsync(ct);
        Log($"[mapping] {maps.Count} mapas, {passways.Count} portales, {bossTypes.Count} tipos de boss, {bossSpawns.Count} spawns de boss. Carpeta de mapas: {mapsDir ?? "NO ENCONTRADA"}");

        if (mapsDir == null)
        {
            AddFinding("mapping", "Carpeta de mapas", FindingSeverity.Info,
                "No se encontró MsgServer\\bin\\...\\net8.0\\Maps",
                "Sin los archivos de mapa solo se pueden revisar los datos de la BD.",
                _repoRoot, "Compilar y arrancar MsgServer una vez para que exista la carpeta Maps.");
        }

        // ---------- 1) Mapas ----------
        var mapStatus = new Dictionary<uint, string>();
        await RunSimpleCaseAsync("mapping", "Mapas: archivo y tamaño", () =>
        {
            var missing = new List<string>();
            foreach (var m in maps.Values)
            {
                var grid = GetGrid(mapsDir, m);
                if (mapsDir != null && grid == null)
                {
                    mapStatus[m.Id] = $"SIN ARCHIVO ({m.FileName})";
                    missing.Add($"{MapLabel(maps, m.Id)} -> '{m.FileName}'");
                }
                else
                {
                    mapStatus[m.Id] = grid == null ? "sin revisar" : $"OK {grid.Width}x{grid.Height}";
                }
            }
            if (missing.Count > 0)
            {
                AddFinding("mapping", "Mapas sin archivo", FindingSeverity.Alto,
                    $"{missing.Count} mapas de cq_map no tienen su archivo en Maps",
                    "MsgServer no puede cargar esas casillas: nadie puede entrar a esos mapas.",
                    Examples(missing), "Copiar el .DMap del cliente a MsgServer\\bin\\...\\Maps o corregir cq_map.file_name.");
            }
            return Task.FromResult((missing.Count == 0, $"{maps.Count} mapas, {missing.Count} sin archivo"));
        });

        // ---------- 2) Portales (auditoría completa) ----------
        var portalAudits = new List<PortalAudit>();
        await RunSimpleCaseAsync("mapping", "Portales: origen y destino", () =>
        {
            var srcMissing = new List<string>();
            var targetMissing = new List<string>();
            var targetMapMissing = new List<string>();
            var arriveBlocked = new List<string>();
            var entranceMissing = new List<string>();

            foreach (var pw in passways)
            {
                maps.TryGetValue(pw.SourceMap, out var src);
                maps.TryGetValue(pw.ArriveMap, out var dst);
                var srcGrid = GetGrid(mapsDir, src);
                var dstGrid = pw.TargetFound ? GetGrid(mapsDir, dst) : null;
                string label = $"#{pw.Id} {MapLabel(maps, pw.SourceMap)} [portal {pw.SourceIndex}] -> {MapLabel(maps, pw.TargetMap)} [{pw.TargetPortalIndex}]";

                (int X, int Y)? entrance = null, stand = null;
                if (srcGrid != null && srcGrid.PortalEntrances().TryGetValue(pw.SourceIndex, out var e))
                {
                    entrance = e;
                    stand = srcGrid.FindStandable(e.X, e.Y, 2) ?? e;
                }

                string status;
                if (src == null) { status = "Mapa origen no existe"; srcMissing.Add(label); }
                else if (!pw.TargetFound) { status = "Sin destino en cq_portal"; targetMissing.Add(label); }
                else if (dst == null || (mapsDir != null && dstGrid == null)) { status = "Mapa destino no existe"; targetMapMissing.Add(label); }
                else if (dstGrid != null && dstGrid.FindStandable(pw.ArriveX, pw.ArriveY, 1) == null && !dstGrid.IsWalkable(pw.ArriveX, pw.ArriveY))
                { status = $"Llega dentro de una pared ({pw.ArriveX},{pw.ArriveY})"; arriveBlocked.Add($"{label} llega a ({pw.ArriveX},{pw.ArriveY})"); }
                else if (srcGrid != null && entrance == null) { status = "Sin uso (el mapa no tiene ese portal)"; entranceMissing.Add(label); }
                else status = "OK";

                portalAudits.Add(new PortalAudit(pw, status, entrance, stand));
            }

            // Casillas de portal dibujadas en el mapa que no tienen fila en cq_passway: el servidor manda a Twin City.
            // Solo es grave si un jugador puede llegar a ese mapa (Twin City o destino de algún portal que funciona).
            var reachable = new HashSet<uint>(portalAudits.Where(a => a.Status == "OK").Select(a => a.Pw.ArriveMap)) { 1002 };
            var orphans = new List<string>();
            var orphansIsolated = new List<string>();
            foreach (var m in maps.Values)
            {
                var grid = GetGrid(mapsDir, m);
                if (grid == null) continue;
                foreach (var (idx, pos) in grid.PortalEntrances())
                {
                    if (!passways.Any(p => p.SourceMap == m.Id && p.SourceIndex == idx))
                        (reachable.Contains(m.Id) ? orphans : orphansIsolated).Add($"{MapLabel(maps, m.Id)} portal {idx} en ({pos.X},{pos.Y})");
                }
            }

            Report(srcMissing, FindingSeverity.Medio, "Portales en mapas que no existen",
                "cq_passway apunta desde un mapa que no está en cq_map; el servidor los ignora al arrancar.",
                "Borrar esas filas de cq_passway o crear el mapa.");
            Report(targetMissing, FindingSeverity.Alto, "Portales sin punto de llegada",
                "No hay fila en cq_portal para (passway_mapid, passway_mapportal); el servidor no carga el portal y manda al jugador a Twin City.",
                "Agregar la fila en cq_portal o corregir passway_mapportal.");
            Report(targetMapMissing, FindingSeverity.Alto, "Portales hacia mapas que no existen",
                "El destino del portal es un mapa que no está en cq_map o no tiene archivo.",
                "Crear el mapa o cambiar el destino del portal.");
            Report(arriveBlocked, FindingSeverity.Alto, "Portales que dejan al jugador dentro de una pared",
                "La coordenada de llegada (cq_portal.portal_x/y) no es caminable en el mapa destino.",
                "Mover portal_x/portal_y a una casilla caminable.");
            Report(entranceMissing, FindingSeverity.Info, "Portales de la BD que el mapa no dibuja",
                "cq_passway tiene el portal, pero el mapa no tiene casillas de portal con ese índice (tampoco el del cliente, p. ej. Twin City 0/1/4/5/6). Son filas sobrantes: no afectan al jugador.",
                "Nada urgente. Se pueden borrar de cq_passway si se quiere limpiar.");
            Report(orphans, FindingSeverity.Alto, "Portales visibles sin destino",
                "El mapa tiene casillas de portal con un índice que no está en cq_passway. Al pisarlas el servidor registra 'Portal idx not found' y manda al jugador a Twin City.",
                "Agregar la fila en cq_passway para ese mapa e índice.");
            Report(orphansIsolated, FindingSeverity.Info, "Portales sin destino en mapas aislados",
                "Mismo caso, pero en mapas a los que ningún portal que funcione lleva (eventos, instancias o mapas sin uso). Solo importan si se entra por NPC o comando.",
                "Revisar solo si ese mapa se usa en algún evento.");

            int broken = portalAudits.Count(a => a.Status != "OK" && !a.Status.StartsWith("Sin uso")) + orphans.Count;
            _mappingOrphans = orphans.Concat(orphansIsolated.Select(o => o + " (mapa aislado)")).ToList();
            return Task.FromResult((broken == 0, $"{passways.Count} portales: {portalAudits.Count(a => a.Status == "OK")} OK, {broken} con problemas"));
        });

        // ---------- 3) Bosses (auditoría completa) ----------
        var bossAudits = new List<BossAudit>();
        await RunSimpleCaseAsync("mapping", "Bosses: dónde aparecen", () =>
        {
            var badMap = new List<string>();
            var badArea = new List<string>();
            foreach (var b in bossSpawns)
            {
                maps.TryGetValue(b.MapId, out var m);
                var grid = GetGrid(mapsDir, m);
                string label = $"{b.MonsterName} (tipo {b.MonsterType}, nv {b.Level}) gen #{b.GeneratorId} en {MapLabel(maps, b.MapId)} zona ({b.BoundX},{b.BoundY}) {b.BoundW}x{b.BoundH}";
                (int X, int Y)? stand = null;
                string status;
                if (m == null || (mapsDir != null && grid == null)) { status = "Mapa no existe"; badMap.Add(label); }
                else if (grid != null && grid.CountWalkable(b.BoundX, b.BoundY, b.BoundW, b.BoundH) == 0) { status = "Zona sin casillas caminables"; badArea.Add(label); }
                else
                {
                    status = "OK";
                    int cx = b.BoundX + b.BoundW / 2, cy = b.BoundY + b.BoundH / 2;
                    stand = grid?.FindStandable(cx, cy, Math.Max(b.BoundW, b.BoundH) / 2 + 6) ?? (cx, cy);
                }
                bossAudits.Add(new BossAudit(b, status, stand));
            }

            var noSpawn = bossTypes.Where(t => !bossSpawns.Any(s => s.MonsterType == t.Id))
                .Select(t => $"{t.Name} (tipo {t.Id}, nv {t.Level})").ToList();
            _mappingBossesWithoutSpawn = noSpawn;

            Report(badMap, FindingSeverity.Alto, "Bosses en mapas que no existen",
                "cq_generator pone al boss en un mapa que no está en cq_map o no tiene archivo: nunca aparece.",
                "Corregir cq_generator.mapid.");
            Report(badArea, FindingSeverity.Medio, "Bosses con zona de aparición bloqueada",
                "Ninguna casilla de la zona del generador es caminable; el boss no puede aparecer.",
                "Corregir bound_x/bound_y/bound_cx/bound_cy en cq_generator.");
            if (noSpawn.Count > 0)
                Log($"[mapping] {noSpawn.Count} bosses sin generador fijo (pueden salir por eventos o scripts): {string.Join(", ", noSpawn.Take(8))}");

            return Task.FromResult((badMap.Count + badArea.Count == 0,
                $"{bossTypes.Count} tipos de boss, {bossSpawns.Count} spawns: {badMap.Count + badArea.Count} con problemas, {noSpawn.Count} sin generador fijo"));
        });

        // ---------- 4) Portales en vivo (en cadena, caminando como un jugador) ----------
        _mappingMapsDir = mapsDir;
        var liveResults = new Dictionary<uint, string>();
        var order = PickPortalSample(portalAudits, 0);
        int limit = livePortals <= 0 ? order.Count : Math.Min(livePortals, order.Count);
        var tested = new HashSet<uint>();
        var noPlacement = new HashSet<uint>(); // mapas que no guardan posición: solo se llega cruzando portales
        while (tested.Count < limit && !ct.IsCancellationRequested)
        {
            await EnsureConnectedWorldAsync(bot, charId, resetDbIfOffline: false, ct);

            // Primero un portal del mapa donde ya está el bot (así llega a tiendas, minas, etc.);
            // si no queda ninguno, reaparece junto al siguiente de la lista.
            var here = order.Where(a => !tested.Contains(a.Pw.Id) && SameMap(maps, bot.State.MapId, a.Pw.SourceMap))
                .OrderBy(a => Math.Max(Math.Abs(a.Entrance!.Value.X - bot.State.MapX), Math.Abs(a.Entrance!.Value.Y - bot.State.MapY)))
                .FirstOrDefault();
            bool needPlacement = here == null;
            var audit = here ?? order.FirstOrDefault(a => !tested.Contains(a.Pw.Id) && !noPlacement.Contains(a.Pw.SourceMap));
            if (audit == null) break;
            tested.Add(audit.Pw.Id);

            var pw = audit.Pw;
            SetPhase($"Mapeo: cruzando portal {tested.Count}/{limit}");
            string name = $"Portal {MapLabel(maps, pw.SourceMap)} #{pw.SourceIndex} -> {MapLabel(maps, pw.ArriveMap)}";
            await RunSimpleCaseAsync("mapping", name, async () =>
            {
                var (ok, summary) = await CrossPortalLiveAsync(bot, charId, repo, maps, audit, needPlacement, ct);
                liveResults[pw.Id] = summary;
                return (ok, summary);
            });

            if (needPlacement && liveResults.TryGetValue(pw.Id, out var res) && res.StartsWith("Omitido: al entrar"))
            {
                // No cuenta: quizá se llega a ese mapa más adelante cruzando otro portal.
                noPlacement.Add(pw.SourceMap);
                tested.Remove(pw.Id);
                liveResults.Remove(pw.Id);
                order.Remove(audit);
                order.Add(audit);
                if (order.All(a => tested.Contains(a.Pw.Id) || noPlacement.Contains(a.Pw.SourceMap))
                    && !order.Any(a => !tested.Contains(a.Pw.Id) && SameMap(maps, bot.State.MapId, a.Pw.SourceMap)))
                    break;
            }
        }

        // ---------- 5) Bosses en vivo ----------
        var bossLive = new Dictionary<uint, string>();
        var bossSample = bossAudits.Where(b => b.Status == "OK" && b.Stand != null)
            .GroupBy(b => b.Spawn.MonsterType).Select(g => g.First())
            .Take(Math.Max(0, liveBosses)).ToList();
        int n = 0;
        foreach (var audit in bossSample)
        {
            if (ct.IsCancellationRequested) break;
            n++;
            SetPhase($"Mapeo: visitando boss {n}/{bossSample.Count}");
            var b = audit.Spawn;
            await RunSimpleCaseAsync("mapping", $"Boss {b.MonsterName} en {MapLabel(maps, b.MapId)}", async () =>
            {
                var (ok, summary) = await VisitBossLiveAsync(bot, charId, repo, maps, audit, ct);
                bossLive[b.GeneratorId] = summary;
                return (ok, summary);
            });
        }

        // Volver a Twin City para el resto de la corrida.
        await bot.DisconnectAsync();
        await Task.Delay(1500, CancellationToken.None);
        await repo.SetCharacterPositionAsync(charId, 1002, 430, 378, CancellationToken.None);

        SaveMappingReport(maps, mapStatus, portalAudits, liveResults, bossAudits, bossLive);
    }

    private List<string> _mappingOrphans = [];
    private string? _mappingMapsDir;
    private List<string> _mappingBossesWithoutSpawn = [];

    private void Report(List<string> items, FindingSeverity severity, string title, string description, string repro)
    {
        if (items.Count == 0) return;
        AddFinding("mapping", title, severity, $"{items.Count} {char.ToLower(title[0])}{title[1..]}", description, Examples(items), repro);
    }

    private static string Examples(List<string> items) =>
        string.Join(" | ", items.Take(MaxExamples)) + (items.Count > MaxExamples ? $" | … y {items.Count - MaxExamples} más (ver mapeo_*.md)" : string.Empty);

    /// <summary>Muestra repartida entre mapas, empezando por Twin City (1002) para poder verlo desde el juego.</summary>
    private static List<PortalAudit> PickPortalSample(List<PortalAudit> audits, int count)
    {
        var usable = audits.Where(a => a.Status == "OK" && a.Entrance != null && a.Stand != null).ToList();
        var byMap = usable.GroupBy(a => a.Pw.SourceMap)
            .OrderBy(g => g.Key == 1002 ? 0 : 1).ThenBy(g => g.Key)
            .Select(g => new Queue<PortalAudit>(g)).ToList();
        var pick = new List<PortalAudit>();
        int limit = count <= 0 ? usable.Count : count;
        while (pick.Count < limit && byMap.Any(q => q.Count > 0))
            foreach (var q in byMap)
                if (q.Count > 0 && pick.Count < limit) pick.Add(q.Dequeue());
        return pick;
    }

    /// <summary>Coloca al bot (desconectado) en una casilla, entra al juego y comprueba que llegó a ese mapa.</summary>
    private async Task<(bool Ok, string Error)> PlaceBotAsync(ConquerBotClient bot, uint charId, QaWorldRepository repo,
        Dictionary<uint, MapRow> maps, uint mapId, int x, int y, CancellationToken ct)
    {
        await bot.DisconnectAsync();
        await Task.Delay(1500, ct); // MsgServer guarda la posición al desconectar; esperamos para no pisarla
        await repo.SetCharacterPositionAsync(charId, mapId, x, y, ct);
        await EnsureConnectedWorldAsync(bot, charId, resetDbIfOffline: false, ct);
        await Task.Delay(500, ct);
        if (!SameMap(maps, bot.State.MapId, mapId))
            return (false, $"al entrar el servidor lo dejó en {MapLabel(maps, bot.State.MapId)} ({bot.State.MapX},{bot.State.MapY}); ese mapa no guarda la posición");
        return (true, string.Empty);
    }

    private MapRow? FindMap(Dictionary<uint, MapRow> maps, uint seen) =>
        maps.TryGetValue(seen, out var m) ? m : maps.Values.FirstOrDefault(r => r.MapDoc == seen);

    /// <summary>Camina a saltos hasta una casilla del portal. Devuelve null si llegó, o el motivo si no.</summary>
    private async Task<string?> WalkToPortalAsync(ConquerBotClient bot, MapGrid grid, int portalIndex, CancellationToken ct)
    {
        if (grid.PortalIndexAt(bot.State.MapX, bot.State.MapY) == portalIndex)
            return null;
        var path = grid.FindJumpPathToPortal(bot.State.MapX, bot.State.MapY, portalIndex);
        if (path == null)
            return $"no hay camino a pie desde ({bot.State.MapX},{bot.State.MapY})";

        int pause = _demoMode ? 400 : 220;
        foreach (var wp in path)
        {
            ushort fromX = bot.State.MapX, fromY = bot.State.MapY;
            var jump = new MsgAction(bot.State.CharacterId, (ushort)wp.X, (ushort)wp.Y, GeneralActionType.JUMP) { X = fromX, Y = fromY };
            await bot.SendPacketAsync(jump, ct);
            await bot.WaitAndDrainAsync(pause, ct);
            if (!bot.IsConnected)
                return $"el servidor cortó la conexión al saltar a ({wp.X},{wp.Y})";
            if (bot.State.MapX != wp.X || bot.State.MapY != wp.Y)
                return $"el servidor rechazó el salto a ({wp.X},{wp.Y}); quedó en ({bot.State.MapX},{bot.State.MapY})";
        }
        return null;
    }

    private async Task<(bool Ok, string Summary)> CrossPortalLiveAsync(ConquerBotClient bot, uint charId, QaWorldRepository repo,
        Dictionary<uint, MapRow> maps, PortalAudit audit, bool needPlacement, CancellationToken ct)
    {
        var pw = audit.Pw;
        if (needPlacement)
        {
            var stand = audit.Stand!.Value;
            var placed = await PlaceBotAsync(bot, charId, repo, maps, pw.SourceMap, stand.X, stand.Y, ct);
            if (!placed.Ok)
                return (true, $"Omitido: {placed.Error}");
        }

        var grid = GetGrid(_mappingMapsDir, FindMap(maps, pw.SourceMap));
        if (grid == null)
            return (true, "Omitido: sin archivo de mapa");

        string? walkError = await WalkToPortalAsync(bot, grid, pw.SourceIndex, ct);
        if (walkError != null)
        {
            Log($"[mapping] Portal #{pw.Id}: no se pudo llegar caminando ({walkError}).");
            return (true, $"Omitido: {walkError}");
        }

        ushort px = bot.State.MapX, py = bot.State.MapY;
        bot.DrainEvents();
        _logWatcher.ResetCursor();
        await bot.SendPacketAsync(new MsgAction(bot.State.CharacterId, px, py, GeneralActionType.USE_PORTAL), ct);
        await bot.WaitAndDrainAsync(1500, ct);
        var logs = _logWatcher.ReadNewInterestingLines();

        uint seenMap = bot.State.MapId;
        int dist = Math.Max(Math.Abs(bot.State.MapX - pw.ArriveX), Math.Abs(bot.State.MapY - pw.ArriveY));
        string got = $"{MapLabel(maps, seenMap)} ({bot.State.MapX},{bot.State.MapY})";
        string expected = $"{MapLabel(maps, pw.ArriveMap)} ({pw.ArriveX},{pw.ArriveY})";

        if (!bot.IsConnected)
        {
            AddFinding("mapping", $"Portal #{pw.Id}", FindingSeverity.Alto,
                $"Cruzar el portal {pw.SourceIndex} de {MapLabel(maps, pw.SourceMap)} desconecta al jugador",
                "El bot estaba parado sobre la casilla del portal y el servidor cerró la conexión al usarlo.",
                $"Casilla ({px},{py}). {bot.LastDisconnectReason} {string.Join(" ", logs.Take(2))}",
                $"Ir a {MapLabel(maps, pw.SourceMap)} ({px},{py}) y cruzar el portal.");
            return (false, $"Desconectado al cruzar (esperado {expected})");
        }

        if (SameMap(maps, seenMap, pw.ArriveMap) && dist <= 3)
            return (true, $"Llegó a {got}");

        AddFinding("mapping", $"Portal #{pw.Id}", FindingSeverity.Alto,
            $"El portal {pw.SourceIndex} de {MapLabel(maps, pw.SourceMap)} no lleva a donde dice la BD",
            "El bot cruzó el portal y apareció en otro lugar.",
            $"Esperado {expected}, llegó a {got}. {string.Join(" ", logs.Take(2))}",
            $"Ir a {MapLabel(maps, pw.SourceMap)} ({px},{py}) y cruzar el portal.");
        return (false, $"Esperado {expected}, llegó a {got}");
    }

    private async Task<(bool Ok, string Summary)> VisitBossLiveAsync(ConquerBotClient bot, uint charId, QaWorldRepository repo,
        Dictionary<uint, MapRow> maps, BossAudit audit, CancellationToken ct)
    {
        var b = audit.Spawn;
        var stand = audit.Stand!.Value;
        var placed = await PlaceBotAsync(bot, charId, repo, maps, b.MapId, stand.X, stand.Y, ct);
        if (!placed.Ok)
            return (true, $"Omitido: {placed.Error}");

        await bot.WaitAndDrainAsync(2500, ct);
        var match = bot.State.SeenEntities.Values.FirstOrDefault(e =>
            e.Name.Equals(b.MonsterName, StringComparison.OrdinalIgnoreCase)
            || (b.Lookface != 0 && e.Mesh % 10000 == b.Lookface % 10000));
        int others = bot.State.SeenEntities.Count;

        if (!string.IsNullOrEmpty(match.Name) || match.Mesh != 0)
            return (true, $"Visto en ({match.X},{match.Y})");

        return (true, $"No está en pantalla ahora (respawn {b.RestSecs}s, {others} entidades vistas). Puede estar muerto o en espera.");
    }

    private void SaveMappingReport(Dictionary<uint, MapRow> maps, Dictionary<uint, string> mapStatus,
        List<PortalAudit> portals, Dictionary<uint, string> portalLive, List<BossAudit> bosses, Dictionary<uint, string> bossLive)
    {
        try
        {
            string dir = Path.Combine(_repoRoot, "Tools", "QaBot", "reports");
            Directory.CreateDirectory(dir);
            var md = new StringBuilder();
            md.AppendLine($"# Mapeo del servidor — corrida {_runId}");
            md.AppendLine();
            md.AppendLine($"- Mapas: {maps.Count} ({mapStatus.Values.Count(s => s.StartsWith("SIN"))} sin archivo)");
            md.AppendLine($"- Portales: {portals.Count} ({portals.Count(p => p.Status == "OK")} OK) + {_mappingOrphans.Count} casillas de portal sin destino");
            md.AppendLine($"- Portales probados en vivo: {portalLive.Count}");
            md.AppendLine($"- Spawns de boss: {bosses.Count} ({bosses.Count(b => b.Status == "OK")} OK), bosses sin generador fijo: {_mappingBossesWithoutSpawn.Count}");
            md.AppendLine();

            md.AppendLine("## Portales");
            md.AppendLine("| # | Origen | Portal | Destino | Llegada | Estado | En vivo |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var p in portals.OrderBy(p => p.Status == "OK").ThenBy(p => p.Pw.SourceMap))
            {
                portalLive.TryGetValue(p.Pw.Id, out var live);
                md.AppendLine($"| {p.Pw.Id} | {MapLabel(maps, p.Pw.SourceMap)} | {p.Pw.SourceIndex}{(p.Entrance is { } e ? $" ({e.X},{e.Y})" : "")} | {MapLabel(maps, p.Pw.TargetMap)} [{p.Pw.TargetPortalIndex}] | ({p.Pw.ArriveX},{p.Pw.ArriveY}) | {p.Status} | {live} |");
            }
            if (_mappingOrphans.Count > 0)
            {
                md.AppendLine();
                md.AppendLine("### Casillas de portal sin destino (mandan a Twin City)");
                foreach (var o in _mappingOrphans) md.AppendLine($"- {o}");
            }

            md.AppendLine();
            md.AppendLine("## Bosses");
            md.AppendLine("| Boss | Nivel | Mapa | Zona | Máx. | Respawn | Estado | En vivo |");
            md.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var b in bosses)
            {
                bossLive.TryGetValue(b.Spawn.GeneratorId, out var live);
                var s = b.Spawn;
                md.AppendLine($"| {s.MonsterName} ({s.MonsterType}) | {s.Level} | {MapLabel(maps, s.MapId)} | ({s.BoundX},{s.BoundY}) {s.BoundW}x{s.BoundH} | {s.MaxNpc} | {s.RestSecs}s | {b.Status} | {live} |");
            }
            if (_mappingBossesWithoutSpawn.Count > 0)
            {
                md.AppendLine();
                md.AppendLine("### Bosses sin generador fijo (salen por evento/script o no salen)");
                foreach (var o in _mappingBossesWithoutSpawn) md.AppendLine($"- {o}");
            }

            md.AppendLine();
            md.AppendLine("## Mapas");
            md.AppendLine("| Id | Nombre | Archivo | Estado |");
            md.AppendLine("|---|---|---|---|");
            foreach (var m in maps.Values.OrderBy(m => m.Id))
                md.AppendLine($"| {m.Id} | {m.Name} | {m.FileName} | {mapStatus.GetValueOrDefault(m.Id, "")} |");

            string path = Path.Combine(dir, $"mapeo_{_runId}.md");
            File.WriteAllText(path, md.ToString(), Encoding.UTF8);
            Log($"[mapping] Informe de mapeo guardado: {path}");
        }
        catch (Exception ex)
        {
            Log($"[mapping] No se pudo guardar el informe de mapeo: {ex.Message}");
        }
    }
}
