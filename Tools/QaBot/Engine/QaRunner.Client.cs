using System.Text;
using System.Text.RegularExpressions;
using QaBot.Db;

namespace QaBot.Engine;

/// <summary>
/// Suite "client": compara los archivos del cliente (ini\GameMap.dat, ini\Shop.dat y la carpeta map)
/// con lo que tiene el servidor (cq_map, cq_goods, cq_itemtype). No usa al bot.
/// </summary>
public sealed partial class QaRunner
{
    private sealed record ClientMapEntry(uint Id, string Path, uint Puzzle);

    private sealed record ClientShop(uint Id, string Name, uint MoneyType, List<uint> Items);

    private static string? FindClientDir()
    {
        var candidates = new List<string>();
        var env = Environment.GetEnvironmentVariable("QA_CLIENT_DIR");
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env);
        candidates.Add(@"C:\Juegos\Cliente_limpio");
        return candidates.FirstOrDefault(d => File.Exists(System.IO.Path.Combine(d, "ini", "GameMap.dat")));
    }

    /// <summary>ini\GameMap.dat: int cantidad; por registro: uint id, uint largo, texto ASCII, uint puzzle.</summary>
    private static Dictionary<uint, ClientMapEntry> ReadClientGameMap(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var result = new Dictionary<uint, ClientMapEntry>();
        if (bytes.Length < 4) return result;
        int count = BitConverter.ToInt32(bytes, 0);
        int o = 4;
        for (int i = 0; i < count; i++)
        {
            if (o + 8 > bytes.Length) break;
            uint id = BitConverter.ToUInt32(bytes, o);
            int len = (int)BitConverter.ToUInt32(bytes, o + 4);
            o += 8;
            if (len < 0 || o + len + 4 > bytes.Length) break;
            string path = Encoding.Latin1.GetString(bytes, o, len);
            o += len;
            uint puzzle = BitConverter.ToUInt32(bytes, o);
            o += 4;
            result[id] = new ClientMapEntry(id, path, puzzle);
        }
        return result;
    }

    /// <summary>ini\Shop.dat: texto con secciones [ShopN] (ID, Name, MoneyType, ItemAmount, Item0..).</summary>
    private static List<ClientShop> ReadClientShops(string file)
    {
        var shops = new List<ClientShop>();
        ClientShop? cur = null;
        foreach (var raw in File.ReadAllLines(file, Encoding.Latin1))
        {
            var line = raw.Trim();
            if (Regex.IsMatch(line, @"^\[Shop\d+\]$", RegexOptions.IgnoreCase))
            {
                cur = new ClientShop(0, "", 0, []);
                shops.Add(cur);
                continue;
            }
            if (cur == null) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();
            int idx = shops.Count - 1;
            if (key.Equals("ID", StringComparison.OrdinalIgnoreCase) && uint.TryParse(val, out var id))
                shops[idx] = cur = cur with { Id = id };
            else if (key.Equals("Name", StringComparison.OrdinalIgnoreCase))
                shops[idx] = cur = cur with { Name = val };
            else if (key.Equals("MoneyType", StringComparison.OrdinalIgnoreCase) && uint.TryParse(val, out var mt))
                shops[idx] = cur = cur with { MoneyType = mt };
            else if (Regex.IsMatch(key, @"^Item\d+$", RegexOptions.IgnoreCase) && uint.TryParse(val, out var it))
                cur.Items.Add(it);
        }
        return shops;
    }

    private static string StemOf(string path)
    {
        string p = path.Replace('\\', '/');
        return System.IO.Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
    }

    private void ReportClient(List<string> items, FindingSeverity severity, string title, string description, string repro)
    {
        if (items.Count == 0) return;
        AddFinding("client", title, severity, $"{items.Count} {char.ToLower(title[0])}{title[1..]}", description,
            string.Join(" | ", items.Take(MaxExamples)) + (items.Count > MaxExamples ? $" | … y {items.Count - MaxExamples} más" : string.Empty),
            repro);
    }

    private async Task RunClientSuiteAsync(CancellationToken ct)
    {
        SetPhase("Suite: Cliente vs servidor");
        string? clientDir = FindClientDir();

        await RunSimpleCaseAsync("client", "Cliente: carpeta y archivos", () =>
        {
            if (clientDir == null)
            {
                AddFinding("client", "Carpeta del cliente", FindingSeverity.Info,
                    "No se encontró el cliente (ini\\GameMap.dat)",
                    "Sin el cliente no se puede comparar con el servidor.",
                    "Se buscó en la variable QA_CLIENT_DIR y en C:\\Juegos\\Cliente_limpio",
                    "Definir QA_CLIENT_DIR con la carpeta del cliente y volver a correr la suite.");
                return Task.FromResult((false, "Cliente no encontrado"));
            }
            return Task.FromResult((true, clientDir));
        });
        if (clientDir == null) return;

        var repo = new QaWorldRepository(_db.Settings);
        var maps = await repo.FetchMapsAsync(ct);
        var passways = await repo.FetchPasswaysAsync(ct);
        var goods = await repo.FetchGoodsAsync(ct);
        var itemIds = await repo.FetchItemTypeIdsAsync(ct);

        // ---------- Mapas: GameMap.dat vs cq_map ----------
        var clientMaps = ReadClientGameMap(System.IO.Path.Combine(clientDir, "ini", "GameMap.dat"));
        await RunSimpleCaseAsync("client", "Mapas: GameMap.dat del cliente vs cq_map", () =>
        {
            var usedTargets = passways.Select(p => p.TargetMap).ToHashSet();
            var usedSources = passways.Select(p => p.SourceMap).ToHashSet();

            var missingReach = new List<string>();
            var missingOther = new List<string>();
            var wrongFile = new List<string>();
            var noFile = new List<string>();

            var mapDict = maps.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var m in maps.OrderBy(m => m.Id))
            {
                uint doc = m.MapDoc != 0 ? m.MapDoc : m.Id;
                string label = $"{m.Id} {MapLabel(mapDict, m.Id)}".Trim();
                if (!clientMaps.TryGetValue(doc, out var entry))
                {
                    var text = $"{label} (doc {doc})";
                    if (usedTargets.Contains(m.Id) || usedSources.Contains(m.Id)) missingReach.Add(text);
                    else missingOther.Add(text);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(m.FileName) && StemOf(m.FileName) != StemOf(entry.Path))
                    wrongFile.Add($"{label}: servidor '{m.FileName}' / cliente '{entry.Path}'");

                string rel = entry.Path.Replace('/', System.IO.Path.DirectorySeparatorChar);
                string full = System.IO.Path.Combine(clientDir, rel);
                string dmap = System.IO.Path.ChangeExtension(full, ".DMap");
                if (!File.Exists(full) && !File.Exists(dmap))
                    noFile.Add($"{label}: falta '{entry.Path}' en el cliente");
            }

            ReportClient(missingReach, FindingSeverity.Alto, "Mapas del servidor que el cliente no conoce",
                "El servidor manda al jugador a un mapa cuyo mapdoc no está en ini\\GameMap.dat del cliente: el cliente no puede cargarlo (pantalla negra o desconexión).",
                "Agregar el mapdoc a GameMap.dat del cliente (con su .7z/.DMap) o corregir cq_map.mapdoc.");
            ReportClient(missingOther, FindingSeverity.Info, "Mapas del servidor sin uso que el cliente no conoce",
                "Ningún portal usa esos mapas, solo importan si entras por comando o NPC.",
                "Nada urgente.");
            ReportClient(wrongFile, FindingSeverity.Medio, "Mapas con archivo distinto en cliente y servidor",
                "Servidor y cliente cargan un mapa diferente para el mismo mapdoc: las casillas caminables y portales no coinciden con lo que ve el jugador.",
                "Usar el mismo archivo en cq_map.file_name y en ini\\GameMap.dat.");
            ReportClient(noFile, FindingSeverity.Medio, "Mapas listados en GameMap.dat sin archivo en el cliente",
                "GameMap.dat apunta a un archivo que no está en la carpeta del cliente.",
                "Copiar el archivo del mapa a la carpeta map\\map del cliente.");

            int bad = missingReach.Count + wrongFile.Count + noFile.Count;
            var serverDocs = maps.Select(m => m.MapDoc != 0 ? m.MapDoc : m.Id).ToHashSet();
            int clientOnly = clientMaps.Keys.Count(k => !serverDocs.Contains(k));
            return Task.FromResult((bad == 0,
                $"{maps.Count} mapas del servidor, {clientMaps.Count} en el cliente ({clientOnly} solo del cliente); problemas: {bad}"));
        });

        // ---------- Tiendas: Shop.dat vs cq_goods ----------
        string shopFile = System.IO.Path.Combine(clientDir, "ini", "Shop.dat");
        await RunSimpleCaseAsync("client", "Tiendas: Shop.dat del cliente vs cq_goods", () =>
        {
            if (!File.Exists(shopFile))
                return Task.FromResult((true, "Shop.dat no existe en el cliente (se omite)"));

            var shops = ReadClientShops(shopFile);
            var dbByNpc = goods.GroupBy(g => g.OwnerId).ToDictionary(g => g.Key, g => g.ToList());

            var clientOnlyItems = new List<string>();   // el cliente la muestra, el servidor no la vende
            var serverOnlyItems = new List<string>();   // el servidor la vende, el cliente no la lista
            var moneyMismatch = new List<string>();
            var shopsNoGoods = new List<string>();
            var unknownItem = new List<string>();

            foreach (var s in shops)
            {
                if (!dbByNpc.TryGetValue(s.Id, out var rows))
                {
                    shopsNoGoods.Add($"{s.Id} {s.Name} ({s.Items.Count} items)");
                    continue;
                }
                var dbItems = rows.Select(r => r.ItemType).ToHashSet();
                var cliItems = s.Items.ToHashSet();
                foreach (var it in cliItems.Where(i => !dbItems.Contains(i)).Take(50))
                    clientOnlyItems.Add($"tienda {s.Id} {s.Name}: item {it}");
                foreach (var it in dbItems.Where(i => !cliItems.Contains(i)).Take(50))
                    serverOnlyItems.Add($"tienda {s.Id} {s.Name}: item {it}");
                var types = rows.Select(r => r.MoneyType).Distinct().ToList();
                if (types.Count != 1 || types[0] != s.MoneyType)
                    moneyMismatch.Add($"tienda {s.Id} {s.Name}: cliente MoneyType={s.MoneyType}, servidor={string.Join("/", types)}");
            }

            foreach (var g in goods.Where(g => !itemIds.Contains(g.ItemType)).Take(100))
                unknownItem.Add($"tienda {g.OwnerId}: item {g.ItemType} no existe en cq_itemtype");

            ReportClient(clientOnlyItems, FindingSeverity.Alto, "Items que el cliente muestra y el servidor no vende",
                "El jugador ve el item en la tienda, pero el servidor responde que no existe en esa tienda: el clic en comprar no hace nada.",
                "Agregar el item a cq_goods para esa tienda o quitarlo de ini\\Shop.dat.");
            ReportClient(serverOnlyItems, FindingSeverity.Medio, "Items que el servidor vende y el cliente no lista",
                "El servidor tiene el item en cq_goods pero la ventana de la tienda del cliente no lo muestra.",
                "Agregarlo a ini\\Shop.dat del cliente o quitarlo de cq_goods.");
            ReportClient(moneyMismatch, FindingSeverity.Medio, "Tiendas con tipo de moneda distinto",
                "El cliente muestra los precios en una moneda y el servidor cobra en otra.",
                "Igualar MoneyType en Shop.dat y cq_goods.moneytype.");
            ReportClient(unknownItem, FindingSeverity.Alto, "Items de cq_goods que no existen en cq_itemtype",
                "El servidor no puede vender un item que no tiene definición: la compra falla.",
                "Corregir el itemtype en cq_goods o crear el item en cq_itemtype.");
            ReportClient(shopsNoGoods, FindingSeverity.Medio, "Tiendas del cliente sin mercancía en el servidor",
                "El cliente tiene la tienda en Shop.dat, pero cq_goods no tiene filas para ese NPC.",
                "Agregar las filas en cq_goods para ese NPC.");

            var cliIds = shops.Select(s => s.Id).ToHashSet();
            int dbOnlyShops = dbByNpc.Keys.Count(k => !cliIds.Contains(k));
            int bad = clientOnlyItems.Count + unknownItem.Count + moneyMismatch.Count + shopsNoGoods.Count;
            return Task.FromResult((bad == 0,
                $"{shops.Count} tiendas en el cliente, {dbByNpc.Count} en cq_goods ({dbOnlyShops} solo del servidor); problemas graves: {bad}, items solo del servidor: {serverOnlyItems.Count}"));
        });
    }
}
