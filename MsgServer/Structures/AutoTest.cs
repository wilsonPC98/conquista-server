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
using MsgServer.Structures.Items;
using MsgServer.Structures.World;
using ServerCore.Common;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;

namespace MsgServer.Structures
{
    public static partial class AutoTest
    {
        private static readonly ConcurrentDictionary<uint, bool> Running = new ConcurrentDictionary<uint, bool>();
        private static readonly uint[] DefaultMaps = { 1002, 1077, 2055, 2054, 1999, 1217, 7003 };
        private static int StepDelayMs = 450;      // /autotest all x1 lo baja a 100 (cada mapa ~0.3 s)
        private static int BoothShowTicks = 10;    // x500 ms que se muestra la venta del puesto (x1: 1 = 0.5 s)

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
            if (args == "all" || args.StartsWith("all "))
            {
                Running[me.Identity] = true;
                string filter = args.Length > 3 ? args.Substring(4).Trim() : "";
                Task.Run(async () =>
                {
                    try { await RunAllAsync(me, filter); }
                    catch (Exception ex) { Say(me, "[AUTOTEST] Error all: " + ex.Message); try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { } }
                    finally { Running[me.Identity] = false; }
                });
                return;
            }
            if (args == "booth")
            {
                Running[me.Identity] = true;
                Task.Run(async () =>
                {
                    try { await RunBoothAsync(me); }
                    catch (Exception ex) { Say(me, "[AUTOTEST] Error booth: " + ex.Message); try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { } }
                    finally { Running[me.Identity] = false; }
                });
                return;
            }
            if (args == "mall")
            {
                Running[me.Identity] = true;
                Task.Run(async () =>
                {
                    try { await RunMallAsync(me); }
                    catch (Exception ex) { Say(me, "[AUTOTEST] Error mall: " + ex.Message); try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { } }
                    finally { Running[me.Identity] = false; }
                });
                return;
            }
            if (args == "shop")
            {
                Running[me.Identity] = true;
                Task.Run(async () =>
                {
                    try { await RunShopAsync(me); }
                    catch (Exception ex) { Say(me, "[AUTOTEST] Error tienda: " + ex.Message); try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { } }
                    finally { Running[me.Identity] = false; }
                });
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

        private static bool Active(Character me) { return me.Owner != null && me.Map != null && Running.TryGetValue(me.Identity, out bool on) && on; }

        private static readonly ConcurrentDictionary<uint, DateTime> LastHold = new ConcurrentDictionary<uint, DateTime>();

        /// <summary>Movimiento del cliente bloqueado por el autotest: se le corrige la posicion (Kickback) para que no se desincronice.</summary>
        public static void HoldInPlace(Character me)
        {
            try
            {
                if (me == null || me.Map == null) return;
                DateTime now = DateTime.Now;
                if (LastHold.TryGetValue(me.Identity, out DateTime last) && (now - last).TotalMilliseconds < 250) return;
                LastHold[me.Identity] = now;
                me.Kickback(me.MapX, me.MapY);
            }
            catch { }
        }

        /// <summary>Uso de item pedido por el CLIENTE durante el autotest: se bloquea y se anota.</summary>
        public static bool BlockClientItem(Character me, uint itemId)
        {
            if (me == null || !Blocks(me)) return false;
            string what = itemId.ToString();
            try { if (me.Inventory.Items.TryGetValue(itemId, out Item it)) what = it.Type + " " + it.Itemtype.Name; } catch { }
            try { ServerKernel.Log.SaveLog("[AUTOTEST] Bloqueado: el cliente intento usar el item " + what + " durante la prueba", true, "autotest", LogType.MESSAGE); } catch { }
            return true;
        }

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

                        me.Elevation = me.Map[me.MapX, me.MapY].Elevation;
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

        /// <summary>/bag: cuenta lo que el servidor cree que hay en la bolsa y lo vuelca al log autotest.</summary>
        public static void Bag(Character me, bool purge = false)
        {
            var items = me.Inventory.Items.Values.ToList();
            Say(me, $"[BAG] El servidor cuenta {items.Count} items en la bolsa (maximo 40). Libres segun servidor: {me.Inventory.RemainingSpace()}");
            foreach (var g in items.GroupBy(i => i.Type).OrderByDescending(g => g.Count()))
            {
                string name = ServerKernel.Itemtype.TryGetValue(g.Key, out var it) ? it.Name : "?";
                try { ServerKernel.Log.SaveLog($"[BAG] tipo {g.Key} {name} x{g.Count()} posiciones={string.Join(",", g.Select(i => (int)i.Position).Distinct())}", true, "autotest", LogType.MESSAGE); } catch { }
            }
            Say(me, "[BAG] Detalle por tipo guardado en el log del servidor (syslog/autotest).");

            if (!ClientItems.Available)
            { Say(me, "[BAG] No pude leer el itemtype.dat del cliente (C:\\Juegos\\Cliente_limpio\\ini); no se puede saber que items no se ven."); return; }
            var hidden = items.Where(i => !ClientItems.Known(i.Type)).ToList();
            Say(me, $"[BAG] Items que tu cliente NO conoce (no se dibujan, no se pueden tirar/vender/borrar): {hidden.Count}");
            foreach (var g in hidden.GroupBy(i => i.Type))
            {
                string nm = ServerKernel.Itemtype.TryGetValue(g.Key, out var it2) ? it2.Name : "?";
                try { ServerKernel.Log.SaveLog($"[BAG] OCULTO tipo {g.Key} {nm} x{g.Count()}", true, "autotest", LogType.MESSAGE); } catch { }
            }
            if (hidden.Count == 0) return;
            if (!purge) { Say(me, "[BAG] Escribe /bag purge para borrar de la bolsa solo esos items ocultos."); return; }
            int removed = 0;
            foreach (var h in hidden) if (me.Inventory.Remove(h.Identity)) removed++;
            Say(me, $"[BAG] Borrados {removed} items ocultos. Libres ahora: {me.Inventory.RemainingSpace()}");
        }

        /// <summary>/clearbag: borra de la bolsa todo lo que NO es equipamiento. /clearequip: borra solo el equipamiento de la bolsa.</summary>
        public static void ClearBag(Character me, bool equipment)
        {
            var targets = me.Inventory.Items.Values.Where(i => i.IsEquipment() == equipment).ToList();
            int removed = 0;
            foreach (var t in targets) if (me.Inventory.Remove(t.Identity)) removed++;
            Say(me, equipment
                ? $"[BAG] /clearequip: borrados {removed} equipamientos de la bolsa. Libres: {me.Inventory.RemainingSpace()}"
                : $"[BAG] /clearbag: borrados {removed} items que no son equipamiento. Libres: {me.Inventory.RemainingSpace()}");
        }

        /// <summary>/autotest shop: compra cada pergamino de mapa del Shopping Mall (2888), lo usa y restaura los CPs.</summary>
        private static async Task RunShopAsync(Character me)
        {
            Say(me, "[AUTOTEST] Tienda: inicio. Se restauran tus CPs al terminar y se borran los items de prueba.");
            Bag(me);
            uint startEmoney = me.Emoney;
            uint homeMap = me.MapIdentity; ushort homeX = me.MapX, homeY = me.MapY;
            int ok = 0, fail = 0, skip = 0;

            var scrolls = ServerKernel.Goods.Values
                .Where(g => g.OwnerIdentity == 2888 && g.Itemtype >= 1060020 && g.Itemtype <= 1060039)
                .Select(g => g.Itemtype).Distinct().OrderBy(t => t).ToList();
            if (scrolls.Count == 0)
                Say(me, "[AUTOTEST] Tienda: no hay pergaminos 10600xx en cq_goods del Shopping Mall (2888). Ese es el problema: el servidor no vende lo que el cliente muestra.");

            foreach (uint type in scrolls)
            {
                if (!Active(me)) break;
                string name = ServerKernel.Itemtype.TryGetValue(type, out var it) ? it.Name : "?";
                string label = $"compra {type} {name}";
                try
                {
                    if (me.Inventory.RemainingSpace() <= 0)
                    { Report(me, false, label + $": bolsa llena segun el servidor ({me.Inventory.Items.Count} items)", ref ok, ref fail); continue; }

                    uint before = me.Emoney;
                    int countBefore = me.Inventory.Items.Values.Count(i => i.Type == type);
                    var buy = new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = type, Param2 = 1, Param4 = 1 };
                    Handlers.HandleItem(me, buy);
                    await Task.Delay(500);

                    uint paid = before >= me.Emoney ? before - me.Emoney : 0;
                    var got = me.Inventory.Items.Values.Where(i => i.Type == type).ToList();
                    if (paid > 0 && got.Count <= countBefore)
                    { Report(me, false, label + $": COBRO {paid} CPs y NO llego el item", ref ok, ref fail); continue; }
                    if (got.Count <= countBefore)
                    { Report(me, false, label + ": no cobro ni entrego nada (compra ignorada, ver log)", ref ok, ref fail); continue; }

                    var item = got.Last();
                    uint mapBefore = me.MapIdentity;
                    var use = new MsgItem { Identity = item.Identity, Action = ItemAction.USE, Param1 = 0 };
                    Handlers.HandleItem(me, use);
                    await Task.Delay(1200);
                    bool moved = me.MapIdentity != mapBefore || me.MapX != homeX || me.MapY != homeY;
                    uint idAct = item.Itemtype.IdAction;
                    string why = moved ? "" : (idAct == 0 ? " (NO teletransporto: el item no tiene accion, cq_itemtype.action=0)"
                        : !ServerKernel.GameActions.ContainsKey(idAct) ? $" (NO teletransporto: la accion {idAct} NO existe en cq_action)"
                        : $" (NO teletransporto: la accion {idAct} existe pero no movio al personaje)");
                    Report(me, moved, label + $": cobro {paid} CPs, item recibido, usado -> mapa {me.MapIdentity} ({me.MapX},{me.MapY})" + why, ref ok, ref fail);

                    // limpiar y volver
                    foreach (var left in me.Inventory.Items.Values.Where(i => i.Type == type).ToList())
                        me.Inventory.Remove(left.Identity);
                    await Teleport(me, homeX, homeY, homeMap);
                    await Task.Delay(StepDelayMs * 2);
                }
                catch (Exception ex)
                {
                    Report(me, false, label + ": excepcion " + ex.Message, ref ok, ref fail);
                    try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { }
                }
            }

            // Shopping Rush (455 guerrero / 456 monje / 457 ninja): tiendas de CPs. El cliente envia Param4=0 (como plata),
            // igual que en el juego real: el servidor debe cobrar en CPs y entregar el item.
            foreach (uint shopId in new uint[] { 455, 456, 457 })
            {
                if (!Active(me)) break;
                string label = $"Shopping Rush {shopId}";
                try
                {
                    var goodsList = ServerKernel.Goods.Values.Where(g => g.OwnerIdentity == shopId).Select(g => g.Itemtype).Distinct().OrderBy(t => t).Take(2).ToList();
                    if (goodsList.Count == 0) { Report(me, false, label + ": no tiene articulos en cq_goods", ref ok, ref fail); continue; }
                    GameNpc npc = null; Map npcMap = null;
                    foreach (var m in ServerKernel.Maps.Values)
                        if (m.GameObjects.TryGetValue(shopId, out var o) && o is GameNpc gn) { npc = gn; npcMap = m; break; }
                    if (npc == null) { Report(me, false, label + ": el NPC no existe en ningun mapa", ref ok, ref fail); continue; }
                    await Teleport(me, (ushort)(npc.MapX + 1), npc.MapY, npcMap.Identity);
                    await Task.Delay(StepDelayMs * 2);
                    foreach (uint type in goodsList)
                    {
                        string nm = ServerKernel.Itemtype.TryGetValue(type, out var itn) ? itn.Name : "?";
                        if (me.Inventory.RemainingSpace() <= 0) { Report(me, false, label + $" {type} {nm}: bolsa llena", ref ok, ref fail); continue; }
                        if (me.Emoney < 1000000) me.Emoney = 1000000; // CPs de prueba, se restauran al final
                        uint cpBefore = me.Emoney;
                        int cBefore = me.Inventory.Items.Values.Count(i => i.Type == type);
                        Handlers.HandleItem(me, new MsgItem { Identity = shopId, Action = ItemAction.BUY, Param1 = type, Param2 = 1, Param4 = 0 });
                        await Task.Delay(500);
                        uint paid = cpBefore >= me.Emoney ? cpBefore - me.Emoney : 0;
                        bool got = me.Inventory.Items.Values.Count(i => i.Type == type) > cBefore;
                        Report(me, got && paid > 0, label + $" compra {type} {nm}: cobro {paid} CPs, item {(got ? "recibido en la bolsa" : "NO recibido")}", ref ok, ref fail);
                        foreach (var left in me.Inventory.Items.Values.Where(i => i.Type == type).ToList())
                            me.Inventory.Remove(left.Identity);
                    }
                }
                catch (Exception ex)
                {
                    Report(me, false, label + ": excepcion " + ex.Message, ref ok, ref fail);
                    try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { }
                }
            }

            me.Emoney = startEmoney;

            // Tiendas de NPC (oro): cada pergamino 10600xx vendido en cq_goods por un NPC distinto del Mall.
            uint startSilver = me.Silver;
            var npcGoods = ServerKernel.Goods.Values
                .Where(g => g.OwnerIdentity != 2888 && g.OwnerIdentity != 6000 && g.Itemtype >= 1060020 && g.Itemtype <= 1060024)
                .GroupBy(g => new { g.OwnerIdentity, g.Itemtype }).Select(g => g.Key).OrderBy(k => k.OwnerIdentity).ToList();
            foreach (var sg in npcGoods)
            {
                if (!Active(me)) break;
                string nm = ServerKernel.Itemtype.TryGetValue(sg.Itemtype, out var itn) ? itn.Name : "?";
                string label = $"NPC tienda {sg.OwnerIdentity} vende {sg.Itemtype} {nm}";
                try
                {
                    GameNpc npc = null; Map npcMap = null;
                    foreach (var m in ServerKernel.Maps.Values)
                        if (m.GameObjects.TryGetValue(sg.OwnerIdentity, out var o) && o is GameNpc gn) { npc = gn; npcMap = m; break; }
                    if (npc == null) { Say(me, $"[AUTOTEST] {label}: el NPC no existe en ningun mapa (info)"); skip++; continue; }
                    if (me.Inventory.RemainingSpace() <= 0) { Report(me, false, label + ": bolsa llena", ref ok, ref fail); continue; }

                    await Teleport(me, (ushort)(npc.MapX + 1), npc.MapY, npcMap.Identity);
                    await Task.Delay(StepDelayMs * 2);
                    uint sBefore = me.Silver;
                    int cBefore = me.Inventory.Items.Values.Count(i => i.Type == sg.Itemtype);
                    Handlers.HandleItem(me, new MsgItem { Identity = sg.OwnerIdentity, Action = ItemAction.BUY, Param1 = sg.Itemtype, Param2 = 1, Param4 = 0 });
                    await Task.Delay(500);
                    uint paid = sBefore >= me.Silver ? sBefore - me.Silver : 0;
                    bool got = me.Inventory.Items.Values.Count(i => i.Type == sg.Itemtype) > cBefore;
                    Report(me, got && paid > 0, label + $" en mapa {npcMap.Identity}: cobro {paid} oro, item {(got ? "recibido" : "NO recibido")}", ref ok, ref fail);
                    foreach (var left in me.Inventory.Items.Values.Where(i => i.Type == sg.Itemtype).ToList())
                        me.Inventory.Remove(left.Identity);
                }
                catch (Exception ex)
                {
                    Report(me, false, label + ": excepcion " + ex.Message, ref ok, ref fail);
                    try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { }
                }
            }
            me.Silver = startSilver;

            await Teleport(me, homeX, homeY, homeMap);
            await Task.Delay(700);
            me.Screen.Clear();
            me.Screen.LoadSurroundings();
            Say(me, $"[AUTOTEST] TIENDA FIN: OK={ok} FALLO={fail} SALTADAS={skip}. CPs y oro restaurados (CPs {startEmoney}).");
        }

        private static int StackOf(Character me, uint type)
        {
            return me.Inventory.Items.Values.Where(i => i.Type == type).Sum(i => (int)i.StackAmount);
        }

        private static void RemoveNew(Character me, HashSet<uint> keep)
        {
            foreach (var i in me.Inventory.Items.Values.Where(i => !keep.Contains(i.Identity)).ToList())
                me.Inventory.Remove(i.Identity);
        }

        /// <summary>/autotest mall: simula las compras manuales de TODO el Shopping Mall (2888): 1 unidad, cantidad maxima y bolsa llena.</summary>
        private static async Task RunMallAsync(Character me)
        {
            Say(me, "[AUTOTEST] Mall: inicio. Compra cada item del Mall (1 unidad, pila maxima y bolsa llena). Tus items no se tocan; CPs se restauran al final.");
            uint startEmoney = me.Emoney;
            int ok = 0, fail = 0, skip = 0;
            var keep = new HashSet<uint>(me.Inventory.Items.Keys);
            int free0 = me.Inventory.RemainingSpace();
            if (free0 < 2)
            {
                Say(me, $"[AUTOTEST] Mall: necesito al menos 2 casillas libres en la bolsa (hay {free0}). Usa /clearbag y repite.");
                return;
            }

            try
            {
                me.Emoney = 1000000000;
                var types = ServerKernel.Goods.Values.Where(g => g.OwnerIdentity == 2888).Select(g => g.Itemtype).Distinct().OrderBy(t => t).ToList();
                Say(me, $"[AUTOTEST] Mall: {types.Count} items distintos en cq_goods de la tienda 2888.");

                foreach (uint type in types)
                {
                    if (!Active(me)) break;
                    if (!ServerKernel.Itemtype.TryGetValue(type, out var it)) { Say(me, $"[AUTOTEST] item {type}: no existe en cq_itemtype (info)"); skip++; continue; }
                    string label = $"{type} {it.Name}";
                    try
                    {
                        // A) 1 unidad
                        uint cpBefore = me.Emoney; int sBefore = StackOf(me, type);
                        Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = type, Param2 = 1, Param4 = 1 });
                        await Task.Delay(30);
                        uint paid = cpBefore - me.Emoney; int got = StackOf(me, type) - sBefore;
                        bool good = got == 1 && paid == it.EmoneyPrice;
                        Report(me, good, $"{label} x1: precio {it.EmoneyPrice}, cobro {paid}, recibidos {got}" + (good ? "" : (got == 0 && paid == 0 ? " (compra ignorada)" : got == 0 ? " (COBRO SIN ITEM)" : " (cantidad/precio incorrectos)")), ref ok, ref fail);
                        RemoveNew(me, keep);

                        // B0) cantidades que ofrece el cliente (2, 5, 10, Max = las casillas libres) como compra real
                        uint stack0 = it.StackLimit > 1 ? it.StackLimit : 1u;
                        var qtys = new SortedSet<uint> { 2, 5, 10 };
                        qtys.Add((uint)me.Inventory.RemainingSpace() * stack0);
                        foreach (uint q in qtys)
                        {
                            if ((q + stack0 - 1) / stack0 > (uint)me.Inventory.RemainingSpace()) continue;
                            cpBefore = me.Emoney; sBefore = StackOf(me, type);
                            Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = type, Param2 = q, Param4 = 1 });
                            paid = cpBefore - me.Emoney; got = StackOf(me, type) - sBefore;
                            long exp = (long)it.EmoneyPrice * q;
                            if (got == q && paid == exp) { ok++; }
                            else Report(me, false, $"{label} cantidad {q}: esperado cobro {exp}, cobro {paid}, recibidos {got}", ref ok, ref fail);
                            RemoveNew(me, keep);
                        }

                        // B) cantidad maxima de pila
                        uint stack = it.StackLimit > 1 ? it.StackLimit : 1u;
                        if (stack > 1)
                        {
                            cpBefore = me.Emoney; sBefore = StackOf(me, type);
                            Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = type, Param2 = stack, Param4 = 1 });
                            await Task.Delay(30);
                            paid = cpBefore - me.Emoney; got = StackOf(me, type) - sBefore;
                            long expected = (long)it.EmoneyPrice * stack;
                            good = got == stack && paid == expected;
                            Report(me, good, $"{label} MAXIMO x{stack}: esperado cobro {expected}, cobro {paid}, recibidos {got}" + (good ? "" : (got == 0 && paid == 0 ? " (compra ignorada)" : got == 0 ? " (COBRO SIN ITEM)" : " (cantidad/precio incorrectos)")), ref ok, ref fail);
                            RemoveNew(me, keep);
                        }
                    }
                    catch (Exception ex)
                    {
                        Report(me, false, label + ": excepcion " + ex.Message, ref ok, ref fail);
                        try { ServerKernel.Log.SaveLog(ex.ToString(), true, "autotest", LogType.EXCEPTION); } catch { }
                        RemoveNew(me, keep);
                    }
                }

                // C) Bolsa llena: llenar hasta 40 con un item barato no apilable y verificar que otra compra se rechaza sin cobrar.
                if (Active(me))
                {
                    uint filler = types.Where(t => ServerKernel.Itemtype.TryGetValue(t, out var f) && f.StackLimit <= 1 && f.EmoneyPrice > 0)
                        .OrderBy(t => ServerKernel.Itemtype[t].EmoneyPrice).FirstOrDefault();
                    uint stackable = types.FirstOrDefault(t => ServerKernel.Itemtype.TryGetValue(t, out var f) && f.StackLimit > 1 && f.EmoneyPrice > 0);
                    if (filler == 0) { Say(me, "[AUTOTEST] Mall: no hay item no apilable para llenar la bolsa (info)"); skip++; }
                    else
                    {
                        int guard = 0;
                        while (me.Inventory.RemainingSpace() > 0 && guard++ < 60)
                        {
                            int c = me.Inventory.Items.Count;
                            Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = filler, Param2 = 1, Param4 = 1 });
                            if (me.Inventory.Items.Count == c) break;
                        }
                        Report(me, me.Inventory.Items.Count == 40, $"llenar bolsa comprando {filler} {ServerKernel.Itemtype[filler].Name}: quedaron {me.Inventory.Items.Count}/40 casillas", ref ok, ref fail);

                        foreach (uint t in new[] { filler, stackable }.Where(t => t != 0))
                        {
                            uint cpBefore = me.Emoney; int cnt = me.Inventory.Items.Count;
                            Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = t, Param2 = 1, Param4 = 1 });
                            await Task.Delay(30);
                            bool good = me.Emoney == cpBefore && me.Inventory.Items.Count == cnt;
                            Report(me, good, $"bolsa llena, comprar {t} {ServerKernel.Itemtype[t].Name}: " + (good ? "rechazado sin cobrar" : $"COBRO {cpBefore - me.Emoney} CPs o cambio la bolsa ({cnt}->{me.Inventory.Items.Count})"), ref ok, ref fail);
                        }
                        RemoveNew(me, keep);

                        // D) con 1 sola casilla libre: pila maxima debe entrar entera
                        if (stackable != 0 && Active(me))
                        {
                            var st = ServerKernel.Itemtype[stackable];
                            while (me.Inventory.RemainingSpace() > 1)
                            {
                                int c = me.Inventory.Items.Count;
                                Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = filler, Param2 = 1, Param4 = 1 });
                                if (me.Inventory.Items.Count == c) break;
                            }
                            uint cpBefore = me.Emoney; int sBefore = StackOf(me, stackable);
                            Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = stackable, Param2 = st.StackLimit, Param4 = 1 });
                            await Task.Delay(30);
                            int got = StackOf(me, stackable) - sBefore;
                            bool good = got == st.StackLimit && cpBefore - me.Emoney == (long)st.EmoneyPrice * st.StackLimit;
                            Report(me, good, $"1 casilla libre, comprar {stackable} {st.Name} x{st.StackLimit}: recibidos {got}, cobro {cpBefore - me.Emoney}", ref ok, ref fail);
                            RemoveNew(me, keep);
                        }
                    }
                }
            }
            finally
            {
                RemoveNew(me, keep);
                me.Emoney = startEmoney;
            }
            Say(me, $"[AUTOTEST] MALL FIN: OK={ok} FALLO={fail} SALTADAS={skip}. CPs restaurados ({startEmoney}) y items de prueba borrados.");
        }

        /// <summary>Sale del estado de vendedor y levanta al personaje (para el y para quienes lo ven).</summary>
        public static void LeaveBooth(Character me)
        {
            me.Booth.ForceStand();
            var stand = new MsgAction(me.Identity, (uint)EntityAction.STAND, me.MapX, me.MapY, GeneralActionType.CHANGE_ACTION);
            me.Send(stand);
            try { me.Screen.Send(stand, true); } catch { }
            try { me.Screen.RefreshSpawnForObservers(); } catch { }
        }

        private static GameNpc PickFlag(Map map, Random rnd, uint exceptId)
        {
            var all = map.GameObjects.Values.OfType<GameNpc>().ToList();
            var flags = all.Where(n => n.NpcKind == 16 && !n.Vending && n.Identity != exceptId).ToList();
            if (flags.Count == 0)
                ServerKernel.Log.SaveLog($"[BOOTH] mapa {map.Identity}: objetos={map.GameObjects.Count}, GameNpc={all.Count}, tipo16={all.Count(n => n.NpcKind == 16)}, vendiendo={all.Count(n => n.NpcKind == 16 && n.Vending)}", true, "autotest", LogType.MESSAGE);
            return flags.Count == 0 ? null : flags[rnd.Next(flags.Count)];
        }

        private static async Task<bool> OpenBoothAsync(Character me, GameNpc flag, uint mapId)
        {
            await Teleport(me, (ushort)(flag.MapX + 2), flag.MapY, mapId);
            await Task.Delay(StepDelayMs * 2);
            // Lo mismo que manda el cliente al hacer clic en un puesto: 111 (crear), luego 79 y 81 (sentarse).
            Inject(me, new MsgAction(me.Identity, flag.Identity, (ushort)(flag.MapX + 3), flag.MapY, GeneralActionType.CREATE_BOOTH));
            await Task.Delay(300);
            if (me.Booth == null || !me.Booth.Vending) return false;
            Inject(me, new MsgAction(me.Identity, (uint)EntityAction.SIT, me.MapX, me.MapY, GeneralActionType.CHANGE_ACTION));
            await Task.Delay(300);
            return true;
        }

        /// <summary>/autotest booth: abre un puesto al azar del mercado, vende un item, lo deja por comando y luego por "clic fuera + aceptar".</summary>
        private static async Task RunBoothAsync(Character me)
        {
            Say(me, "[AUTOTEST] Puesto: inicio. Se usa un puesto libre al azar del mercado (mapa 1036); tus items no se pierden.");
            const uint MarketMap = 1036;
            uint homeMap = me.MapIdentity; ushort homeX = me.MapX, homeY = me.MapY;
            uint startEmoney = me.Emoney;
            int ok = 0, fail = 0;
            var keep = new HashSet<uint>(me.Inventory.Items.Keys);
            var rnd = new Random();
            Item bought = null;

            try
            {
                if (!ServerKernel.Maps.TryGetValue(MarketMap, out var market) || market == null)
                { Report(me, false, "el mapa del mercado 1036 no esta cargado en el servidor", ref ok, ref fail); return; }

                // 1) item a vender: uno al azar de la bolsa; si no hay, comprar uno al azar del Mall
                Item toSell = me.Inventory.Items.Values.Where(i => i.CanBeSold && !i.IsLocked()).OrderBy(_ => rnd.Next()).FirstOrDefault();
                if (toSell == null)
                {
                    me.Emoney = 1000000000;
                    var cands = ServerKernel.Goods.Values.Where(g => g.OwnerIdentity == 2888 && ServerKernel.Itemtype.TryGetValue(g.Itemtype, out var t) && t.Monopoly == 0 && t.EmoneyPrice > 0)
                        .Select(g => g.Itemtype).Distinct().OrderBy(_ => rnd.Next()).Take(15).ToList();
                    foreach (uint t in cands)
                    {
                        if (me.Inventory.IsFull) break;
                        Handlers.HandleItem(me, new MsgItem { Identity = 2888, Action = ItemAction.BUY, Param1 = t, Param2 = 1, Param4 = 1 });
                        var nw = me.Inventory.Items.Values.FirstOrDefault(i => !keep.Contains(i.Identity) && i.Type == t);
                        if (nw != null && nw.CanBeSold) { toSell = nw; bought = nw; break; }
                        RemoveNew(me, keep);
                    }
                    me.Emoney = startEmoney;
                    if (toSell == null) { Report(me, false, "no pude conseguir un item vendible (bolsa vacia y el Mall no dio ninguno)", ref ok, ref fail); return; }
                    Say(me, $"[AUTOTEST] Puesto: la bolsa no tenia nada vendible; compre al azar {toSell.Itemtype.Name} del Mall.");
                }
                string itemName = toSell.Itemtype.Name;

                uint lastFlag = 0;
                for (int round = 1; round <= 2 && Active(me); round++)
                {
                    string how = round == 1 ? "dejar el puesto con el COMANDO" : "dejar el puesto con CLIC FUERA + ACEPTAR (simulado)";
                    Say(me, $"[AUTOTEST] --- Ronda {round}: {how} ---");

                    var flag = PickFlag(market, rnd, lastFlag);
                    if (flag == null) { Report(me, false, "no hay puestos libres (ShopFlag) en el mercado", ref ok, ref fail); break; }
                    lastFlag = flag.Identity;

                    // 2) abrir puesto
                    bool opened = await OpenBoothAsync(me, flag, MarketMap);
                    Report(me, opened && me.Action == EntityAction.SIT, $"abrir puesto en bandera {flag.Identity} ({flag.MapX},{flag.MapY}): vendiendo={(me.Booth != null && me.Booth.Vending)}, pose={me.Action}", ref ok, ref fail);
                    if (!opened) { LeaveBooth(me); continue; }

                    // 3) poner el item a la venta
                    Handlers.HandleItem(me, new MsgItem { Identity = toSell.Identity, Action = ItemAction.BOOTH_ADD, Param1 = 1000 });
                    await Task.Delay(300);
                    bool listed = me.Booth.Items.ContainsKey(toSell.Identity);
                    Report(me, listed, $"poner {itemName} a la venta por 1000 oro: {(listed ? "en el puesto" : "NO quedo en el puesto")}", ref ok, ref fail);

                    // 4) mostrar la venta 5 segundos (la ventana de compra del puesto)
                    if (listed)
                    {
                        Handlers.HandleItem(me, new MsgItem { Identity = me.Booth.Identity, Action = ItemAction.BOOTH_QUERY });
                        Say(me, $"[AUTOTEST] Puesto de {me.Name} vendiendo: {itemName} x1 a 1000 oro. Se queda 5 segundos en pantalla...");
                        for (int t = 0; t < BoothShowTicks && Active(me); t++) await Task.Delay(500);
                    }

                    // 5) dejar el puesto
                    if (round == 1)
                    {
                        LeaveBooth(me);
                        await Task.Delay(500);
                    }
                    else
                    {
                        // Lo que el servidor recibe cuando el cliente confirma salir: un paso de caminata. Se prueban las 8 direcciones.
                        for (uint dir = 0; dir < 8 && me.Booth.Vending; dir++)
                        {
                            _injecting = true;
                            try { Handlers.HandleWalk(me.Owner, new MsgWalk(dir, me.Identity, MovementType.WALK, me.MapIdentity)); }
                            finally { _injecting = false; }
                            await Task.Delay(200);
                        }
                        await Task.Delay(500);
                    }
                    bool left = !me.Booth.Vending && me.Action == EntityAction.STAND;
                    bool npcGone = !me.Map.GameObjects.Values.OfType<DynamicNpc>().Any(d => d.Name == me.Name && d.MapIdentity == me.MapIdentity);
                    bool itemKept = me.Inventory.Items.ContainsKey(toSell.Identity);
                    Report(me, left && npcGone && itemKept, $"{how}: vendiendo={me.Booth.Vending}, pose={me.Action}, puesto en el mapa={(npcGone ? "quitado" : "SIGUE")}, item en bolsa={(itemKept ? "si" : "NO")}", ref ok, ref fail);
                    if (!left) LeaveBooth(me);
                    await Task.Delay(500);
                }
            }
            finally
            {
                try { if (me.Booth != null && me.Booth.Vending) LeaveBooth(me); } catch { }
                if (bought != null) me.Inventory.Remove(bought.Identity);
                RemoveNew(me, keep);
                me.Emoney = startEmoney;
                await Teleport(me, homeX, homeY, homeMap);
                await Task.Delay(700);
                me.Screen.Clear();
                me.Screen.LoadSurroundings();
            }
            Say(me, $"[AUTOTEST] PUESTO FIN: OK={ok} FALLO={fail}. Volviste a donde estabas.");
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

        /// <summary>Misma regla que el servidor en JUMP: distancia euclidiana entera y SampleElevation.</summary>
        private static bool LineOk(Map m, (int X, int Y) a, (int X, int Y) b)
        {
            int dX = b.X - a.X, dY = b.Y - a.Y;
            int dist = (int)Math.Sqrt(dX * dX + dY * dY);
            if (dist == 0) return true;
            if (!Walkable(m, b.X, b.Y)) return false;
            return m.SampleElevation(dist, (ushort)a.X, (ushort)a.Y, dX, dY, m[a.X, a.Y].Elevation);
        }
    }
}
