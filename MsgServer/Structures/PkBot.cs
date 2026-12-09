// Sala de practica PK contra un bot (sin servidores extra): el bot es un Monster dibujado como jugador
// dentro de un mapa de arena privado. El NPC de Twin City (60500) configura clase, arma, habilidades,
// tamano y dificultad. El marcador de arriba es la ventana de arena (MsgArenicScore).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DB.Entities;
using MsgServer.Structures.Entities;
using MsgServer.Structures.Interfaces;
using MsgServer.Structures.World;
using ServerCore.Common;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;

namespace MsgServer.Structures
{
    /// <summary>Clase del bot: aspecto (equipo) y habilidades ofensivas disponibles.</summary>
    public sealed class PkBotClass
    {
        public string Key, Display;
        public ProfessionType Prof;
        public uint Head, Armor;
        public string[] WeaponNames;
        public uint[] Right, Left;
        public ushort BasicRange; // alcance del golpe normal (celdas)
        public ushort[][] Magics; // {id, nivel}

        public static readonly PkBotClass[] All =
        {
            new PkBotClass { Key = "trojan", Display = "Trojan", Prof = (ProfessionType)15, Head = 118309, Armor = 130309, BasicRange = 2,
                WeaponNames = new[] { "Blade doble", "Club doble" }, Right = new uint[] { 410439, 480439 }, Left = new uint[] { 410439, 480439 },
                Magics = new[] { new ushort[] { 1045, 0 }, new ushort[] { 1046, 0 }, new ushort[] { 1115, 4 }, new ushort[] { 1320, 2 } } },
            new PkBotClass { Key = "warrior", Display = "Warrior", Prof = (ProfessionType)25, Head = 111309, Armor = 131309, BasicRange = 2,
                WeaponNames = new[] { "Lanza + escudo", "Lanza a dos manos" }, Right = new uint[] { 561439, 561439 }, Left = new uint[] { 900309, 0 },
                Magics = new[] { new ushort[] { 1045, 4 }, new ushort[] { 1046, 4 }, new ushort[] { 1320, 2 } } },
            new PkBotClass { Key = "archer", Display = "Archer", Prof = (ProfessionType)45, Head = 113309, Armor = 133309, BasicRange = 7,
                WeaponNames = new[] { "Arco" }, Right = new uint[] { 500429 }, Left = new uint[] { 1050002 },
                Magics = new[] { new ushort[] { 8000, 5 }, new ushort[] { 8001, 5 }, new ushort[] { 8002, 0 } } },
            new PkBotClass { Key = "ninja", Display = "Ninja", Prof = (ProfessionType)55, Head = 112309, Armor = 135309, BasicRange = 2,
                WeaponNames = new[] { "Katanas" }, Right = new uint[] { 601439 }, Left = new uint[] { 601439 },
                Magics = new[] { new ushort[] { 6000, 4 }, new ushort[] { 6001, 4 }, new ushort[] { 6002, 4 }, new ushort[] { 6003, 4 } } },
            new PkBotClass { Key = "monk", Display = "Monk", Prof = (ProfessionType)65, Head = 143309, Armor = 136309, BasicRange = 2,
                WeaponNames = new[] { "Cuentas de oracion" }, Right = new uint[] { 610439 }, Left = new uint[] { 0 },
                Magics = new[] { new ushort[] { 10395, 4 }, new ushort[] { 10410, 4 }, new ushort[] { 10415, 4 }, new ushort[] { 10420, 4 }, new ushort[] { 10421, 4 } } },
            new PkBotClass { Key = "water", Display = "Water Taoist", Prof = (ProfessionType)135, Head = 114309, Armor = 134309, BasicRange = 8,
                WeaponNames = new[] { "Backsword" }, Right = new uint[] { 421439 }, Left = new uint[] { 0 },
                Magics = new[] { new ushort[] { 1000, 4 }, new ushort[] { 1005, 4 }, new ushort[] { 1075, 4 } } },
            new PkBotClass { Key = "fire", Display = "Fire Taoist", Prof = (ProfessionType)145, Head = 114309, Armor = 134309, BasicRange = 8,
                WeaponNames = new[] { "Backsword" }, Right = new uint[] { 421439 }, Left = new uint[] { 0 },
                Magics = new[] { new ushort[] { 1000, 4 }, new ushort[] { 1001, 3 }, new ushort[] { 1002, 3 }, new ushort[] { 1010, 0 }, new ushort[] { 1120, 3 } } },
        };

        public static PkBotClass Find(string key)
        {
            return All.FirstOrDefault(x => x.Key == key) ?? All[0];
        }

        /// <summary>Habilidades ofensivas (crime=1) de la clase, con nombre y alcance leidos de la base de datos.</summary>
        public List<PkBotSkill> Attacks()
        {
            var list = new List<PkBotSkill>();
            foreach (var m in Magics)
            {
                // Siempre al nivel maximo que exista en cq_magictype.
                var t = ServerKernel.Magictype.Values.Where(x => x.Type == m[0]).OrderByDescending(x => x.Level).FirstOrDefault();
                if (t == null || t.Crime != 1) continue;
                int reach = (int)Math.Max(t.Distance, t.Range);
                list.Add(new PkBotSkill { Id = m[0], Level = (ushort)t.Level, Name = t.Name, Range = Math.Max(2, Math.Min(reach, 12)) });
            }
            return list;
        }
    }

    public sealed class PkBotSkill
    {
        public ushort Id, Level;
        public string Name;
        public int Range;
    }

    public sealed class PkBotConfig
    {
        public string Class = "trojan";
        public int Weapon;
        public bool Big;
        public int Difficulty = 1; // 0 basica, 1 media, 2 dificil, 3 elite
        public HashSet<ushort> Skills = new HashSet<ushort>();
        public bool Saved;

        public static readonly string[] DifficultyNames = { "Basica", "Media", "Dificil", "Elite (jugador top)" };
        public static readonly string[] DifficultyShort = { "Basica", "Media", "Dificil", "Elite" };

        public PkBotConfig Copy()
        {
            return new PkBotConfig { Class = Class, Weapon = Weapon, Big = Big, Difficulty = Difficulty, Skills = new HashSet<ushort>(Skills), Saved = true };
        }

        /// <summary>Nombre corto para el menu: "Trojan Elite grande (3 hab.)".</summary>
        public string Short()
        {
            return string.Format("{0} {1} {2} ({3} hab.)", PkBotClass.Find(Class).Display, DifficultyShort[Math.Max(0, Math.Min(3, Difficulty))],
                Big ? "grande" : "pequeno", Skills.Count);
        }

        public string Serialize()
        {
            return string.Join("|", Class, Weapon, Big ? 1 : 0, Difficulty, string.Join(",", Skills));
        }

        public static PkBotConfig Parse(string line)
        {
            try
            {
                var p = line.Split('|');
                var c = new PkBotConfig { Class = p[0], Weapon = int.Parse(p[1]), Big = p[2] == "1", Difficulty = int.Parse(p[3]), Saved = true };
                if (p.Length > 4 && p[4].Length > 0)
                    foreach (var x in p[4].Split(',')) c.Skills.Add(ushort.Parse(x));
                return c;
            }
            catch { return null; }
        }
    }

    /// <summary>Gestiona el NPC, las sesiones y el comando /botpk.</summary>
    public static class PkBotManager
    {
        public const uint NpcId = 60500;
        /// <summary>NPC de salida que aparece dentro de cada sala.</summary>
        public const uint ExitNpcId = 60501;
        /// <summary>NPC aura (TeleportAura 7600) encima del NPC de entrada; abre el mismo dialogo.</summary>
        public const uint AuraNpcId = 60502;
        /// <summary>Mapa del cliente para la sala: copia de newarena con un portal verde (map/map/pkbotroom.7z,
        /// registrado en ini/GameMap.dat como 900100). En el servidor se usa el mismo suelo de newarena.</summary>
        public const uint RoomMapDoc = 900100;
        /// <summary>Donde esta el portal en pkbotroom.DMap (esquina oeste de la sala).</summary>
        public const ushort PortalX = 37, PortalY = 67;
        /// <summary>Hasta 4 configuraciones guardadas por personaje (carpeta pkbot_configs, junto a MsgServer.exe).</summary>
        public const int MaxSlots = 4;
        private const string SlotsDir = "pkbot_configs";

        public static PkBotConfig[] LoadSlots(Character me)
        {
            var slots = new PkBotConfig[MaxSlots];
            try
            {
                string f = System.IO.Path.Combine(SlotsDir, me.Identity + ".txt");
                if (System.IO.File.Exists(f))
                {
                    var lines = System.IO.File.ReadAllLines(f);
                    for (int i = 0; i < MaxSlots && i < lines.Length; i++)
                        slots[i] = lines[i].Trim().Length > 0 ? PkBotConfig.Parse(lines[i].Trim()) : null;
                }
            }
            catch { }
            return slots;
        }

        public static void SaveSlots(Character me, PkBotConfig[] slots)
        {
            try
            {
                System.IO.Directory.CreateDirectory(SlotsDir);
                System.IO.File.WriteAllLines(System.IO.Path.Combine(SlotsDir, me.Identity + ".txt"),
                    slots.Select(x => x != null ? x.Serialize() : ""));
            }
            catch (Exception ex) { ServerKernel.Log.SaveLog(ex.ToString(), true, LogType.EXCEPTION); }
        }

        /// <summary>El cliente avisa que salto a un portal: dentro de la sala del bot abre el dialogo de salida.</summary>
        public static bool OnPortal(Character me)
        {
            var s = SessionOf(me);
            if (s == null || !InRoom(me)) return false;
            s.ShowExitDialog();
            return true;
        }
        /// <summary>Destino al salir: Twin City, junto al NPC de entrada.</summary>
        public const uint ExitMap = 1002;
        public const ushort ExitX = 456, ExitY = 397;
        /// <summary>Base del identificador del bot: 3900000 = rango de jugadores (el cliente lo dibuja como jugador); 400000 = rango de monstruos.</summary>
        public static uint BotIdBase = 3900000;
        private static readonly ConcurrentDictionary<uint, PkBotConfig> Configs = new ConcurrentDictionary<uint, PkBotConfig>();
        private static readonly ConcurrentDictionary<uint, PkBotSession> Sessions = new ConcurrentDictionary<uint, PkBotSession>();

        public static PkBotConfig ConfigOf(Character me)
        {
            return Configs.GetOrAdd(me.Identity, id => new PkBotConfig());
        }

        public static PkBotSession SessionOf(Character me)
        {
            PkBotSession s;
            return Sessions.TryGetValue(me.Identity, out s) ? s : null;
        }

        /// <summary>True si el personaje esta dentro de su sala de practica PK.</summary>
        public static bool InRoom(Character me)
        {
            if (me == null) return false;
            var s = SessionOf(me);
            if (s != null && s.MapIdentity == me.MapIdentity) return true;
            return me.Map != null && me.Map.Name == "PkBotRoom";
        }

        public static bool Start(Character me, PkBotConfig cfg)
        {
            Stop(me);
            if (me.Map == null || me.Map.IsPrisionMap())
            {
                me.Send("PK Bot: no puedes entrar desde aqui.");
                return false;
            }
            var s = new PkBotSession(me, cfg);
            if (!s.Begin())
                return false;
            Sessions[me.Identity] = s;
            return true;
        }

        public static void Stop(Character me)
        {
            PkBotSession s;
            if (Sessions.TryRemove(me.Identity, out s))
                s.End();
        }

        internal static void Forget(uint idPlayer)
        {
            PkBotSession s;
            Sessions.TryRemove(idPlayer, out s);
        }

        // ---------- Dialogo del NPC (ids de opcion: 1 configurar, 10-16 clase, 20-21 arma, 30 habilidades, 40-45 alternar, 50 tamano, 51-52, 60 dificultad, 61-64, 70 resumen, 71 entrar) ----------
        public static void Dialog(Character me, byte option, TQDialog d)
        {
            var cfg = ConfigOf(me);
            var cls = PkBotClass.Find(cfg.Class);
            d.SetAvatar(0);
            switch (option)
            {
                case 0:
                {
                    var slots = LoadSlots(me);
                    d.AddText("Bienvenido a la Sala de Practica PK. Aqui te enfrentas a un bot que salta, esquiva y ataca como un jugador de arena. Configura uno nuevo o elige uno de tus bots guardados (hasta 4).");
                    for (int i = 0; i < MaxSlots; i++)
                        if (slots[i] != null)
                            d.AddOption("Bot " + (i + 1) + ": " + slots[i].Short(), (byte)(81 + i));
                    d.AddOption("Configurar un bot nuevo", 1);
                    d.AddOption("Salir", 255);
                    d.Show();
                    return;
                }
                case 81: case 82: case 83: case 84:
                {
                    var slot = LoadSlots(me)[option - 81];
                    if (slot == null) goto case 0;
                    Configs[me.Identity] = slot.Copy();
                    cfg = Configs[me.Identity];
                    cls = PkBotClass.Find(cfg.Class);
                    d.AddText(Summary(cfg, cls));
                    d.AddOption("Entrar a la sala", 71);
                    d.AddOption("Borrar este bot", (byte)(111 + option - 81));
                    d.AddOption("Volver", 0);
                    d.Show();
                    return;
                }
                case 101: case 102: case 103: case 104:
                {
                    var slots = LoadSlots(me);
                    slots[option - 101] = cfg.Copy();
                    SaveSlots(me, slots);
                    d.AddText("Guardado como Bot " + (option - 100) + ". " + Summary(cfg, cls));
                    d.AddOption("Entrar a la sala", 71);
                    d.AddOption("Volver al inicio", 0);
                    d.Show();
                    return;
                }
                case 111: case 112: case 113: case 114:
                {
                    var slots = LoadSlots(me);
                    slots[option - 111] = null;
                    SaveSlots(me, slots);
                    goto case 0;
                }
                case 75:
                {
                    var slots = LoadSlots(me);
                    d.AddText("Elige donde guardar este bot (si la ranura tiene uno, se reemplaza).");
                    for (int i = 0; i < MaxSlots; i++)
                        d.AddOption("Ranura " + (i + 1) + ": " + (slots[i] != null ? slots[i].Short() : "(vacia)"), (byte)(101 + i));
                    d.AddOption("Volver", 70);
                    d.Show();
                    return;
                }
                case 1:
                    d.AddText("Elige la clase de tu rival.");
                    for (int i = 0; i < PkBotClass.All.Length; i++)
                        d.AddOption(PkBotClass.All[i].Display, (byte)(10 + i));
                    d.AddOption("Cancelar", 255);
                    d.Show();
                    return;
                case 20:
                case 21:
                    cfg.Weapon = option - 20;
                    ShowSkills(d, cfg, cls);
                    return;
                case 30:
                    ShowSkills(d, cfg, cls);
                    return;
                case 50:
                    d.AddText("Tamano del bot (cuerpo del personaje).");
                    d.AddOption("Pequeno", 51);
                    d.AddOption("Grande", 52);
                    d.Show();
                    return;
                case 51:
                case 52:
                    cfg.Big = option == 52;
                    goto case 60;
                case 60:
                    d.AddText("Dificultad: cambia la velocidad de saltos, la frecuencia de ataques, su punteria y cuanto te quita por golpe (Basica 35%, Media 45%, Dificil 55%, Elite 65% de tu vida). En Elite imita a un jugador top de arena, siempre dentro de lo humano.");
                    for (int i = 0; i < PkBotConfig.DifficultyNames.Length; i++)
                        d.AddOption(PkBotConfig.DifficultyNames[i], (byte)(61 + i));
                    d.Show();
                    return;
                case 61: case 62: case 63: case 64:
                    cfg.Difficulty = option - 61;
                    cfg.Saved = true;
                    goto case 70;
                case 70:
                    d.AddText(Summary(cfg, cls));
                    d.AddOption("Entrar a la sala", 71);
                    d.AddOption("Guardar este bot (max. 4)", 75);
                    d.AddOption("Reconfigurar", 1);
                    d.AddOption("Cancelar", 255);
                    d.Show();
                    return;
                case 71:
                    d.AddText("Suerte. Para salir salta al portal verde de la esquina oeste de la sala o escribe /botpk salir.");
                    d.AddOption("Gracias", 255);
                    d.Show();
                    Start(me, cfg);
                    return;
            }
            if (option >= 10 && option < 10 + PkBotClass.All.Length)
            {
                cfg.Class = PkBotClass.All[option - 10].Key;
                cfg.Weapon = 0;
                cfg.Skills.Clear();
                cls = PkBotClass.Find(cfg.Class);
                if (cls.WeaponNames.Length > 1)
                {
                    d.AddText("Elige el arma de tu rival.");
                    for (int i = 0; i < cls.WeaponNames.Length; i++)
                        d.AddOption(cls.WeaponNames[i], (byte)(20 + i));
                    d.Show();
                }
                else
                    ShowSkills(d, cfg, cls);
                return;
            }
            if (option >= 40 && option < 46)
            {
                var atk = cls.Attacks();
                int idx = option - 40;
                if (idx < atk.Count)
                {
                    if (!cfg.Skills.Add(atk[idx].Id))
                        cfg.Skills.Remove(atk[idx].Id);
                }
                ShowSkills(d, cfg, cls);
            }
        }

        public static void ExitDialog(Character me, byte option, TQDialog d)
        {
            var s = SessionOf(me);
            if (s == null || !InRoom(me))
            {
                me.InteractingNpc = null; // ya fuera de la sala: no abrir nada
                return;
            }
            d.SetAvatar(0);
            if (option == 1)
            {
                Stop(me);
                return;
            }
            d.AddText(s.ScoreText());
            d.AddOption("Salir a Twin City", 1);
            d.AddOption("Seguir peleando", 255);
            d.Show();
        }

        private static void ShowSkills(TQDialog d, PkBotConfig cfg, PkBotClass cls)
        {
            var atk = cls.Attacks();
            d.AddText("Habilidades que usara el bot (marca las que quieras; sin ninguna solo usa golpes normales).");
            for (int i = 0; i < atk.Count && i < 5; i++)
                d.AddOption((cfg.Skills.Contains(atk[i].Id) ? "[X] " : "[  ] ") + atk[i].Name, (byte)(40 + i));
            d.AddOption("Continuar", 50);
            d.Show();
        }

        private static string Summary(PkBotConfig cfg, PkBotClass cls)
        {
            var skills = cls.Attacks().Where(x => cfg.Skills.Contains(x.Id)).Select(x => x.Name).ToList();
            return string.Format("Tu rival: {0}, arma {1}, habilidades: {2}, cuerpo {3}, dificultad {4}.",
                cls.Display, cls.WeaponNames[Math.Min(cfg.Weapon, cls.WeaponNames.Length - 1)],
                skills.Count > 0 ? string.Join(", ", skills) : "solo golpes normales",
                cfg.Big ? "grande" : "pequeno", PkBotConfig.DifficultyNames[cfg.Difficulty]);
        }
    }

    /// <summary>Una sala privada: mapa de arena + bot + cerebro + marcador.</summary>
    public sealed class PkBotSession
    {
        /// <summary>Segundos muerto antes de revivir dentro de la sala.</summary>
        public const int REVIVE_SECS = 5;
        public uint MapIdentity { get { return _map != null ? _map.Identity : 0; } }
        private long _diedAt;

        private readonly Character _me;
        private readonly PkBotConfig _cfg;
        private readonly PkBotClass _cls;
        private readonly List<PkBotSkill> _skills;
        private readonly Random _rnd = new Random(Guid.NewGuid().GetHashCode());
        private Map _map;
        private Monster _bot;
        private volatile bool _running;
        private int _playerHits, _botHits, _ko, _botKo;
        private long _lastJumpAt, _nextJump, _nextAttack;
        private readonly Queue<long[]> _trail = new Queue<long[]>(); // {tick, x, y} del jugador
        private long _lastScore;
        private PkModeType _oldPk;
        private GameNpc _exitNpc;
        private static readonly ushort[] Hairs = { 310, 311, 312, 313, 314, 315, 410, 411, 412, 413 };

        // jumpMin, jumpMax (ms), saltoMax (celdas), atkMin, atkMax (ms), punteria, dano (% vida del jugador)
        private static readonly double[][] Params =
        {
            new[] { 1500, 2600, 5, 1500, 2400, 0.45, 0.35 },
            new[] { 1000, 1800, 7, 1100, 1700, 0.60, 0.45 },
            new[] { 700, 1300, 9, 800, 1300, 0.72, 0.55 },
            new[] { 520, 1000, 10, 650, 1000, 0.82, 0.65 },
        };

        public PkBotSession(Character me, PkBotConfig cfg)
        {
            _me = me;
            _cfg = cfg;
            _cls = PkBotClass.Find(cfg.Class);
            _skills = _cls.Attacks().Where(x => cfg.Skills.Contains(x.Id)).ToList();
        }

        public bool Begin()
        {
            try
            {
                var dbMap = new DbDynamicMap
                {
                    Identity = (uint)ServerKernel.NextQualifierMap(),
                    MapDoc = PkBotManager.RoomMapDoc,
                    Name = "PkBotRoom",
                    Type = 7,
                    FileName = "newarena.DMap"
                };
                _map = new Map(dbMap);
                if (!_map.Load())
                    return false;
                ServerKernel.Maps.TryAdd(_map.Identity, _map);

                if (_me.Map.IsRecordDisable())
                {
                    uint dwMapId = _me.RecordMapIdentity;
                    var pos = new System.Drawing.Point(_me.RecordMapX, _me.RecordMapY);
                    _me.Map.GetRebornMap(ref dwMapId, ref pos);
                    _me.SetRecordPos(dwMapId, (ushort)pos.X, (ushort)pos.Y);
                }
                else
                    _me.SetRecordPos(_me.MapIdentity, _me.MapX, _me.MapY);

                _me.ChangeMap(50, 50, _map.Identity);
                if (_me.Map == null || _me.Map.Identity != _map.Identity)
                {
                    Cleanup();
                    return false;
                }

                // Vida completa para empezar.
                if (_me.Life < _me.MaxLife)
                    _me.AddAttribute(ClientUpdateType.HITPOINTS, (long)(_me.MaxLife - _me.Life), true);

                SpawnBot();
                SpawnExitNpc();
                _oldPk = _me.PkMode;
                _me.PkMode = PkModeType.PK_MODE; // para poder atacar al bot
                _running = true;
                SendScore();
                _me.Send("PK Bot: sala lista. Salir: /botpk salir", ChatTone.CENTER);
                Task.Run(() => Loop());
                return true;
            }
            catch (Exception ex)
            {
                ServerKernel.Log.SaveLog(ex.ToString(), true, LogType.EXCEPTION);
                Cleanup();
                return false;
            }
        }

        private void SpawnBot()
        {
            uint maxLife = Math.Max(30000u, _me.MaxLife * 6);
            var dbMon = new DbMonstertype
            {
                Id = 9000000 + (uint)(_me.Identity % 100000),
                Name = "BotPK",
                Lookface = 1004,
                Life = (int)maxLife,
                Mana = 1000,
                Level = 140,
                AttackMin = 1,
                AttackMax = 1,
                AttackRange = 2,
                ViewRange = 18,
                AttackSpeed = 1000,
                MoveSpeed = 500,
                RunSpeed = 250,
                AttackUser = 0,
                AiType = 0
            };
            var gen = new Generator(new DbGenerator { Mapid = _map.Identity, RestSecs = 3600 });
            _bot = new Monster(dbMon, (uint)(PkBotManager.BotIdBase + _me.Identity % 90000), gen);
            ushort x = 56, y = 56;
            _bot.MapIdentity = _map.Identity;
            _bot.MapX = x;
            _bot.MapY = y;
            _bot.Bot = this;
            uint mesh = (uint)(1 * 10000 + (_cfg.Big ? 1004 : 1003));
            _bot.ConfigureAsPlayer(mesh, Hairs[_rnd.Next(Hairs.Length)], _cls.Prof, _cls.Head, _cls.Armor,
                _cls.Right[Math.Min(_cfg.Weapon, _cls.Right.Length - 1)], _cls.Left[Math.Min(_cfg.Weapon, _cls.Left.Length - 1)],
                (byte)140, "Bot " + _cls.Display);
            gen.Collection = new ConcurrentDictionary<uint, Monster>();
            gen.Collection.TryAdd(_bot.Identity, _bot);
            _map.AddMonster(_bot);
        }

        private void SpawnExitNpc()
        {
            var db = new DbNpc
            {
                Id = PkBotManager.ExitNpcId, Name = "Portal", Type = 2, Lookface = 0,
                Mapid = _map.Identity, Cellx = PkBotManager.PortalX, Celly = PkBotManager.PortalY, Idxserver = -1
            };
            // No se agrega al mapa (no se ve): solo sirve para que las respuestas del dialogo de salida lleguen aqui.
            _exitNpc = new GameNpc(db) { Name = "Portal", Map = _map };
        }

        /// <summary>Al saltar al portal: aparta al jugador 2 celdas (para que el cliente suelte el portal) y pregunta si quiere salir.</summary>
        public void ShowExitDialog()
        {
            try
            {
                // Cambio de mapa completo dentro de la misma sala: cierra la pantalla de carga del portal en el cliente.
                _me.ChangeMap((ushort)(PkBotManager.PortalX + 2), (ushort)(PkBotManager.PortalY - 2), _map.Identity, false, false, true);
                _me.InteractingNpc = _exitNpc;
                var d = new TQDialog(_me);
                d.SetAvatar(0);
                d.AddText("Portal de salida. " + ScoreText() + " Quieres salir a Twin City?");
                d.AddOption("Salir a Twin City", 1);
                d.AddOption("Seguir peleando", 255);
                d.Show();
            }
            catch (Exception ex) { ServerKernel.Log.SaveLog(ex.ToString(), true, LogType.EXCEPTION); }
        }

        public void OnPlayerDied()
        {
            _ko++;
            _diedAt = Environment.TickCount;
            _me.Send(string.Format("El bot te derroto ({0}). Revives en {1} segundos.", _ko, REVIVE_SECS), ChatTone.CENTER);
            SendScore();
        }

        public string ScoreText()
        {
            return string.Format("Marcador: tus golpes {0}, golpes del bot {1}. Derribaste al bot {2} veces, el bot te derribo {3}.",
                _playerHits, _botHits, _botKo, _ko);
        }

        // ---------------- Daño recibido por el bot ----------------
        public bool OnHit(IRole attacker, int power)
        {
            if (attacker == null || attacker.Identity != _me.Identity || power <= 0 || _bot == null)
                return true;
            Interlocked_Inc(ref _playerHits);
            long left = (long)_bot.Life - power;
            if (left <= 0)
            {
                _botKo++;
                _me.Send("KO! Derribaste al bot (" + _botKo + ")", ChatTone.CENTER);
                left = _bot.MaxLife;
            }
            _bot.Life = (uint)left;
            _bot.UpdateClient(ClientUpdateType.HITPOINTS, (uint)left);
            SendScore();
            return true;
        }

        private static void Interlocked_Inc(ref int v)
        {
            System.Threading.Interlocked.Increment(ref v);
        }

        private void SendScore()
        {
            try
            {
                var pScore = new MsgArenicScore
                {
                    Damage1 = (uint)_playerHits,
                    Damage2 = (uint)_botHits,
                    Name1 = _me.Name,
                    Name2 = "Bot " + _cls.Display,
                    EntityIdentity1 = _me.Identity,
                    EntityIdentity2 = _bot != null ? _bot.Identity : 0
                };
                _me.Send(pScore);
            }
            catch { }
        }

        // ---------------- Cerebro ----------------
        private async Task Loop()
        {
            long t0 = Environment.TickCount;
            _nextJump = t0 + 2500;
            _nextAttack = t0 + 3000;
            while (_running)
            {
                try
                {
                    await Task.Delay(60);
                    if (!_running) break;
                    if (_me.Owner == null || _me.Map == null || _me.Map.Identity != _map.Identity)
                    {
                        PkBotManager.Forget(_me.Identity);
                        End();
                        return;
                    }
                    Tick();
                }
                catch (Exception ex)
                {
                    ServerKernel.Log.SaveLog(ex.ToString(), true, LogType.EXCEPTION);
                }
            }
        }

        private double[] P { get { return Params[Math.Max(0, Math.Min(3, _cfg.Difficulty))]; } }

        private void Tick()
        {
            long now = Environment.TickCount;
            _trail.Enqueue(new long[] { now, _me.MapX, _me.MapY });
            while (_trail.Count > 0 && now - _trail.Peek()[0] > 700) _trail.Dequeue();

            if (!_me.IsAlive)
            {
                if (_diedAt > 0 && now - _diedAt >= REVIVE_SECS * 1000 + 100 && _me.CanRevive())
                {
                    _diedAt = 0;
                    _me.Reborn(false);
                    _nextJump = now + 1500;
                    _nextAttack = now + 2000; // un respiro al revivir
                }
                return;
            }
            double dist = Calculations.GetDistance(_bot.MapX, _bot.MapY, _me.MapX, _me.MapY);
            _bot.Direction = (FacingDirection)Calculations.GetDirection(_bot.MapX, _bot.MapY, _me.MapX, _me.MapY);

            // Saltos: intervalo aleatorio con pausas ocasionales (para que no haya patron) y nunca mas rapido que lo que el ojo sigue.
            if (now >= _nextJump)
            {
                int jumped = DoJump(dist);
                int wait = _rnd.Next((int)P[0], (int)P[1] + 1);
                if (_rnd.NextDouble() < 0.18) wait += _rnd.Next(300, 900);      // duda humana
                if (_rnd.NextDouble() < 0.12) wait = (int)(wait * 0.6);          // salto doble rapido
                wait = Math.Max(wait, 450 + jumped * 25);                          // espera la caida del salto
                _lastJumpAt = now;
                _nextJump = now + wait;
            }

            // Ataques: solo si ya cayo del salto, hay alcance y toca por tiempo.
            if (now >= _nextAttack && now - _lastJumpAt >= 350 && dist > AttackReach() + 0.5 && now - _lastJumpAt >= 450)
            {
                // Fuera de alcance: salta hacia el jugador para que sus habilidades lleguen.
                ApproachJump();
                _lastJumpAt = now;
                _nextJump = now + _rnd.Next((int)P[0], (int)P[1] + 1);
                dist = Calculations.GetDistance(_bot.MapX, _bot.MapY, _me.MapX, _me.MapY);
            }
            if (now >= _nextAttack && now - _lastJumpAt >= 350)
            {
                if (TryAttack(dist, now))
                    _nextAttack = now + _rnd.Next((int)P[3], (int)P[4] + 1);
                else
                    _nextAttack = now + 150;
            }

            if (now - _lastScore > 5000)
            {
                _lastScore = now;
                SendScore();
            }
        }

        private int DoJump(double dist)
        {
            int maxJump = (int)P[2];
            int range = AttackReach();
            int tx = _bot.MapX, ty = _bot.MapY;
            double roll = _rnd.NextDouble();
            for (int tries = 0; tries < 14; tries++)
            {
                double ang = _rnd.NextDouble() * Math.PI * 2;
                double r;
                if (dist > range + 1 || roll < 0.50)          // acercarse / rodear al jugador
                    r = _rnd.Next(1, Math.Max(2, range));
                else if (roll < 0.75)                          // paso lateral corto
                {
                    r = _rnd.Next(2, 5);
                    tx = _bot.MapX; ty = _bot.MapY;
                    int cx = tx + (int)Math.Round(Math.Cos(ang) * r), cy = ty + (int)Math.Round(Math.Sin(ang) * r);
                    if (Valid(cx, cy, maxJump)) return Land(cx, cy);
                    continue;
                }
                else if (roll < 0.90)                          // retirada
                    r = _rnd.Next(range, range + 4);
                else                                           // finta larga
                    r = _rnd.Next(4, maxJump);
                int x = _me.MapX + (int)Math.Round(Math.Cos(ang) * r), y = _me.MapY + (int)Math.Round(Math.Sin(ang) * r);
                if (Valid(x, y, maxJump)) return Land(x, y);
            }
            return 0;
        }

        private void ApproachJump()
        {
            int maxJump = (int)P[2];
            int reach = Math.Max(1, AttackReach() - 1);
            for (int tries = 0; tries < 16; tries++)
            {
                double ang = _rnd.NextDouble() * Math.PI * 2;
                int r = _rnd.Next(1, reach + 1);
                int x = _me.MapX + (int)Math.Round(Math.Cos(ang) * r), y = _me.MapY + (int)Math.Round(Math.Sin(ang) * r);
                if (Valid(x, y, maxJump)) { Land(x, y); return; }
            }
            // Demasiado lejos para un salto: salta lo maximo en linea recta hacia el jugador.
            double dx = _me.MapX - _bot.MapX, dy = _me.MapY - _bot.MapY, len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            int sx = _bot.MapX + (int)Math.Round(dx / len * maxJump), sy = _bot.MapY + (int)Math.Round(dy / len * maxJump);
            if (Valid(sx, sy, maxJump + 1)) Land(sx, sy);
        }

        private bool Valid(int x, int y, int maxJump)
        {
            if (x <= 0 || y <= 0 || !_map.IsValidPoint(x, y)) return false;
            if (x == _me.MapX && y == _me.MapY) return false;
            return Calculations.GetDistance(_bot.MapX, _bot.MapY, (ushort)x, (ushort)y) <= maxJump;
        }

        private int Land(int x, int y)
        {
            int d = (int)Calculations.GetDistance(_bot.MapX, _bot.MapY, (ushort)x, (ushort)y);
            _bot.JumpPos(x, y, Calculations.GetDirection(_bot.MapX, _bot.MapY, (ushort)x, (ushort)y));
            return d;
        }

        private int AttackReach()
        {
            if (_skills.Count > 0) return _skills.Max(s => s.Range);
            return _cls.BasicRange;
        }

        private double PlayerSpeed()
        {
            if (_trail.Count < 2) return 0;
            var a = _trail.Peek();
            var b = _trail.Last();
            long mx = 0;
            foreach (var s in _trail)
                mx = Math.Max(mx, Math.Max(Math.Abs(s[1] - a[1]), Math.Abs(s[2] - a[2])));
            return Math.Max(mx, Math.Max(Math.Abs(b[1] - a[1]), Math.Abs(b[2] - a[2])));
        }

        private bool TryAttack(double dist, long now)
        {
            // Habilidad elegida al azar entre las que alcanzan; si no hay, golpe normal si esta cerca.
            PkBotSkill skill = null;
            var usable = _skills.Where(s => dist <= s.Range + 0.5).ToList();
            if (usable.Count > 0 && _rnd.NextDouble() < 0.65)
                skill = usable[_rnd.Next(usable.Count)];
            if (skill == null && dist > _cls.BasicRange + 0.5)
                return false;

            // Probabilidad de acierto: punteria del nivel reducida por la velocidad del jugador (no por el bot).
            double speed = PlayerSpeed();
            double factor = Math.Max(0.12, 1.0 - 0.22 * speed);
            bool hit = _rnd.NextDouble() < P[5] * factor;
            uint dmg = 0;
            if (hit)
            {
                // Dano fijo por dificultad: % de la vida maxima del jugador (+-5%).
                dmg = (uint)Math.Max(1, (long)(_me.MaxLife * (P[6] + (_rnd.NextDouble() - 0.5) * 0.10)));
            }

            if (skill != null)
            {
                var msg = new MsgMagicEffect { Identity = _bot.Identity, SkillIdentity = skill.Id, SkillLevel = skill.Level, CellX = _me.MapX, CellY = _me.MapY };
                msg.AppendTarget(_me.Identity, dmg, hit, 0, 0);
                _map.SendToRange(msg, _me.MapX, _me.MapY);
            }
            else
            {
                _map.SendToRange(new MsgInteract
                {
                    Action = InteractionType.ACT_ITR_ATTACK,
                    EntityIdentity = _bot.Identity,
                    TargetIdentity = _me.Identity,
                    CellX = _me.MapX,
                    CellY = _me.MapY,
                    Data = dmg
                }, _me.MapX, _me.MapY);
            }

            if (hit && dmg > 0)
            {
                System.Threading.Interlocked.Increment(ref _botHits);
                if (dmg >= _me.Life)
                {
                    // Sin pociones y sin vida: muere con la secuencia normal del juego (BeKill) y revive a los 5 s.
                    _me.AddAttribute(ClientUpdateType.HITPOINTS, -(long)_me.Life, true);
                    _bot.Kill(_me, 1);
                }
                else
                    _me.AddAttribute(ClientUpdateType.HITPOINTS, -(long)dmg, true);
                SendScore();
            }
            return true;
        }

        // ---------------- Fin ----------------
        public void End()
        {
            if (!_running && _map == null) return;
            _running = false;
            CloseArenaWindow();
            try { _me.InteractingNpc = null; } catch { }
            try
            {
                _me.PkMode = _oldPk;
                if (!_me.IsAlive) _me.Reborn(false, true); // si sale muerto, sale vivo
                if (_me.Map != null && _map != null && _me.Map.Identity == _map.Identity)
                    _me.ChangeMap(PkBotManager.ExitX, PkBotManager.ExitY, PkBotManager.ExitMap);
                CloseArenaWindow(); // de nuevo tras el cambio de mapa: el cliente vuelve a mostrar el marcador si llega antes
                _me.Send(string.Format("PK Bot: fin. Tus golpes: {0} | golpes del bot: {1} | derribos tuyos: {2} | derribos del bot: {3}",
                    _playerHits, _botHits, _botKo, _ko), ChatTone.TOP_LEFT);
            }
            catch { }
            Cleanup();
        }

        /// <summary>Cierra la ventana de marcador de arena (igual que ArenaMatch.TeleportBack: marcador vacio + Leave).</summary>
        private void CloseArenaWindow()
        {
            try
            {
                _me.Send(new MsgArenicScore());
                _me.Send(new MsgArenicWitness { Action = MsgArenicWitness.Leave });
            }
            catch { }
        }

        private void Cleanup()
        {
            try
            {
                if (_bot != null && _map != null) _map.RemoveMonster(_bot);
                if (_map != null)
                {
                    Map trash;
                    ServerKernel.Maps.TryRemove(_map.Identity, out trash);
                }
            }
            catch { }
            _bot = null;
            _map = null;
        }
    }
}
