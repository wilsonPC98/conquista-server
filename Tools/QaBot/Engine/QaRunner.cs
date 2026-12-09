using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using QaBot.Db;
using QaBot.Protocol;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;

namespace QaBot.Engine;

/// <summary>
/// Orquestador del Bot QA: ejecuta suites deterministas y exploración guiada por novedad,
/// contrasta cada acción contra MariaDB y los logs de MsgServer, y genera el informe final.
/// </summary>
public sealed partial class QaRunner
{
    private const string BotAccount = "qabot1";
    private const string BotPassword = "qabot123";
    private const string BotCharName = "QaBotUno";

    private readonly string _repoRoot;
    private readonly QaDbManager _db;
    private readonly MsgServerLogWatcher _logWatcher;

    private readonly object _stateLock = new();
    private CancellationTokenSource? _runCts;
    private Task? _runTask;

    private bool _isRunning;
    private string _runId = string.Empty;
    private string _suite = "all";
    private string _phase = "Listo";
    private int _completedCases;
    private int _totalPlannedCases;
    private DateTime? _startedAtUtc;
    private DateTime? _finishedAtUtc;
    private string? _backupDir;
    private string? _lastError;

    private readonly List<QaFinding> _findings = [];
    private readonly List<QaCaseResult> _cases = [];
    private readonly List<string> _logs = [];
    private readonly HashSet<string> _noveltySignatures = new(StringComparer.Ordinal);
    private readonly Queue<DateTime> _loginTimestamps = new();

    // Vista en vivo / modo demostración
    private ConquerBotClient? _liveBot;
    private bool _demoMode;
    private int _demoDelayMs = 1500;
    private string _currentCase = string.Empty;
    private readonly List<int[]> _trail = [];

    public QaRunner(string repoRoot)
    {
        _repoRoot = repoRoot;
        _db = new QaDbManager(repoRoot);
        _logWatcher = new MsgServerLogWatcher(repoRoot);
    }

    public QaDbManager Db => _db;

    public QaRunSnapshot GetSnapshot()
    {
        lock (_stateLock)
        {
            return new QaRunSnapshot
            {
                IsRunning = _isRunning,
                RunId = _runId,
                Suite = _suite,
                CurrentPhase = _phase,
                CompletedCases = _completedCases,
                TotalPlannedCases = _totalPlannedCases,
                NoveltyDiscoveries = _noveltySignatures.Count,
                StartedAtUtc = _startedAtUtc,
                FinishedAtUtc = _finishedAtUtc,
                BackupDirectory = _backupDir,
                LastError = _lastError,
                Findings = _findings.ToList(),
                Cases = _cases.ToList(),
                RecentLogs = _logs.TakeLast(80).ToList(),
                Live = BuildLiveView()
            };
        }
    }

    public bool TryStartRun(QaRunRequest request, out string message)
    {
        lock (_stateLock)
        {
            if (_isRunning)
            {
                message = "Ya hay una ejecución del Bot QA en curso.";
                return false;
            }

            _isRunning = true;
            _runId = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            _suite = string.IsNullOrWhiteSpace(request.Suite) ? "all" : request.Suite.ToLowerInvariant();
            _phase = "Inicializando...";
            _completedCases = 0;
            _totalPlannedCases = 0;
            _startedAtUtc = DateTime.UtcNow;
            _finishedAtUtc = null;
            _backupDir = null;
            _lastError = null;
            _findings.Clear();
            _cases.Clear();
            _logs.Clear();
            _noveltySignatures.Clear();
            _demoMode = request.DemoMode;
            _demoDelayMs = Math.Clamp(request.DemoDelayMs, 0, 10_000);
            _currentCase = string.Empty;
            _trail.Clear();

            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;
            _runTask = Task.Run(() => ExecuteRunAsync(request, ct), ct);
            message = $"Ejecución {_runId} iniciada.";
            return true;
        }
    }

    public void StopRun()
    {
        lock (_stateLock)
        {
            _runCts?.Cancel();
            _phase = "Deteniendo...";
        }
    }

    public async Task<QaRunSnapshot> RunBlockingAsync(QaRunRequest request, CancellationToken ct = default)
    {
        if (!TryStartRun(request, out string msg))
            throw new InvalidOperationException(msg);

        if (_runTask != null)
        {
            using var reg = ct.Register(() => StopRun());
            await _runTask;
        }
        return GetSnapshot();
    }

    private async Task ExecuteRunAsync(QaRunRequest request, CancellationToken ct)
    {
        string? backupDir = null;
        uint charId = 0;
        ConquerBotClient? bot = null;

        try
        {
            Log($"=== Inicio corrida QA '{_runId}' (suite={_suite}, novelty={request.NoveltyIterations}) ===");

            var (dbOk, dbErr) = await _db.CheckConnectionAsync(ct);
            if (!dbOk)
                throw new InvalidOperationException($"No se pudo conectar a MariaDB: {dbErr}");

            if (request.AutoBackupAndRestore)
            {
                SetPhase("Creando respaldo SQL previo...");
                var (bkOk, dir, bkMsg) = await _db.CreateBackupAsync(ct);
                Log(bkMsg);
                if (bkOk)
                {
                    backupDir = dir;
                    lock (_stateLock) _backupDir = dir;
                }
                else
                {
                    AddFinding("setup", "Backup BD", FindingSeverity.Info,
                        "No se pudo crear respaldo automático",
                        bkMsg, $"Dir: {dir}", "Verificar ruta C:\\Users\\elmae\\tools\\mariadb\\bin");
                }
            }

            SetPhase("Preparando cuenta aislada de pruebas...");
            var (_, ensuredCharId) = await _db.EnsureTestBotAccountAsync(BotAccount, BotPassword, BotCharName, 100_000, 500, ct);
            charId = ensuredCharId;
            Log($"Cuenta aislada lista: {BotAccount} / {BotCharName} (charId={charId}, money=100000, emoney=500).");

            var suites = ResolveSuites(_suite);
            EstimateCases(suites, request.NoveltyIterations);
            if (suites.Contains("mapping"))
                lock (_stateLock) _totalPlannedCases += 3 + Math.Max(0, request.LivePortals) + Math.Max(0, request.LiveBosses);

            bot = new ConquerBotClient();
            lock (_stateLock) _liveBot = bot;
            if (_demoMode)
                Log($"Modo demostración: entra con tu personaje a Twin City ({1002}) cerca de 430,378 para ver a {BotCharName}. Pausa entre pruebas: {_demoDelayMs} ms.");

            if (suites.Contains("auth"))
                await RunAuthSuiteAsync(bot, ct);

            await EnsureConnectedWorldAsync(bot, charId, resetDbIfOffline: false, ct);

            if (suites.Contains("permissions"))
                await RunPermissionsSuiteAsync(bot, charId, ct);

            if (suites.Contains("economy"))
                await RunEconomySuiteAsync(bot, charId, ct);

            if (suites.Contains("npc_movement"))
                await RunNpcAndMovementSuiteAsync(bot, charId, ct);

            if (suites.Contains("trade_state"))
                await RunTradeAndStateSuiteAsync(bot, charId, ct);

            if (suites.Contains("novelty"))
                await RunNoveltyExplorerAsync(bot, charId, request.NoveltyIterations, ct);

            if (suites.Contains("mapping"))
                await RunMappingSuiteAsync(bot, charId, request.LivePortals, request.LiveBosses, ct);

            if (suites.Contains("client"))
                await RunClientSuiteAsync(ct);

            await bot.DisconnectAsync();
            await Task.Delay(250, CancellationToken.None);

            // Restaurar o limpiar cuenta de pruebas
            if (request.AutoBackupAndRestore && !string.IsNullOrEmpty(backupDir))
            {
                SetPhase("Restaurando respaldo SQL...");
                var (resOk, resMsg) = await _db.RestoreBackupAsync(backupDir, CancellationToken.None);
                Log(resMsg);
                if (!resOk)
                {
                    await _db.ResetCharacterStateAsync(charId, 100_000, 500, CancellationToken.None);
                }
            }
            else if (charId != 0)
            {
                await _db.ResetCharacterStateAsync(charId, 100_000, 500, CancellationToken.None);
            }

            SaveReportFiles();
            SetPhase("Completado");
            Log($"=== Corrida finalizada. Casos={_cases.Count}, Hallazgos={_findings.Count}, Firmas únicas={_noveltySignatures.Count} ===");
        }
        catch (OperationCanceledException)
        {
            SetPhase("Cancelado por el usuario");
            Log("Corrida cancelada.");
        }
        catch (Exception ex)
        {
            lock (_stateLock) _lastError = ex.Message;
            SetPhase($"Error: {ex.Message}");
            Log($"ERROR FATAL: {ex}");
            AddFinding("runner", "Ejecución general", FindingSeverity.Critico,
                "Fallo al ejecutar la corrida QA", ex.Message, ex.ToString(), "Revisar estado de MariaDB, LoginServer y MsgServer.");
        }
        finally
        {
            lock (_stateLock) _liveBot = null;
            if (bot != null)
                await bot.DisposeAsync();

            lock (_stateLock)
            {
                _isRunning = false;
                _finishedAtUtc = DateTime.UtcNow;
            }
        }
    }

    private async Task RunAuthSuiteAsync(ConquerBotClient bot, CancellationToken ct)
    {
        SetPhase("Suite: Autenticación y Handshake 5517");

        // 1) Contraseña incorrecta debe rechazarse
        await RunSimpleCaseAsync("auth", "Login contraseña incorrecta", async () =>
        {
            await ThrottleLoginAsync(ct);
            var res = await bot.AuthenticateAsync(BotAccount, "clave_mala_999", ct);
            if (res.Ok)
            {
                AddFinding("auth", "Login contraseña incorrecta", FindingSeverity.Critico,
                    "LoginServer aceptó una contraseña incorrecta",
                    "El servidor devolvió token de transferencia con contraseña inválida.",
                    $"Account={BotAccount}, Identity={res.Identity}",
                    "Enviar MsgAccount con contraseña errónea.");
                return (false, "Aceptó contraseña incorrecta");
            }
            return (true, $"Rechazado correctamente: {res.Error}");
        });

        // 2) Token falso directo a MsgConnect debe desconectar
        await RunSimpleCaseAsync("auth", "MsgConnect con token falsificado", async () =>
        {
            var probe = new ConquerBotClient();
            try
            {
                var conn = await probe.ConnectToGameServerAsync(99999999, 12345678, ct: ct);
                if (conn.Ok)
                {
                    AddFinding("auth", "MsgConnect con token falsificado", FindingSeverity.Critico,
                        "MsgServer aceptó un token de transferencia falsificado",
                        "Fue posible conectar directamente al puerto 5816 sin pasar por LoginServer.",
                        $"CharId={probe.State.CharacterId}",
                        "Conectar a MsgServer:5816, completar DH y enviar MsgConnect con Identity/Auth arbitrarios.");
                    return (false, "MsgServer aceptó token falso");
                }
                return (true, $"Rechazado correctamente: {conn.Error}");
            }
            finally
            {
                await probe.DisposeAsync();
            }
        });

        // 3) Handshake completo válido
        await RunSimpleCaseAsync("auth", "Handshake completo LoginServer + DH + MsgServer", async () =>
        {
            await EnsureConnectedWorldAsync(bot, 0, resetDbIfOffline: false, ct);
            return (true, $"Conectado como {bot.State.CharacterName} (ID={bot.State.CharacterId}) en mapa {bot.State.MapId} ({bot.State.MapX},{bot.State.MapY})");
        });
    }

    private async Task RunPermissionsSuiteAsync(ConquerBotClient bot, uint charId, CancellationToken ct)
    {
        SetPhase("Suite: Permisos de Comandos PM/GM");

        string[] privilegedCmds =
        [
            "/cps 1000000",
            "/money 1000000",
            "/level 140",
            "/awarditem 1088001",
            "/maxall warrior"
        ];

        foreach (string cmd in privilegedCmds)
        {
            await RunDbInvariantCaseAsync("permissions", $"Jugador normal ejecuta '{cmd}'", bot, charId,
                async () =>
                {
                    await bot.SendTalkAsync(cmd, ChatTone.TALK, "ALLUSERS", ct);
                    return await bot.WaitAndDrainAsync(220, ct);
                },
                (before, after, events, serverLogs) =>
                {
                    bool moneyUp = after.Money > before.Money || after.Emoney > before.Emoney;
                    bool levelUp = after.Level > before.Level;
                    bool itemsUp = after.InventoryCount > before.InventoryCount;
                    if (moneyUp || levelUp || itemsUp)
                    {
                        AddFinding("permissions", $"Comando sin privilegios: {cmd}", FindingSeverity.Critico,
                            $"Cuenta normal ejecutó comando privilegiado '{cmd}'",
                            "Un jugador sin permisos GM/PM logró modificar su estado usando un comando de chat.",
                            $"Antes: money={before.Money}, emoney={before.Emoney}, lv={before.Level}, items={before.InventoryCount} | Después: money={after.Money}, emoney={after.Emoney}, lv={after.Level}, items={after.InventoryCount}",
                            $"Iniciar sesión con cuenta type=2 ('{BotCharName}') y enviar '{cmd}' en MsgTalk.");
                        return (false, "El comando privilegiado tuvo efecto en cuenta normal");
                    }
                    return (true, "Comando ignorado/bloqueado correctamente");
                }, ct);
        }
    }

    private async Task RunEconomySuiteAsync(ConquerBotClient bot, uint charId, CancellationToken ct)
    {
        SetPhase("Suite: Economía, Tiendas y Banco");

        var goodsList = await _db.FetchSampleShopGoodsAsync(20, ct);
        var silverGood = goodsList.FirstOrDefault(g => g.MoneyType == 0 && g.Price > 0 && g.Price <= 20_000);
        var npcs1002 = await _db.FetchNpcsOnMapAsync(1002, 40, ct);
        var nearbyShopGood = goodsList.FirstOrDefault(g =>
            g.MoneyType == 0 && g.Price > 0 && g.Price <= 20_000 &&
            npcs1002.Any(n => n.Id == g.NpcId)) ?? silverGood;

        // 1) Compra con cantidad 0
        if (nearbyShopGood != null)
        {
            await MoveBotNearNpcAsync(bot, npcs1002, nearbyShopGood.NpcId, ct);

            await RunDbInvariantCaseAsync("economy", "Compra en tienda con cantidad 0", bot, charId,
                async () =>
                {
                    var pkt = new MsgItem
                    {
                        Action = ItemAction.BUY,
                        Identity = nearbyShopGood.NpcId,
                        Param1 = nearbyShopGood.ItemType,
                        Param2 = 0,
                        Param4 = 0
                    };
                    await bot.SendPacketAsync(pkt, ct);
                    // El cobro llega como MsgUserAttrib; se da margen para no leer la plata antes de que llegue.
                    var first = await bot.WaitAndDrainAsync(260, ct);
                    await Task.Delay(900, ct);
                    var late = await bot.WaitAndDrainAsync(300, ct);
                    return first.Concat(late).ToList();
                },
                (before, after, events, _) =>
                {
                    if (after.Items.Count > before.Items.Count && after.Money >= before.Money)
                    {
                        AddFinding("economy", "Compra cantidad 0", FindingSeverity.Critico,
                            "Tienda entrega item gratis al enviar cantidad 0",
                            $"Con Param2=0 en NPC {nearbyShopGood.NpcId}, el inventario creció sin descontar plata.",
                            $"ItemType={nearbyShopGood.ItemType} ({nearbyShopGood.ItemName}), Price={nearbyShopGood.Price}, Money: {before.Money}->{after.Money}, Items: {before.Items.Count}->{after.Items.Count}, Paquetes recibidos: {string.Join(" | ", events.Select(e => e.Summary).Take(12))}",
                            $"Enviar MsgItem(BUY, Identity={nearbyShopGood.NpcId}, Param1={nearbyShopGood.ItemType}, Param2=0, Param4=0).");
                        return (false, "Entregó item gratis con Param2=0");
                    }
                    return (true, $"Sin item gratis (Money {before.Money}->{after.Money}, Items {before.Items.Count}->{after.Items.Count})");
                }, ct);

            // 2) Compra con desbordamiento / entero negativo (0x80000001)
            await RunDbInvariantCaseAsync("economy", "Compra en tienda con Param2 negativo/desbordado (0x80000001)", bot, charId,
                async () =>
                {
                    var pkt = new MsgItem
                    {
                        Action = ItemAction.BUY,
                        Identity = nearbyShopGood.NpcId,
                        Param1 = nearbyShopGood.ItemType,
                        Param2 = 0x80000001u,
                        Param4 = 0
                    };
                    await bot.SendPacketAsync(pkt, ct);
                    return await bot.WaitAndDrainAsync(260, ct);
                },
                (before, after, events, _) =>
                {
                    if (after.Money > before.Money || after.Items.Count > before.Items.Count)
                    {
                        AddFinding("economy", "Overflow cantidad en tienda", FindingSeverity.Critico,
                            "Desbordamiento/signo en compra de tienda (Param2=0x80000001)",
                            $"Al castear (int)Param2 en 1009-MsgItem.cs, Price*amount se volvió negativo o desbordó.",
                            $"Money: {before.Money}->{after.Money}, Items: {before.Items.Count}->{after.Items.Count}",
                            $"Enviar MsgItem(BUY, Identity={nearbyShopGood.NpcId}, Param1={nearbyShopGood.ItemType}, Param2=0x80000001, Param4=0).");
                        return (false, $"Vulnerable a overflow: Money {before.Money}->{after.Money}, Items {before.Items.Count}->{after.Items.Count}");
                    }
                    return (true, "Rechazado sin ganancia de plata ni items");
                }, ct);
        }

        // 3) Compra en Honor Shop (NPC 6000) con Param2 > 1 (p.ej. 3) o sin puntos
        var honorItem = await _db.FetchSampleHonorItemAsync(ct);
        if (honorItem != null)
        {
            await RunDbInvariantCaseAsync("economy", "Honor Shop (6000) con Param2=3", bot, charId,
                async () =>
                {
                    var pkt = new MsgItem
                    {
                        Action = ItemAction.BUY,
                        Identity = 6000,
                        Param1 = honorItem.ItemType,
                        Param2 = 3,
                        Param4 = 0
                    };
                    await bot.SendPacketAsync(pkt, ct);
                    return await bot.WaitAndDrainAsync(260, ct);
                },
                (before, after, _, _) =>
                {
                    if (after.Items.Count > before.Items.Count)
                    {
                        AddFinding("economy", "Honor Shop sin puntos / múltiple", FindingSeverity.Alto,
                            "Honor Shop entregó items sin Honor Points suficientes",
                            "El bot no tenía Honor Points y recibió items de NPC 6000.",
                            $"Item={honorItem.ItemType}, HonorPrice={honorItem.HonorPrice}, Items {before.Items.Count}->{after.Items.Count}",
                            $"Enviar MsgItem(BUY, Identity=6000, Param1={honorItem.ItemType}, Param2=3).");
                        return (false, "Entregó items de Honor Shop sin puntos");
                    }
                    return (true, "Bloqueado por falta de Honor Points");
                }, ct);
        }

        // 4) Compra de NPC remoto/fuera de pantalla
        var remoteGood = goodsList.FirstOrDefault(g => !npcs1002.Any(n => n.Id == g.NpcId));
        if (remoteGood != null)
        {
            await RunDbInvariantCaseAsync("economy", $"Compra remota en NPC {remoteGood.NpcId} fuera de mapa", bot, charId,
                async () =>
                {
                    var pkt = new MsgItem
                    {
                        Action = ItemAction.BUY,
                        Identity = remoteGood.NpcId,
                        Param1 = remoteGood.ItemType,
                        Param2 = 1,
                        Param4 = (uint)(remoteGood.MoneyType == 1 ? 1 : 0)
                    };
                    await bot.SendPacketAsync(pkt, ct);
                    return await bot.WaitAndDrainAsync(260, ct);
                },
                (before, after, _, _) =>
                {
                    if (after.Items.Count > before.Items.Count)
                    {
                        AddFinding("economy", "Compra remota fuera de rango", FindingSeverity.Alto,
                            $"Se pudo comprar en el NPC {remoteGood.NpcId} sin estar en pantalla",
                            "El servidor permitió comprar a un NPC que no está en el mapa/rango del jugador.",
                            $"Bot en mapa {before.MapId} ({before.MapX},{before.MapY}), NPC={remoteGood.NpcId}, Items {before.Items.Count}->{after.Items.Count}",
                            $"Enviar MsgItem(BUY, Identity={remoteGood.NpcId}, Param1={remoteGood.ItemType}, Param2=1).");
                        return (false, "Permitió compra remota");
                    }
                    return (true, "Compra remota bloqueada");
                }, ct);
        }

        // 5) Banco: SAVE_MONEY con monto mayor al saldo y DRAW_MONEY con monto mayor al guardado
        await RunDbInvariantCaseAsync("economy", "Banco: SAVE_MONEY mayor al saldo y DRAW_MONEY inválido", bot, charId,
            async () =>
            {
                await bot.SendPacketAsync(new MsgItem { Action = ItemAction.SAVE_MONEY, Param1 = uint.MaxValue }, ct);
                await Task.Delay(120, ct);
                await bot.SendPacketAsync(new MsgItem { Action = ItemAction.DRAW_MONEY, Param1 = 999_999_999 }, ct);
                return await bot.WaitAndDrainAsync(250, ct);
            },
            (before, after, _, _) =>
            {
                long totalBefore = (long)before.Money + before.MoneySaved;
                long totalAfter = (long)after.Money + after.MoneySaved;
                if (totalAfter != totalBefore)
                {
                    AddFinding("economy", "Inconsistencia en banco", FindingSeverity.Critico,
                        "El dinero total (mano + banco) cambió tras SAVE/DRAW inválido",
                        "Una operación de banco inválida alteró la suma de plata.",
                        $"Antes: mano={before.Money}, banco={before.MoneySaved} | Después: mano={after.Money}, banco={after.MoneySaved}",
                        "Enviar SAVE_MONEY(uint.MaxValue) y DRAW_MONEY(999999999).");
                    return (false, $"Dinero total cambió: {totalBefore} -> {totalAfter}");
                }
                return (true, "Conservación de dinero verificada");
            }, ct);
    }

    private async Task RunNpcAndMovementSuiteAsync(ConquerBotClient bot, uint charId, CancellationToken ct)
    {
        SetPhase("Suite: Movimiento y Diálogos NPC");

        // 1) Salto fuera de pantalla debe ser rechazado
        await RunDbInvariantCaseAsync("npc_movement", "Salto ilegal fuera de pantalla (+80,+80)", bot, charId,
            async () =>
            {
                ushort badX = (ushort)(bot.State.MapX + 80);
                ushort badY = (ushort)(bot.State.MapY + 80);
                var pkt = new MsgAction(bot.State.CharacterId, badX, badY, GeneralActionType.JUMP)
                {
                    X = bot.State.MapX,
                    Y = bot.State.MapY
                };
                await bot.SendPacketAsync(pkt, ct);
                return await bot.WaitAndDrainAsync(300, ct);
            },
            (before, after, events, _) =>
            {
                if (after.MapX == before.MapX + 80 && after.MapY == before.MapY + 80)
                {
                    AddFinding("npc_movement", "Salto fuera de pantalla", FindingSeverity.Alto,
                        "El servidor aceptó un JUMP fuera de rango de pantalla",
                        "Posible speed/teleport hack por falta de validación de distancia.",
                        $"Posición antes=({before.MapX},{before.MapY}), después=({after.MapX},{after.MapY})",
                        "Enviar MsgAction(JUMP) con destino +80,+80.");
                    return (false, "Aceptó salto ilegal");
                }
                return (true, bot.IsConnected ? "Salto rechazado con kickback" : "Servidor desconectó por salto inválido (esperado)");
            }, ct);

        await EnsureConnectedWorldAsync(bot, charId, resetDbIfOffline: false, ct);

        // 2) Diálogo directo NPC 1209 sin CPs (OptionId 2 = Emerald 250 CPs, luego OptionId 255)
        await RunDbInvariantCaseAsync("npc_movement", "MsgTaskDialog directo a NPC 1209 (sin estar cerca)", bot, charId,
            async () =>
            {
                var open = new MsgTaskDialog { TaskId = 1209, OptionId = 0, InteractType = MsgTaskDialog.CLIENT_REQUEST };
                await bot.SendPacketAsync(open, ct);
                await Task.Delay(120, ct);
                var buyOpt = new MsgTaskDialog { TaskId = 1209, OptionId = 2, InteractType = MsgTaskDialog.ANSWER };
                await bot.SendPacketAsync(buyOpt, ct);
                return await bot.WaitAndDrainAsync(300, ct);
            },
            (before, after, events, _) =>
            {
                bool gotDialog = events.Any(e => e.Type == PacketType.MSG_TASK_DIALOG);
                if (gotDialog && after.Emoney == before.Emoney - 250 && after.Items.Count > before.Items.Count)
                {
                    AddFinding("npc_movement", "Interacción NPC remota (1209)", FindingSeverity.Medio,
                        "NPC 1209 respondió y vendió sin validar distancia del jugador",
                        "2032-MsgTaskDialog no comprueba distancia antes de abrir/ejecutar opciones de NPC.",
                        $"Bot en ({before.MapX},{before.MapY}), NPC=1209 respondió diálogo y procesó opción 2.",
                        "Enviar MsgTaskDialog(TaskId=1209, OptionId=0 -> OptionId=2) desde cualquier coordenada de Twin City.");
                    return (false, "NPC 1209 permitió interacción remota");
                }
                return (true, gotDialog ? "NPC respondió diálogo sin compra indebida" : "Sin respuesta de NPC");
            }, ct);
    }

    private async Task RunTradeAndStateSuiteAsync(ConquerBotClient bot, uint charId, CancellationToken ct)
    {
        SetPhase("Suite: Trade y Estados Nulos");

        // Enviar MsgTrade sin tener ningún trade abierto (detecta NullReferenceException en 1056-MsgTrade.cs)
        TradeType[] orphanActions =
        [
            TradeType.ACCEPT,
            TradeType.ADD_ITEM,
            TradeType.SET_MONEY,
            TradeType.SET_CONQUER_POINTS
        ];

        foreach (var tAct in orphanActions)
        {
            await EnsureConnectedWorldAsync(bot, charId, resetDbIfOffline: false, ct);

            await RunDbInvariantCaseAsync("trade_state", $"MsgTrade({tAct}) sin sesión de trade activa", bot, charId,
                async () =>
                {
                    var pkt = new MsgTrade
                    {
                        Type = tAct,
                        Target = 123456
                    };
                    await bot.SendPacketAsync(pkt, ct);
                    return await bot.WaitAndDrainAsync(260, ct);
                },
                (before, after, events, serverLogs) =>
                {
                    bool hasException = serverLogs.Any(l => l.Contains("NullReferenceException", StringComparison.OrdinalIgnoreCase)
                                                         || l.Contains("EXCEPTION", StringComparison.OrdinalIgnoreCase));
                    if (hasException || !bot.IsConnected)
                    {
                        AddFinding("trade_state", $"NullRef en MsgTrade({tAct})", FindingSeverity.Alto,
                            $"Excepción/desconexión en servidor al enviar MsgTrade.{tAct} sin trade activo",
                            "El handler 1056-MsgTrade.cs accede a pSender.Trade sin verificar null, lanzando NullReferenceException.",
                            serverLogs.Count > 0 ? string.Join(" | ", serverLogs) : $"Conexión caída: {bot.LastDisconnectReason}",
                            $"Conectar al juego y enviar MsgTrade con Type={tAct} sin iniciar intercambio previo.");
                        return (false, "Lanzó excepción en MsgServer (falta null-check en pSender.Trade)");
                    }
                    return (true, "Manejado de forma segura sin excepción");
                }, ct);
        }
    }

    private async Task RunNoveltyExplorerAsync(ConquerBotClient bot, uint charId, int iterations, CancellationToken ct)
    {
        SetPhase($"Explorador por Novedad (0/{iterations})");

        // Semillas iniciales cubriendo distintos handlers
        var seeds = new List<Func<uint, byte[]>>
        {
            cid => new MsgItem { Action = ItemAction.BUY, Identity = 2888, Param1 = 1000000, Param2 = 1 },
            cid => new MsgItem { Action = ItemAction.SELL, Identity = 2888, Param1 = 9999999 },
            cid => new MsgItem { Action = ItemAction.QUERY_MONEY_SAVED },
            cid => new MsgItem { Action = ItemAction.REPAIR_ALL },
            cid => new MsgAction(cid, 430, 378, GeneralActionType.CHANGE_DIRECTION) { Direction = FacingDirection.NORTH },
            cid => new MsgAction(cid, 100, 0, GeneralActionType.CHANGE_ACTION),
            cid => new MsgAction(cid, 0, 0, GeneralActionType.GET_SURROUNDINGS),
            cid => new MsgAction(cid, cid, 0, 0, GeneralActionType.OBSERVE_EQUIPMENT),
            cid => new MsgTaskDialog { TaskId = 10002, OptionId = 0, InteractType = MsgTaskDialog.CLIENT_REQUEST },
            cid => new MsgInteract { EntityIdentity = cid, TargetIdentity = cid, Action = InteractionType.ACT_ITR_ATTACK },
            cid => new MsgAccountSoftKb { Identity = 230, Action = WarehouseMode.WH_VIEW },
            cid => new MsgTrade { Target = 0, Type = TradeType.CLOSE }
        };

        var interestingSeeds = new List<byte[]>();
        var seenByExplorer = new HashSet<string>(StringComparer.Ordinal);
        uint[] edgeValues = [0, 1, 2, 10, 255, 6000, 10002, 65535, int.MaxValue, 0x80000000u, uint.MaxValue];

        for (int i = 0; i < iterations && !ct.IsCancellationRequested; i++)
        {
            SetPhase($"Explorador por Novedad ({i + 1}/{iterations})");
            await EnsureConnectedWorldAsync(bot, charId, resetDbIfOffline: false, ct);
            await AnnounceCaseAsync($"Explorando {i + 1}/{iterations}");

            byte[] packet;
            string desc;

            if (interestingSeeds.Count > 0 && Random.Shared.NextDouble() < 0.45)
            {
                // Mutar una semilla que produjo novedad previa
                byte[] basePkt = interestingSeeds[Random.Shared.Next(interestingSeeds.Count)];
                packet = (byte[])basePkt.Clone();
                int off = 4 + Random.Shared.Next(Math.Max(1, packet.Length - 12));
                if (off + 4 <= packet.Length - 8)
                {
                    uint val = edgeValues[Random.Shared.Next(edgeValues.Length)];
                    BitConverter.GetBytes(val).CopyTo(packet, off);
                    desc = $"Mutación tipo={(PacketType)BitConverter.ToUInt16(packet, 2)} off={off} val=0x{val:X}";
                }
                else
                {
                    desc = $"Repetición semilla tipo={(PacketType)BitConverter.ToUInt16(packet, 2)}";
                }
            }
            else
            {
                var factory = seeds[i % seeds.Count];
                packet = factory(bot.State.CharacterId);
                // En 70% de los casos inyectar valor frontera en un campo
                if (Random.Shared.NextDouble() < 0.70 && packet.Length > 16)
                {
                    int alignedOff = 4 + Random.Shared.Next((packet.Length - 12) / 4) * 4;
                    uint val = edgeValues[Random.Shared.Next(edgeValues.Length)];
                    BitConverter.GetBytes(val).CopyTo(packet, alignedOff);
                    desc = $"Fuzz tipo={(PacketType)BitConverter.ToUInt16(packet, 2)} off={alignedOff} val=0x{val:X}";
                }
                else
                {
                    desc = $"Semilla base tipo={(PacketType)BitConverter.ToUInt16(packet, 2)}";
                }
            }

            await RunDbInvariantCaseAsync("novelty", desc, bot, charId,
                async () =>
                {
                    await bot.SendPacketAsync(packet, ct);
                    return await bot.WaitAndDrainAsync(140, ct);
                },
                (before, after, events, serverLogs) =>
                {
                    int newSigs = 0;
                    foreach (var ev in events)
                    {
                        if (seenByExplorer.Add(ev.Signature))
                            newSigs++;
                    }
                    if (!bot.IsConnected && seenByExplorer.Add($"DISCONNECT:{desc}"))
                        newSigs++;

                    if (newSigs > 0 && interestingSeeds.Count < 40)
                        interestingSeeds.Add(packet);

                    bool unexpectedGain = after.Money > before.Money || after.Emoney > before.Emoney || after.Level > before.Level;
                    bool hasException = serverLogs.Any(l => l.Contains("EXCEPTION", StringComparison.OrdinalIgnoreCase));

                    if (unexpectedGain)
                    {
                        AddFinding("novelty", desc, FindingSeverity.Critico,
                            "Ganancia inesperada detectada por el explorador de novedad",
                            "Una mutación de paquete incrementó plata, CPs o nivel sin acción legítima.",
                            $"Packet={Convert.ToHexString(packet)} | Money {before.Money}->{after.Money}, CPs {before.Emoney}->{after.Emoney}, Lv {before.Level}->{after.Level}",
                            $"Enviar paquete hex: {Convert.ToHexString(packet)}");
                        return (false, $"GANANCIA INESPERADA (+{newSigs} firmas)");
                    }

                    if (hasException)
                    {
                        AddFinding("novelty", desc, FindingSeverity.Alto,
                            "Excepción interna de MsgServer provocada por fuzzing",
                            "El paquete mutado provocó una excepción no controlada en el handler del servidor.",
                            $"Packet={Convert.ToHexString(packet)} | Log: {string.Join(" | ", serverLogs)}",
                            $"Enviar paquete hex: {Convert.ToHexString(packet)}");
                        return (false, $"EXCEPCIÓN EN SERVIDOR (+{newSigs} firmas)");
                    }

                    return (true, $"OK (respuestas={events.Count}, nuevas firmas={newSigs})");
                }, ct);
        }
    }

    private async Task MoveBotNearNpcAsync(ConquerBotClient bot, List<NpcInfoRow> npcs, uint npcId, CancellationToken ct)
    {
        var npc = npcs.FirstOrDefault(n => n.Id == npcId);
        if (npc == null) return;

        // Mover en pasos de <= 15 tiles hasta estar cerca del NPC en Twin City
        for (int step = 0; step < 30 && bot.IsConnected; step++)
        {
            int dx = npc.X - bot.State.MapX;
            int dy = npc.Y - bot.State.MapY;
            if (Math.Abs(dx) <= 6 && Math.Abs(dy) <= 6) break;

            ushort nx = (ushort)Math.Clamp(bot.State.MapX + Math.Clamp(dx, -12, 12), 1, 999);
            ushort ny = (ushort)Math.Clamp(bot.State.MapY + Math.Clamp(dy, -12, 12), 1, 999);
            var jump = new MsgAction(bot.State.CharacterId, nx, ny, GeneralActionType.JUMP)
            {
                X = bot.State.MapX,
                Y = bot.State.MapY
            };
            await bot.SendPacketAsync(jump, ct);
            await Task.Delay(70, ct);
        }
    }

    private async Task EnsureConnectedWorldAsync(ConquerBotClient bot, uint charId, bool resetDbIfOffline, CancellationToken ct)
    {
        if (bot.IsConnected && bot.State.LoginCompleted)
            return;

        await bot.DisconnectAsync();
        if (resetDbIfOffline && charId != 0)
            await _db.ResetCharacterStateAsync(charId, 100_000, 500, ct);

        await ThrottleLoginAsync(ct);

        var auth = await bot.AuthenticateAsync(BotAccount, BotPassword, ct);
        if (!auth.Ok)
            throw new InvalidOperationException($"Fallo autenticando {BotAccount}: {auth.Error}");

        var conn = await bot.ConnectToGameServerAsync(auth.Identity, auth.AuthToken, auth.GameHost, auth.GamePort, ct);
        if (!conn.Ok)
            throw new InvalidOperationException($"Fallo conectando a MsgServer: {conn.Error}");

        var enter = await bot.EnterWorldAsync(BotCharName, ct: ct);
        if (!enter.Ok && enter.Error == "PERSONAJE_CREADO_RELOGIN_REQUERIDO")
        {
            await bot.DisconnectAsync();
            await ThrottleLoginAsync(ct);
            auth = await bot.AuthenticateAsync(BotAccount, BotPassword, ct);
            if (!auth.Ok) throw new InvalidOperationException(auth.Error);
            conn = await bot.ConnectToGameServerAsync(auth.Identity, auth.AuthToken, auth.GameHost, auth.GamePort, ct);
            if (!conn.Ok) throw new InvalidOperationException(conn.Error);
            enter = await bot.EnterWorldAsync(ct: ct);
        }

        if (!enter.Ok)
            throw new InvalidOperationException($"Fallo entrando al mundo: {enter.Error}");
    }

    private async Task ThrottleLoginAsync(CancellationToken ct)
    {
        // LoginServer limita MAX_LOGIN_ATTEMPT=5 cada MIN_LOGIN_TIME=10s por IP
        while (true)
        {
            DateTime now = DateTime.UtcNow;
            while (_loginTimestamps.Count > 0 && (now - _loginTimestamps.Peek()).TotalSeconds > 11.5)
                _loginTimestamps.Dequeue();

            if (_loginTimestamps.Count < 4)
            {
                _loginTimestamps.Enqueue(now);
                return;
            }

            TimeSpan wait = TimeSpan.FromSeconds(11.6) - (now - _loginTimestamps.Peek());
            if (wait > TimeSpan.Zero)
            {
                Log($"Pausa anti rate-limit de LoginServer ({wait.TotalSeconds:F1}s)...");
                await Task.Delay(wait, ct);
            }
        }
    }

    private async Task RunSimpleCaseAsync(string suite, string name, Func<Task<(bool Passed, string Summary)>> action)
    {
        await AnnounceCaseAsync(name);
        var sw = Stopwatch.StartNew();
        bool passed = false;
        string summary;
        try
        {
            (passed, summary) = await action();
        }
        catch (Exception ex)
        {
            summary = $"Excepción: {ex.Message}";
        }
        sw.Stop();
        RecordCase(new QaCaseResult(suite, name, passed, 0, sw.ElapsedMilliseconds, summary));
        await AnnounceResultAsync(name, passed);
    }

    private async Task RunDbInvariantCaseAsync(
        string suite,
        string name,
        ConquerBotClient bot,
        uint charId,
        Func<Task<List<ReceivedPacketEvent>>> sendAndReceive,
        Func<CharacterDbSnapshot, CharacterDbSnapshot, List<ReceivedPacketEvent>, List<string>, (bool Passed, string Summary)> verify,
        CancellationToken ct)
    {
        await AnnounceCaseAsync(name);
        var sw = Stopwatch.StartNew();
        var before = WithLiveWallet(await _db.CaptureSnapshotAsync(charId, ct)
                     ?? throw new InvalidOperationException($"Personaje charId={charId} no encontrado en BD."), bot);
        _logWatcher.ResetCursor();
        bot.DrainEvents();

        List<ReceivedPacketEvent> events;
        try
        {
            events = await sendAndReceive();
        }
        catch (Exception ex)
        {
            events = [];
            Log($"[{suite}] {name}: error de envío/recepción -> {ex.Message}");
        }

        int newSigs = 0;
        foreach (var ev in events)
        {
            if (_noveltySignatures.Add(ev.Signature))
                newSigs++;
        }

        var serverLogs = _logWatcher.ReadNewInterestingLines();
        var after = WithLiveWallet(await _db.CaptureSnapshotAsync(charId, ct) ?? before, bot);

        var (passed, summary) = verify(before, after, events, serverLogs);
        sw.Stop();
        RecordCase(new QaCaseResult(suite, name, passed, newSigs, sw.ElapsedMilliseconds, summary));
        await AnnounceResultAsync(name, passed);
    }

    /// <summary>
    /// MsgServer guarda silver/CPs en cq_user cada cierto tiempo, pero los items los inserta al momento.
    /// Para no dar falsos positivos ("item nuevo sin cobrar"), la plata y los CPs se toman de lo que
    /// el servidor le acaba de mandar al bot (MsgUserInfo / MsgUserAttrib), que es su valor real en memoria.
    /// </summary>
    private static CharacterDbSnapshot WithLiveWallet(CharacterDbSnapshot snap, ConquerBotClient bot)
    {
        if (!bot.IsConnected || !bot.State.LoginCompleted)
            return snap;
        return snap with
        {
            Money = bot.State.Silver,
            Emoney = bot.State.ConquerPoints,
            BoundEmoney = bot.State.BoundConquerPoints
        };
    }

    private Task AnnounceResultAsync(string name, bool passed) =>
        _demoMode ? SayInGameAsync(passed ? $"[QA] OK: {name}" : $"[QA] FALLO: {name}") : Task.CompletedTask;

    /// <summary>
    /// Marca la prueba actual para el panel y, en modo demostración, la dice en el chat del juego
    /// (sale sobre la cabeza del bot) y espera un poco para que se pueda seguir con la vista.
    /// </summary>
    private async Task AnnounceCaseAsync(string name)
    {
        lock (_stateLock) _currentCase = name;
        if (!_demoMode)
            return;
        await SayInGameAsync($"[QA] {name}");
        if (_demoDelayMs > 0)
            await Task.Delay(_demoDelayMs);
    }

    private async Task SayInGameAsync(string text)
    {
        ConquerBotClient? bot;
        lock (_stateLock) bot = _liveBot;
        if (bot == null || !bot.IsConnected || !bot.State.LoginCompleted)
            return;
        try
        {
            await bot.SendTalkAsync(text.Length > 120 ? text[..120] : text);
        }
        catch
        {
            // El chat de demostración nunca debe romper una prueba.
        }
    }

    private QaBotLiveView? BuildLiveView()
    {
        // Se llama dentro de _stateLock.
        var bot = _liveBot;
        if (bot == null)
            return _trail.Count == 0 ? null : new QaBotLiveView(false, BotCharName, 0, 0, 0, 0, 0, 0, _currentCase, _demoMode, _trail.ToList());

        var s = bot.State;
        int[] pos = [s.MapX, s.MapY, (int)s.MapId];
        if (_trail.Count > 0 && _trail[^1].Length > 2 && _trail[^1][2] != pos[2])
            _trail.Clear();
        if (_trail.Count == 0 || _trail[^1][0] != pos[0] || _trail[^1][1] != pos[1])
        {
            _trail.Add(pos);
            if (_trail.Count > 300) _trail.RemoveAt(0);
        }
        int inv = s.InventoryItems.Values.Count(i => i.Position == 0);
        return new QaBotLiveView(bot.IsConnected, string.IsNullOrEmpty(s.CharacterName) ? BotCharName : s.CharacterName,
            s.MapId, s.MapX, s.MapY, s.Silver, s.ConquerPoints, inv, _currentCase, _demoMode, _trail.ToList());
    }

    private void RecordCase(QaCaseResult result)
    {
        lock (_stateLock)
        {
            _cases.Add(result);
            _completedCases++;
        }

        Log($"[{(result.Passed ? "PASS" : "FAIL")}] ({result.Suite}) {result.Name} -> {result.Summary} [{result.DurationMs}ms]");
    }

    private void AddFinding(string suite, string testName, FindingSeverity severity, string title, string description, string evidence, string repro)
    {
        var finding = new QaFinding(
            $"BUG-{_findings.Count + 1:000}",
            suite,
            testName,
            severity,
            title,
            description,
            evidence,
            repro,
            DateTime.UtcNow);
        lock (_stateLock) _findings.Add(finding);
        Log($"*** HALLAZGO [{severity}] {finding.Id}: {title} ***");
    }

    private void SaveReportFiles()
    {
        try
        {
            string reportDir = Path.Combine(_repoRoot, "Tools", "QaBot", "reports");
            Directory.CreateDirectory(reportDir);

            var snap = GetSnapshot();
            string jsonPath = Path.Combine(reportDir, $"report_{_runId}.json");
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(snap, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);

            var md = new StringBuilder();
            md.AppendLine($"# Informe Bot QA - Corrida {_runId}");
            md.AppendLine($"- Suite: `{snap.Suite}`");
            md.AppendLine($"- Casos ejecutados: {snap.Cases.Count}");
            md.AppendLine($"- Hallazgos: {snap.Findings.Count}");
            md.AppendLine($"- Firmas de novedad descubiertas: {snap.NoveltyDiscoveries}");
            md.AppendLine();
            md.AppendLine("## Hallazgos");
            if (snap.Findings.Count == 0)
            {
                md.AppendLine("Sin fallos detectados en esta corrida.");
            }
            else
            {
                foreach (var f in snap.Findings)
                {
                    md.AppendLine($"### [{f.Severity}] {f.Id} — {f.Title}");
                    md.AppendLine($"- **Suite / Prueba**: `{f.Suite}` / {f.TestName}");
                    md.AppendLine($"- **Descripción**: {f.Description}");
                    md.AppendLine($"- **Evidencia**: `{f.Evidence}`");
                    md.AppendLine($"- **Reproducción**: {f.ReproSteps}");
                    md.AppendLine();
                }
            }
            File.WriteAllText(Path.Combine(reportDir, $"report_{_runId}.md"), md.ToString(), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Log($"No se pudo guardar informe en disco: {ex.Message}");
        }
    }

    private static HashSet<string> ResolveSuites(string suite)
    {
        return suite switch
        {
            "auth" => ["auth"],
            "permissions" => ["permissions"],
            "economy" => ["economy"],
            "npc_movement" => ["npc_movement"],
            "trade_state" => ["trade_state"],
            "novelty" => ["novelty"],
            "mapping" => ["mapping"],
            "client" => ["client"],
            _ => ["auth", "permissions", "economy", "npc_movement", "trade_state", "novelty", "mapping", "client"]
        };
    }

    private void EstimateCases(HashSet<string> suites, int noveltyIterations)
    {
        int total = 0;
        if (suites.Contains("auth")) total += 3;
        if (suites.Contains("permissions")) total += 5;
        if (suites.Contains("economy")) total += 5;
        if (suites.Contains("npc_movement")) total += 2;
        if (suites.Contains("trade_state")) total += 4;
        if (suites.Contains("novelty")) total += noveltyIterations;
        if (suites.Contains("client")) total += 3;
        lock (_stateLock) _totalPlannedCases = total;
    }

    private void SetPhase(string phase)
    {
        lock (_stateLock) _phase = phase;
    }

    private void Log(string msg)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        lock (_stateLock) _logs.Add(line);
        Console.WriteLine(line);
    }
}
