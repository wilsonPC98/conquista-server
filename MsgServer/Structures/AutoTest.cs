// FoxConquer5517 - /autotest (solo PM): el personaje recorre solo las pruebas de portales/zonas
// mientras el jugador observa la interfaz del cliente. Usa los manejadores reales (JUMP / USE_PORTAL).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MsgServer.Network.GameServer.Handlers;
using MsgServer.Structures.Entities;
using MsgServer.Structures.Interfaces;
using MsgServer.Structures.World;
using ServerCore.Common;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;

namespace MsgServer.Structures
{
    public static class AutoTest
    {
        private static readonly ConcurrentDictionary<uint, bool> Running = new ConcurrentDictionary<uint, bool>();
        private static readonly uint[] DefaultMaps = { 1002, 1077, 2055, 2054, 1999, 1217, 7003 };
        private const int StepDelayMs = 450;

        public static void Handle(Character me, string args)
        {
            args = (args ?? "").Trim();
            if (args == "stop")
            {
                Running[me.Identity] = false;
                Say(me, "[AUTOTEST] Deteniendo...");
                return;
            }
            if (Running.TryGetValue(me.Identity, out bool on) && on)
            {
                Say(me, "[AUTOTEST] Ya esta corriendo. Usa /autotest stop para detenerlo.");
                return;
            }
            var maps = new List<uint>();
            foreach (var p in args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (uint.TryParse(p, out uint id)) maps.Add(id);
            if (maps.Count == 0) maps.AddRange(DefaultMaps);

            Running[me.Identity] = true;
            Task.Run(async () =>
            {
                try { await RunAsync(me, maps); }
                catch (Exception ex) { Say(me, "[AUTOTEST] Error: " + ex.Message); try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { } }
                finally { Running[me.Identity] = false; }
            });
        }

        [ThreadStatic] private static bool _injecting;

        /// <summary>Mensaje persistente en la ventana de chat + copia en gmlog/autotest.</summary>
        private static void Say(Character me, string text)
        {
            me.Send(text, ChatTone.TALK);
            try { ServerKernel.Log.SaveLog(text, true, "autotest", LogType.MESSAGE); } catch { }
        }

        /// <summary>True si el personaje esta en autotest y el paquete NO lo inyecta el propio autotest.</summary>
        public static bool Blocks(Character me)
        {
            return !_injecting && Running.TryGetValue(me.Identity, out bool on) && on;
        }

        private static void Inject(Character me, MsgAction msg)
        {
            _injecting = true;
            try { Handlers.HandleAction(me.Owner, msg); }
            finally { _injecting = false; }
        }

        private static bool Active(Character me) { return me.Owner != null && Running.TryGetValue(me.Identity, out bool on) && on; }

        private static async Task RunAsync(Character me, List<uint> maps)
        {
            uint homeMap = me.MapIdentity; ushort homeX = me.MapX, homeY = me.MapY;
            int ok = 0, fail = 0, skip = 0;
            Say(me, "[AUTOTEST] Inicio: mapas " + string.Join(", ", maps) + ". /autotest stop para parar.");

            foreach (uint mapId in maps)
            {
                if (!Active(me)) break;
                if (!ServerKernel.Maps.TryGetValue(mapId, out Map map) || (!map.Loaded && !map.Load()))
                {
                    Say(me, $"[AUTOTEST] Mapa {mapId}: no existe/no carga -> SALTADA");
                    skip++;
                    continue;
                }

                // Punto de llegada del mapa: cualquier passway que apunte aqui.
                var all = ServerKernel.Maps.Values.SelectMany(m => m.Portals.Values).ToList();
                var arrival = all.FirstOrDefault(p => p.PortalMap == mapId);
                var mine = map.Portals.Values.Where(p => p.PasswayMap == mapId)
                    .GroupBy(p => p.PasswayIndex).Select(g => g.First()).OrderBy(p => p.PasswayIndex).ToList();

                if (arrival == null)
                {
                    Say(me, $"[AUTOTEST] Mapa {mapId}: sin punto de llegada en cq_portal -> SALTADA");
                    skip++;
                    continue;
                }

                // Zona LavaBeast: solo comprobar que el mapa deja pararse y mostrar monstruos cercanos.
                if (mapId == 2055)
                {
                    await Teleport(me, 90, 262, mapId);
                    await Task.Delay(StepDelayMs * 2);
                    bool inMap = me.MapIdentity == mapId;
                    int mobs = me.Map.GameObjects.Values.Count(o => o is Monster
                        && Calculations.InScreen(o.MapX, o.MapY, me.MapX, me.MapY));
                    Report(me, inMap, $"2055 zona LavaBeast (90,262): en mapa={inMap}, monstruos en pantalla={mobs}", ref ok, ref fail);
                }

                if (mine.Count == 0)
                {
                    Say(me, $"[AUTOTEST] Mapa {mapId}: sin portales de salida definidos (info)");
                    continue;
                }

                // Casillas de cada portal y puntos de llegada candidatos (el mapa puede tener zonas aisladas).
                var tiles = new Dictionary<int, List<(int X, int Y)>>();
                for (int tx = 1; tx < map.Width; tx++)
                    for (int ty = 1; ty < map.Height; ty++)
                    {
                        var tt = map[tx, ty];
                        if (tt.Access != TileType.PORTAL) continue;
                        if (!tiles.TryGetValue(tt.Index, out var lst)) tiles[tt.Index] = lst = new List<(int, int)>();
                        lst.Add((tx, ty));
                    }
                var arrivals = all.Where(p => p.PortalMap == mapId).Select(p => ((int)p.PortalX, (int)p.PortaLy)).Distinct().ToList();

                int n = 0;
                foreach (var pw in mine)
                {
                    if (!Active(me)) break;
                    n++;
                    string label = $"mapa {mapId} portal {pw.PasswayIndex} -> {pw.PortalMap} ({n}/{mine.Count})";
                    try
                    {
                        if (!tiles.TryGetValue((int)pw.PasswayIndex, out var pts) || pts.Count == 0)
                        { Say(me, $"[AUTOTEST] {label}: el portal no esta dibujado en el mapa (info)"); skip++; continue; }

                        // Elegir la llegada mas cercana desde la que exista camino.
                        var ordered = arrivals.OrderBy(a => pts.Min(t => Math.Max(Math.Abs(t.X - a.Item1), Math.Abs(t.Y - a.Item2)))).Take(10).ToList();
                        (int X, int Y)? start = null;
                        foreach (var a in ordered)
                            if (FindJumpPath(map, a.Item1, a.Item2, (int)pw.PasswayIndex, 150000) != null) { start = (a.Item1, a.Item2); break; }
                        if (start == null) { Say(me, $"[AUTOTEST] {label}: SIN CAMINO desde ninguna llegada (info)"); skip++; continue; }

                        await Teleport(me, (ushort)start.Value.X, (ushort)start.Value.Y, mapId);
                        await Task.Delay(StepDelayMs);
                        if (me.MapIdentity != mapId) { Report(me, false, label + ": no pude entrar al mapa", ref ok, ref fail); continue; }

                        var path = FindJumpPath(me.Map, me.MapX, me.MapY, (int)pw.PasswayIndex, 150000);
                        if (path == null) { Say(me, $"[AUTOTEST] {label}: SIN CAMINO tras aparecer en {me.MapX},{me.MapY} (info)"); skip++; continue; }

                        bool pathOk = true;
                        foreach (var step in path)
                        {
                            if (!Active(me)) break;
                            if (!Calculations.InScreen((ushort)step.X, (ushort)step.Y, me.MapX, me.MapY))
                            { pathOk = false; Report(me, false, label + $": salto fuera de rango desde {me.MapX},{me.MapY} hacia {step.X},{step.Y}", ref ok, ref fail); break; }
                            var jump = new MsgAction(me.Identity, (ushort)step.X, (ushort)step.Y, GeneralActionType.JUMP);
                            jump.X = me.MapX; jump.Y = me.MapY;
                            Inject(me, jump);
                            await Task.Delay(StepDelayMs);
                            if (me.MapX != step.X || me.MapY != step.Y)
                            { pathOk = false; Report(me, false, label + $": el servidor rechazo el salto a {step.X},{step.Y} (estoy en {me.MapX},{me.MapY})", ref ok, ref fail); break; }
                        }
                        if (!Active(me)) break;
                        if (!pathOk) continue;

                        var use = new MsgAction(me.Identity, me.MapX, me.MapY, GeneralActionType.USE_PORTAL);
                        use.X = me.MapX; use.Y = me.MapY;
                        Inject(me, use);
                        await Task.Delay(StepDelayMs * 3);
                        bool good = me.MapIdentity == pw.PortalMap;
                        Report(me, good, label + (good ? "" : $" (termine en mapa {me.MapIdentity} {me.MapX},{me.MapY})"), ref ok, ref fail);
                    }
                    catch (Exception ex)
                    {
                        Report(me, false, label + ": excepcion " + ex.Message, ref ok, ref fail);
                        try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { }
                    }
                }
            }

            await Teleport(me, homeX, homeY, homeMap);
            await Task.Delay(700);
            // Re-enviar NPCs/jugadores del mapa de origen (el cliente los pierde al cambiar de mapa).
            me.Screen.Clear();
            me.Screen.LoadSurroundings();
            Say(me, $"[AUTOTEST] FIN: OK={ok} FALLO={fail} SALTADAS={skip}. Volviste a donde estabas.");
        }

        private static void Report(Character me, bool good, string text, ref int ok, ref int fail)
        {
            if (good) ok++; else fail++;
            Say(me, "[AUTOTEST] " + (good ? "OK: " : "FALLO: ") + text);
        }

        private static Task Teleport(Character me, ushort x, ushort y, uint map)
        {
            me.ChangeMap(x, y, map);
            return Task.CompletedTask;
        }

        private static bool Walkable(Map m, int x, int y)
        {
            if (x < 1 || y < 1 || x >= m.Width || y >= m.Height) return false;
            return m[x, y].Access > TileType.MONSTER;
        }

        /// <summary>BFS por casillas y compresion en saltos (maximo 8) validos para el servidor.</summary>
        private static List<(int X, int Y)> FindJumpPath(Map m, int sx, int sy, int portalIdx, int maxNodes = 400000)
        {
            int w = m.Width, h = m.Height;
            var parent = new Dictionary<int, int>();
            int start = sy * w + sx;
            parent[start] = -1;
            var q = new Queue<int>();
            q.Enqueue(start);
            int goal = -1, visited = 0;
            while (q.Count > 0 && visited++ < maxNodes)
            {
                int k = q.Dequeue();
                int x = k % w, y = k / w;
                var t = m[x, y];
                if (t.Access == TileType.PORTAL && t.Index == portalIdx) { goal = k; break; }
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if (!Walkable(m, nx, ny)) continue;
                        int nk = ny * w + nx;
                        if (parent.ContainsKey(nk)) continue;
                        if (!Calculations.WithinElevation(m[nx, ny].Elevation, t.Elevation)) continue;
                        parent[nk] = k;
                        q.Enqueue(nk);
                    }
            }
            if (goal < 0) return null;

            var steps = new List<(int X, int Y)>();
            for (int k = goal; k != -1; k = parent[k]) steps.Add((k % w, k / w));
            steps.Reverse();

            var jumps = new List<(int X, int Y)>();
            int i = 0;
            while (i < steps.Count - 1)
            {
                int best = i + 1;
                for (int j = steps.Count - 1; j > i + 1; j--)
                {
                    var a = steps[i]; var b = steps[j];
                    int dist = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                    if (dist <= 8 && LineOk(m, a, b)) { best = j; break; }
                }
                jumps.Add(steps[best]);
                i = best;
            }
            return jumps;
        }

        private static bool LineOk(Map m, (int X, int Y) a, (int X, int Y) b)
        {
            int dist = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
            if (dist == 0) return true;
            int dX = b.X - a.X, dY = b.Y - a.Y;
            for (int i = 1; i <= dist; i++)
            {
                int x = a.X + (int)((double)(i * dX) / dist);
                int y = a.Y + (int)((double)(i * dY) / dist);
                if (!Walkable(m, x, y)) return false;
            }
            return m.SampleElevation(dist, (ushort)a.X, (ushort)a.Y, dX, dY, m[a.X, a.Y].Elevation);
        }
    }
}
