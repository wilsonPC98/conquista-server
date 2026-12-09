using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Utilities.Encoders;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;
using ServerCore.Security;

namespace QaBot.Protocol;

public sealed record ReceivedPacketEvent(
    DateTime TimestampUtc,
    PacketType Type,
    ushort DeclaredLength,
    byte[] RawPacket,
    string Summary,
    string Signature);

public sealed class BotWorldState
{
    public uint AccountId { get; set; }
    public uint CharacterId { get; set; }
    public string CharacterName { get; set; } = string.Empty;
    public uint MapId { get; set; } = 1002;
    public ushort MapX { get; set; } = 430;
    public ushort MapY { get; set; } = 378;
    public uint Silver { get; set; }
    public uint ConquerPoints { get; set; }
    public uint BoundConquerPoints { get; set; }
    public byte Level { get; set; }
    public uint Profession { get; set; }
    public bool NeedsCharacterCreation { get; set; }
    public bool LoginCompleted { get; set; }
    public ConcurrentDictionary<uint, MsgItemInformation> InventoryItems { get; } = new();
    public ConcurrentDictionary<uint, string> SeenNpcs { get; } = new();
    /// <summary>Jugadores y monstruos en pantalla (MsgPlayer 10014): id -> (mesh, nombre, x, y). Se vacía al cambiar de mapa.</summary>
    public ConcurrentDictionary<uint, (uint Mesh, string Name, ushort X, ushort Y)> SeenEntities { get; } = new();
    public ConcurrentQueue<string> ChatMessages { get; } = new();
    public ConcurrentQueue<string> DialogTexts { get; } = new();
}

/// <summary>
/// Cliente TCP nativo para el protocolo Conquer Online 5517 (LoginServer + MsgServer).
/// Reutiliza los cifrados y paquetes de ServerCore sin depender del cliente gráfico.
/// </summary>
public sealed class ConquerBotClient : IAsyncDisposable
{
    private const string DefaultBlowfishKey = "BC234xs45nme7HU9";
    private const int GameFooterLength = 8;
    private static readonly byte[] ClientFooter = Encoding.ASCII.GetBytes("TQClient");

    private readonly string _host;
    private readonly int _loginPort;
    private readonly int _gamePort;
    private readonly string _serverName;
    private readonly string _blowfishKey;

    private TcpClient? _gameTcp;
    private NetworkStream? _gameStream;
    private BlowfishCipher? _gameCipher;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private CancellationTokenSource? _readCts;
    private Task? _readTask;
    private volatile bool _readerAlive;

    private readonly ConcurrentQueue<ReceivedPacketEvent> _eventQueue = new();

    public BotWorldState State { get; } = new();
    public bool IsConnected => _readerAlive && _gameTcp?.Connected == true && _readCts is { IsCancellationRequested: false };
    public string? LastDisconnectReason { get; private set; }

    public ConquerBotClient(
        string host = "127.0.0.1",
        int loginPort = 9958,
        int gamePort = 5816,
        string serverName = "Conquista",
        string blowfishKey = DefaultBlowfishKey)
    {
        _host = host;
        _loginPort = loginPort;
        _gamePort = gamePort;
        _serverName = serverName;
        _blowfishKey = blowfishKey;
    }

    /// <summary>
    /// Ejecuta el flujo completo de LoginServer (1059 -> 1060 -> 1055) y devuelve el token de transferencia.
    /// </summary>
    public async Task<(bool Ok, uint Identity, uint AuthToken, string GameHost, int GamePort, string Error)> AuthenticateAsync(
        string account,
        string password,
        CancellationToken ct = default)
    {
        using var loginTcp = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        await loginTcp.ConnectAsync(_host, _loginPort, timeoutCts.Token);
        await using var stream = loginTcp.GetStream();

        var authCipher = new ClientAuthCipher();

        // 1) Recibir MsgEncryptCode (8 bytes)
        byte[] encSeedBuf = await ReadExactAsync(stream, 8, timeoutCts.Token);
        byte[] decSeedBuf = authCipher.DecryptFromServer(encSeedBuf);
        ushort seedLen = BitConverter.ToUInt16(decSeedBuf, 0);
        ushort seedType = BitConverter.ToUInt16(decSeedBuf, 2);
        if (seedLen != 8 || seedType != (ushort)PacketType.MSG_ENCRYPT_CODE)
            return (false, 0, 0, "", 0, $"Respuesta inicial inesperada de LoginServer: len={seedLen}, type={seedType}");

        int seed = BitConverter.ToInt32(decSeedBuf, 4);

        // 2) Construir MsgAccount (276 bytes, tipo 1060 = MSG_ACCOUNT1)
        byte[] msgAccount = BuildMsgAccount(account, password, _serverName, seed);
        byte[] encAccount = authCipher.EncryptToServer(msgAccount);
        await stream.WriteAsync(encAccount, timeoutCts.Token);
        await stream.FlushAsync(timeoutCts.Token);

        // 3) Recibir MsgConnectEx (12 bytes rechazo o 52 bytes éxito)
        byte[] encHdr = await ReadExactAsync(stream, 4, timeoutCts.Token);
        byte[] decHdr = authCipher.DecryptFromServer(encHdr);
        ushort replyLen = BitConverter.ToUInt16(decHdr, 0);
        ushort replyType = BitConverter.ToUInt16(decHdr, 2);
        if (replyLen < 12 || replyLen > 256)
            return (false, 0, 0, "", 0, $"Longitud inválida en MsgConnectEx: {replyLen}");

        byte[] replyBodyEnc = await ReadExactAsync(stream, replyLen - 4, timeoutCts.Token);
        byte[] replyBody = authCipher.DecryptFromServer(replyBodyEnc);
        byte[] fullReply = new byte[replyLen];
        Buffer.BlockCopy(decHdr, 0, fullReply, 0, 4);
        Buffer.BlockCopy(replyBody, 0, fullReply, 4, replyBody.Length);

        if (replyType != (ushort)PacketType.MSG_CONNECT_EX)
            return (false, 0, 0, "", 0, $"Tipo de respuesta inesperado del LoginServer: {replyType}");

        if (replyLen == 12)
        {
            var rejection = (RejectionType)BitConverter.ToUInt32(fullReply, 8);
            return (false, 0, 0, "", 0, $"Login rechazado por LoginServer: {rejection} ({(uint)rejection})");
        }

        uint encIdentity = BitConverter.ToUInt32(fullReply, 4);
        uint encAuth = BitConverter.ToUInt32(fullReply, 8);
        int parsedPort = BitConverter.ToInt32(fullReply, 12);
        string parsedIp = fullReply.Length > 20
            ? Encoding.ASCII.GetString(fullReply, 20, Math.Min(32, fullReply.Length - 20)).Trim('\0')
            : string.Empty;
        string targetHost = string.IsNullOrWhiteSpace(parsedIp) ? _host : parsedIp;
        int targetPort = parsedPort > 0 ? parsedPort : _gamePort;
        return (true, encIdentity, encAuth, targetHost, targetPort, string.Empty);
    }

    /// <summary>
    /// Conecta a MsgServer, realiza DH + Blowfish y envía MsgConnect (1052).
    /// </summary>
    public async Task<(bool Ok, string Error)> ConnectToGameServerAsync(
        uint encryptedIdentity,
        uint encryptedAuth,
        string? overrideHost = null,
        int? overridePort = null,
        CancellationToken ct = default)
    {
        await DisconnectAsync();
        ResetStateForSession();

        string host = string.IsNullOrWhiteSpace(overrideHost) ? _host : overrideHost;
        int port = overridePort is > 0 ? overridePort.Value : _gamePort;

        _gameTcp = new TcpClient { NoDelay = true };
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        await _gameTcp.ConnectAsync(host, port, timeoutCts.Token);
        _gameStream = _gameTcp.GetStream();

        _gameCipher = new BlowfishCipher();
        _gameCipher.KeySchedule(Encoding.ASCII.GetBytes(_blowfishKey));

        // 1) Recibir KeyExchangeRequest (333 bytes exactos)
        byte[] encExchange = await ReadExactAsync(_gameStream, 333, timeoutCts.Token);
        byte[] decExchange = _gameCipher.Decrypt(encExchange, encExchange.Length);

        var dh = ParseKeyExchangeRequest(decExchange);
        if (!dh.Ok)
            return (false, $"KeyExchangeRequest inválido: {dh.Error}");

        // 2) Calcular secreto DH y responder según GameSocket.Exchange
        var priv = BigInteger.ProbablePrime(256, Random.Shared);
        var p = new BigInteger(dh.PrimeHex, 16);
        var g = new BigInteger(dh.GeneratorHex, 16);
        var serverPub = new BigInteger(dh.ServerPubKeyHex, 16);

        var clientPub = g.ModPow(priv, p);
        string clientPubHex = Hex.ToHexString(clientPub.ToByteArrayUnsigned());
        byte[] sharedSecret = serverPub.ModPow(priv, p).ToByteArrayUnsigned();

        byte[] dhResponse = BuildDhResponsePacket(clientPubHex);
        byte[] encDhResponse = _gameCipher.Encrypt(dhResponse, dhResponse.Length);
        await _gameStream.WriteAsync(encDhResponse, timeoutCts.Token);
        await _gameStream.FlushAsync(timeoutCts.Token);

        // 3) Reconfigurar Blowfish con secreto compartido e IVs
        _gameCipher.KeySchedule(sharedSecret);
        _gameCipher.SetDecryptionIV(dh.ServerEncIv);
        _gameCipher.SetEncryptionIV(dh.ServerDecIv);

        // 4) Iniciar bucle de lectura
        _readCts = new CancellationTokenSource();
        _readerAlive = true;
        _readTask = Task.Run(() => ReadLoopAsync(_readCts.Token));

        // 5) Enviar MsgConnect (1052)
        byte[] msgConnect = BuildMsgConnect(encryptedIdentity, encryptedAuth);
        await SendPacketAsync(msgConnect, timeoutCts.Token);

        // Esperar MsgUserInfo o NEW_ROLE o rechazo
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < deadline && IsConnected)
        {
            if (State.CharacterId != 0 || State.NeedsCharacterCreation)
                break;
            if (State.ChatMessages.Any(m => m.Contains("unable to process", StringComparison.OrdinalIgnoreCase)
                                         || m.Contains("already logged in", StringComparison.OrdinalIgnoreCase)))
            {
                return (false, $"MsgServer rechazó conexión: {string.Join(" | ", State.ChatMessages)}");
            }
            await Task.Delay(50, ct);
        }

        if (!IsConnected)
            return (false, $"Desconectado durante MsgConnect: {LastDisconnectReason ?? "socket cerrado"}");

        if (State.CharacterId == 0 && !State.NeedsCharacterCreation)
            return (false, "Timeout esperando MsgUserInfo o NEW_ROLE tras MsgConnect.");

        return (true, string.Empty);
    }

    /// <summary>
    /// Completa la secuencia post-login (74, 75, 76, 77, 78, 97, 132) para cargar mapa, inventario y habilidades.
    /// Si la cuenta no tiene personaje, opcionalmente lo crea con MsgRegister (1001).
    /// </summary>
    public async Task<(bool Ok, string Error)> EnterWorldAsync(
        string? createCharName = null,
        ushort body = 1003,
        ushort profession = 10,
        CancellationToken ct = default)
    {
        if (State.NeedsCharacterCreation)
        {
            if (string.IsNullOrWhiteSpace(createCharName))
                return (false, "La cuenta no tiene personaje (NEW_ROLE) y no se indicó nombre para crearlo.");

            byte[] regPacket = BuildMsgRegister(createCharName, body, profession);
            await SendPacketAsync(regPacket, ct);

            var regDeadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < regDeadline && IsConnected)
            {
                if (State.ChatMessages.Any(m => m.Contains("ANSWER_OK", StringComparison.OrdinalIgnoreCase)))
                    break;
                if (State.ChatMessages.Any(m => m.Contains("taken", StringComparison.OrdinalIgnoreCase)
                                             || m.Contains("invalid character", StringComparison.OrdinalIgnoreCase)))
                {
                    return (false, $"Error creando personaje: {string.Join(" | ", State.ChatMessages)}");
                }
                await Task.Delay(50, ct);
            }

            // Tras crear personaje, el servidor espera el reingreso o MsgConnect (según MsgRegister).
            // Si no llegó MsgUserInfo todavía, el flujo llamará de nuevo a login/connect.
            return (false, "PERSONAJE_CREADO_RELOGIN_REQUERIDO");
        }

        uint charId = State.CharacterId;
        if (charId == 0)
            return (false, "CharacterId es 0 antes de EnterWorldAsync.");

        var loginActions = new[]
        {
            GeneralActionType.SET_LOCATION,
            GeneralActionType.HOTKEYS,
            GeneralActionType.CONFIRM_FRIENDS,
            GeneralActionType.CONFIRM_PROFICIENCIES,
            GeneralActionType.CONFIRM_SPELLS,
            GeneralActionType.CONFIRM_GUILD,
            GeneralActionType.COMPLETE_LOGIN,
            // El cliente real manda tambien la accion 251: es la que deja LoginComplete = true en el servidor
            // (sin ella el servidor no envia actualizaciones de plata ni guarda al cobrar).
            GeneralActionType.UNKNOWN1
        };

        foreach (var act in loginActions)
        {
            var pkt = new MsgAction(charId, 0, 0, act);
            await SendPacketAsync(pkt, ct);
            await Task.Delay(80, ct);
        }

        // Pedir alrededores para descubrir NPCs y entidades cercanas
        await SendPacketAsync(new MsgAction(charId, 0, 0, GeneralActionType.GET_SURROUNDINGS), ct);
        await Task.Delay(400, ct);

        State.LoginCompleted = true;
        return (true, string.Empty);
    }

    public Task SendTalkAsync(string message, ChatTone tone = ChatTone.TALK, string recipient = "ALLUSERS", CancellationToken ct = default)
    {
        var pkt = new MsgTalk(message, tone)
        {
            Sender = string.IsNullOrEmpty(State.CharacterName) ? "QaBot" : State.CharacterName,
            Recipient = recipient,
            Identity = State.CharacterId
        };
        return SendPacketAsync(pkt, ct);
    }

    /// <summary>
    /// Envía un paquete construido mediante PacketStructure o arreglo de bytes.
    /// Asegura el footer de 8 bytes requerido por MsgServer (GameSocket).
    /// </summary>
    public async Task SendPacketAsync(byte[] packet, CancellationToken ct = default)
    {
        if (_gameStream == null || _gameCipher == null || _gameTcp?.Connected != true)
            throw new InvalidOperationException("El bot no está conectado a MsgServer.");

        if (packet.Length < 4)
            throw new ArgumentException("El paquete debe tener al menos 4 bytes de cabecera.");

        ushort declaredLen = BitConverter.ToUInt16(packet, 0);
        byte[] wirePacket;

        if (packet.Length == declaredLen)
        {
            wirePacket = new byte[packet.Length + GameFooterLength];
            Buffer.BlockCopy(packet, 0, wirePacket, 0, packet.Length);
            Buffer.BlockCopy(ClientFooter, 0, wirePacket, packet.Length, GameFooterLength);
        }
        else if (packet.Length == declaredLen + GameFooterLength)
        {
            wirePacket = new byte[packet.Length];
            Buffer.BlockCopy(packet, 0, wirePacket, 0, packet.Length);
            Buffer.BlockCopy(ClientFooter, 0, wirePacket, packet.Length - GameFooterLength, GameFooterLength);
        }
        else
        {
            // Para pruebas de fuzzing de longitud desajustada: enviar tal cual si ya incluye espacio o añadir footer
            wirePacket = new byte[packet.Length];
            Buffer.BlockCopy(packet, 0, wirePacket, 0, packet.Length);
        }

        await _sendLock.WaitAsync(ct);
        try
        {
            byte[] encrypted = _gameCipher.Encrypt(wirePacket, wirePacket.Length);
            await _gameStream.WriteAsync(encrypted, ct);
            await _gameStream.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            _readerAlive = false;
            LastDisconnectReason ??= ex.Message;
            throw;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task SendRawBytesAsync(byte[] rawBytes, CancellationToken ct = default)
    {
        if (_gameStream == null || _gameCipher == null || _gameTcp?.Connected != true)
            throw new InvalidOperationException("El bot no está conectado a MsgServer.");

        await _sendLock.WaitAsync(ct);
        try
        {
            byte[] encrypted = _gameCipher.Encrypt(rawBytes, rawBytes.Length);
            await _gameStream.WriteAsync(encrypted, ct);
            await _gameStream.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            _readerAlive = false;
            LastDisconnectReason ??= ex.Message;
            throw;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public List<ReceivedPacketEvent> DrainEvents()
    {
        var list = new List<ReceivedPacketEvent>();
        while (_eventQueue.TryDequeue(out var ev))
            list.Add(ev);
        return list;
    }

    public async Task<List<ReceivedPacketEvent>> WaitAndDrainAsync(int milliseconds, CancellationToken ct = default)
    {
        await Task.Delay(milliseconds, ct);
        return DrainEvents();
    }

    public async Task DisconnectAsync()
    {
        try { _readCts?.Cancel(); } catch { }
        try { _gameTcp?.Close(); } catch { }
        if (_readTask != null)
        {
            try { await _readTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
        }
        _readCts?.Dispose();
        _readCts = null;
        _readTask = null;
        _gameStream = null;
        _gameTcp?.Dispose();
        _gameTcp = null;
        _gameCipher = null;
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _sendLock.Dispose();
    }

    private void ResetStateForSession()
    {
        _readerAlive = false;
        LastDisconnectReason = null;
        State.CharacterId = 0;
        State.CharacterName = string.Empty;
        State.NeedsCharacterCreation = false;
        State.LoginCompleted = false;
        State.InventoryItems.Clear();
        State.SeenNpcs.Clear();
        while (State.ChatMessages.TryDequeue(out _)) { }
        while (State.DialogTexts.TryDequeue(out _)) { }
        while (_eventQueue.TryDequeue(out _)) { }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _gameStream != null && _gameCipher != null)
            {
                byte[] encHdr = await ReadExactAsync(_gameStream, 4, ct);
                byte[] decHdr = _gameCipher.Decrypt(encHdr, 4);

                ushort declaredLen = BitConverter.ToUInt16(decHdr, 0);
                ushort rawType = BitConverter.ToUInt16(decHdr, 2);
                var packetType = (PacketType)rawType;

                if (declaredLen < 4 || declaredLen > 4096)
                {
                    LastDisconnectReason = $"Cabecera inválida recibida del servidor: len={declaredLen}, type={rawType}";
                    break;
                }

                int remaining = (declaredLen - 4) + GameFooterLength;
                byte[] encBody = await ReadExactAsync(_gameStream, remaining, ct);
                byte[] decBody = _gameCipher.Decrypt(encBody, remaining);

                byte[] fullPacket = new byte[4 + remaining];
                Buffer.BlockCopy(decHdr, 0, fullPacket, 0, 4);
                Buffer.BlockCopy(decBody, 0, fullPacket, 4, remaining);

                var ev = DecodeIncomingPacket(packetType, declaredLen, fullPacket);
                _eventQueue.Enqueue(ev);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LastDisconnectReason = ex.Message;
        }
        finally
        {
            _readerAlive = false;
            try { _gameTcp?.Close(); } catch { }
        }
    }

    private ReceivedPacketEvent DecodeIncomingPacket(PacketType type, ushort declaredLen, byte[] packet)
    {
        string summary = $"{type}({(ushort)type}) len={declaredLen}";
        string sig = $"PKT:{(ushort)type}";

        try
        {
            switch (type)
            {
                case PacketType.MSG_TALK:
                    {
                        var talk = new MsgTalk(packet);
                        if (talk.Tone == ChatTone.LOGIN && talk.Message == "NEW_ROLE")
                            State.NeedsCharacterCreation = true;
                        State.ChatMessages.Enqueue($"[{talk.Tone}] {talk.Sender}: {talk.Message}");
                        summary = $"MSG_TALK [{talk.Tone}] {talk.Message}";
                        sig = $"TALK:{talk.Tone}:{NormalizeSignatureText(talk.Message)}";
                        break;
                    }
                case PacketType.MSG_USER_INFO:
                    {
                        var info = new MsgUserInfo(packet);
                        State.CharacterId = info.Identity;
                        State.CharacterName = info.Name;
                        State.Silver = info.Silver;
                        State.ConquerPoints = info.ConquerPoints;
                        State.BoundConquerPoints = info.BoundEmoney;
                        State.Level = info.Level;
                        State.Profession = info.Profession;
                        summary = $"MSG_USER_INFO id={info.Identity} name={info.Name} lv={info.Level} silver={info.Silver} cps={info.ConquerPoints}";
                        sig = "USER_INFO";
                        break;
                    }
                case PacketType.MSG_USER_ATTRIB:
                    {
                        uint count = packet.Length >= 12 ? BitConverter.ToUInt32(packet, 8) : 0;
                        var sb = new StringBuilder("MSG_USER_ATTRIB:");
                        for (int i = 0; i < count && (12 + (i + 1) * 12) <= packet.Length; i++)
                        {
                            int off = 12 + i * 12;
                            var attr = (ClientUpdateType)BitConverter.ToUInt32(packet, off);
                            ulong val = BitConverter.ToUInt64(packet, off + 4);
                            sb.Append($" {attr}={val}");
                            if (attr == ClientUpdateType.MONEY) State.Silver = (uint)val;
                            else if (attr == ClientUpdateType.CONQUER_POINTS) State.ConquerPoints = (uint)val;
                            else if (attr == ClientUpdateType.BOUND_CONQUER_POINTS) State.BoundConquerPoints = (uint)val;
                            else if (attr == ClientUpdateType.LEVEL) State.Level = (byte)val;
                        }
                        summary = sb.ToString();
                        sig = $"ATTRIB:{count}";
                        break;
                    }
                case PacketType.MSG_ITEM_INFORMATION:
                    {
                        var item = new MsgItemInformation(packet);
                        State.InventoryItems[item.Identity] = item;
                        summary = $"MSG_ITEM_INFO uid={item.Identity} type={item.Itemtype} pos={item.Position} mode={item.ItemMode}";
                        sig = $"ITEM_INFO:{item.ItemMode}:{item.Position}";
                        break;
                    }
                case PacketType.MSG_ITEM:
                    {
                        var itemAct = new MsgItem(packet);
                        if (itemAct.Action == ItemAction.REMOVE)
                            State.InventoryItems.TryRemove(itemAct.Identity, out _);
                        summary = $"MSG_ITEM act={itemAct.Action} id={itemAct.Identity} p1={itemAct.Param1}";
                        sig = $"MSG_ITEM:{itemAct.Action}";
                        break;
                    }
                case PacketType.MSG_ACTION:
                    {
                        var act = new MsgAction(packet);
                        if (act.Action == GeneralActionType.SET_LOCATION || act.Action == GeneralActionType.CHANGE_MAP
                            || act.Action == GeneralActionType.NEW_COORDINATES || act.Action == GeneralActionType.USE_PORTAL)
                        {
                            if (act.Data != 0) // NEW_COORDINATES de un kickback llega con Data=0
                            {
                                if (State.MapId != act.Data)
                                    State.SeenEntities.Clear();
                                State.MapId = act.Data;
                            }
                            State.MapX = act.X;
                            State.MapY = act.Y;
                        }
                        else if (act.Action == GeneralActionType.JUMP)
                        {
                            State.MapX = act.LeftData;
                            State.MapY = act.RightData;
                        }
                        summary = $"MSG_ACTION act={act.Action} data={act.Data} ({act.X},{act.Y})";
                        sig = $"ACTION:{act.Action}";
                        break;
                    }
                case PacketType.MSG_NPC_INFO:
                    {
                        if (packet.Length >= 16)
                        {
                            uint npcId = BitConverter.ToUInt32(packet, 4);
                            ushort x = BitConverter.ToUInt16(packet, 12); // MsgNpcInfo: MapX=12, MapY=14
                            ushort y = BitConverter.ToUInt16(packet, 14);
                            State.SeenNpcs[npcId] = $"({x},{y})";
                            summary = $"MSG_NPC_INFO id={npcId} ({x},{y})";
                            sig = $"NPC_INFO:{npcId}";
                        }
                        break;
                    }
                case PacketType.MSG_PLAYER:
                    {
                        if (packet.Length >= 90)
                        {
                            uint mesh = BitConverter.ToUInt32(packet, 4);
                            uint id = BitConverter.ToUInt32(packet, 8);
                            ushort x = BitConverter.ToUInt16(packet, 86);
                            ushort y = BitConverter.ToUInt16(packet, 88);
                            string name = string.Empty;
                            if (packet.Length > 220)
                            {
                                int len = Math.Min(packet[219], packet.Length - 220);
                                name = Encoding.ASCII.GetString(packet, 220, len).TrimEnd('\0');
                            }
                            State.SeenEntities[id] = (mesh, name, x, y);
                            summary = $"MSG_PLAYER id={id} mesh={mesh} name={name} ({x},{y})";
                            sig = id >= 1_000_000 ? "PLAYER:user" : $"PLAYER:mesh{mesh % 10000}";
                        }
                        break;
                    }
                case PacketType.MSG_TASK_DIALOG:
                    {
                        var dlg = new MsgTaskDialog(packet);
                        string txt = dlg.InteractType is MsgTaskDialog.DIALOG or MsgTaskDialog.OPTION or MsgTaskDialog.INPUT
                            ? dlg.Text
                            : string.Empty;
                        if (!string.IsNullOrEmpty(txt))
                            State.DialogTexts.Enqueue($"[{dlg.InteractType}:opt={dlg.OptionId}] {txt}");
                        summary = $"MSG_TASK_DIALOG type={dlg.InteractType} opt={dlg.OptionId} text={txt}";
                        sig = $"DIALOG:{dlg.InteractType}:{dlg.OptionId}:{NormalizeSignatureText(txt)}";
                        break;
                    }
                case PacketType.MSG_TRADE:
                    {
                        var tr = new MsgTrade(packet);
                        summary = $"MSG_TRADE type={tr.Type} target={tr.Target}";
                        sig = $"TRADE:{tr.Type}";
                        break;
                    }
            }
        }
        catch (Exception ex)
        {
            summary = $"{type} parse_error={ex.Message}";
            sig = $"PARSE_ERR:{(ushort)type}";
        }

        return new ReceivedPacketEvent(DateTime.UtcNow, type, declaredLen, packet, summary, sig);
    }

    private static string NormalizeSignatureText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        // Normalizar dígitos variables para agrupar firmas equivalentes en exploración por novedad
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
            sb.Append(char.IsDigit(c) ? '#' : c);
        string norm = sb.ToString();
        return norm.Length > 64 ? norm[..64] : norm;
    }

    private static byte[] BuildMsgAccount(string account, string password, string serverName, int seed)
    {
        var packet = new byte[276];
        BitConverter.GetBytes((ushort)276).CopyTo(packet, 0);
        BitConverter.GetBytes((ushort)PacketType.MSG_ACCOUNT1).CopyTo(packet, 2);

        Encoding.ASCII.GetBytes(account, 0, Math.Min(account.Length, 15), packet, 4);

        var pwBuf = new byte[16];
        Encoding.ASCII.GetBytes(password, 0, Math.Min(password.Length, 15), pwBuf, 0);
        new NetDragonPasswordCipher(account).Encrypt(pwBuf);
        new RivestCipher5(seed).Encrypt(pwBuf);
        Buffer.BlockCopy(pwBuf, 0, packet, 132, 16);

        Encoding.ASCII.GetBytes(serverName, 0, Math.Min(serverName.Length, 15), packet, 260);
        return packet;
    }

    private static byte[] BuildMsgConnect(uint encryptedId, uint encryptedAuth)
    {
        var packet = new byte[36];
        BitConverter.GetBytes((ushort)28).CopyTo(packet, 0);
        BitConverter.GetBytes((ushort)PacketType.MSG_CONNECT).CopyTo(packet, 2);
        BitConverter.GetBytes(encryptedId).CopyTo(packet, 4);
        BitConverter.GetBytes(encryptedAuth).CopyTo(packet, 8);
        BitConverter.GetBytes((ushort)5517).CopyTo(packet, 12);
        Encoding.ASCII.GetBytes("En", 0, 2, packet, 14);
        Buffer.BlockCopy(ClientFooter, 0, packet, 28, GameFooterLength);
        return packet;
    }

    private static byte[] BuildMsgRegister(string name, ushort body, ushort profession)
    {
        // Offsets leídos directamente de ServerCore/Networking/Packets/1001-CharacterCreation.cs
        var packet = new byte[104 + GameFooterLength];
        BitConverter.GetBytes((ushort)104).CopyTo(packet, 0);
        BitConverter.GetBytes((ushort)PacketType.MSG_REGISTER).CopyTo(packet, 2);
        packet[4] = 0; // CancelRequest = false
        Encoding.ASCII.GetBytes(name, 0, Math.Min(name.Length, 15), packet, 24);
        BitConverter.GetBytes(body).CopyTo(packet, 72);
        BitConverter.GetBytes(profession).CopyTo(packet, 74);
        Encoding.ASCII.GetBytes("001122334455", 0, 12, packet, 80);
        Buffer.BlockCopy(ClientFooter, 0, packet, 104, GameFooterLength);
        return packet;
    }

    private static byte[] BuildDhResponsePacket(string clientPubHex)
    {
        byte[] keyBytes = Encoding.ASCII.GetBytes(clientPubHex);
        const int junkLen = 12;
        int packetLength = 4 + 4 + junkLen + 4 + keyBytes.Length;
        var packet = new byte[7 + packetLength];

        Random.Shared.NextBytes(packet.AsSpan(0, 7));
        BitConverter.GetBytes(packetLength).CopyTo(packet, 7);
        BitConverter.GetBytes(junkLen).CopyTo(packet, 11);
        Random.Shared.NextBytes(packet.AsSpan(15, junkLen));
        BitConverter.GetBytes(keyBytes.Length).CopyTo(packet, 15 + junkLen);
        Buffer.BlockCopy(keyBytes, 0, packet, 19 + junkLen, keyBytes.Length);
        return packet;
    }

    /// <summary>
    /// Lado cliente del cifrado asimétrico NetDragonAuthenticationCipher (inverso exacto al del servidor).
    /// </summary>
    private sealed class ClientAuthCipher
    {
        private static readonly byte[] Iv = BuildIv();
        private int _encInc;
        private int _decInc;

        private static byte[] BuildIv()
        {
            uint pRoot = 0x13FA0F9Du;
            uint seed = 0x6D5C7962u;
            var iv = new byte[0x200];
            for (int i = 0; i < 0x100; i++)
            {
                iv[i] = (byte)(pRoot & 0xFF);
                iv[i + 0x100] = (byte)(seed & 0xFF);

                byte p0 = (byte)(pRoot & 0xFF);
                byte p1 = (byte)((pRoot >> 8) & 0xFF);
                byte p2 = (byte)((pRoot >> 16) & 0xFF);
                byte p3 = (byte)((pRoot >> 24) & 0xFF);
                byte newP0 = (byte)((p1 + (byte)(p0 * p2)) * p0 + p3);
                pRoot = (pRoot & 0xFFFFFF00u) | newP0;

                byte s0 = (byte)(seed & 0xFF);
                byte s1 = (byte)((seed >> 8) & 0xFF);
                byte s2 = (byte)((seed >> 16) & 0xFF);
                byte s3 = (byte)((seed >> 24) & 0xFF);
                byte newS0 = (byte)((s1 - (byte)(s0 * s2)) * s0 + s3);
                seed = (seed & 0xFFFFFF00u) | newS0;
            }
            return iv;
        }

        public byte[] EncryptToServer(byte[] data)
        {
            var result = new byte[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                b ^= Iv[(byte)(_encInc & 0xFF)];
                b ^= Iv[(byte)(_encInc >> 8) + 0x100];
                b = (byte)((b >> 4) | (b << 4));
                b ^= 0xAB;
                result[i] = b;
                _encInc++;
            }
            return result;
        }

        public byte[] DecryptFromServer(byte[] data)
        {
            var result = new byte[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                b ^= Iv[(byte)(_decInc & 0xFF)];
                b ^= Iv[(byte)(_decInc >> 8) + 0x100];
                b = (byte)((b >> 4) | (b << 4));
                b ^= 0xAB;
                result[i] = b;
                _decInc++;
            }
            return result;
        }
    }

    private static (bool Ok, byte[] ServerEncIv, byte[] ServerDecIv, string PrimeHex, string GeneratorHex, string ServerPubKeyHex, string Error) ParseKeyExchangeRequest(byte[] data)
    {
        if (data.Length < 325)
            return (false, [], [], "", "", "", $"Tamaño insuficiente ({data.Length})");

        int totalLen = BitConverter.ToInt32(data, 11);
        if (totalLen <= 0 || totalLen + 11 > data.Length)
            return (false, [], [], "", "", "", $"Longitud DH inválida ({totalLen})");

        int encIvLen = BitConverter.ToInt32(data, 31);
        int decIvLen = BitConverter.ToInt32(data, 43);
        if (encIvLen != 8 || decIvLen != 8)
            return (false, [], [], "", "", "", $"IVs inválidos enc={encIvLen}, dec={decIvLen}");

        byte[] encIv = data.AsSpan(35, 8).ToArray();
        byte[] decIv = data.AsSpan(47, 8).ToArray();

        int pLen = BitConverter.ToInt32(data, 55);
        if (pLen <= 0 || 59 + pLen + 4 > data.Length)
            return (false, [], [], "", "", "", $"pLen inválido ({pLen})");
        string primeHex = Encoding.ASCII.GetString(data, 59, pLen).Trim('\0');

        int gPos = 59 + pLen;
        int gLen = BitConverter.ToInt32(data, gPos);
        if (gLen <= 0 || gPos + 4 + gLen + 4 > data.Length)
            return (false, [], [], "", "", "", $"gLen inválido ({gLen})");
        string genHex = Encoding.ASCII.GetString(data, gPos + 4, gLen).Trim('\0');

        int kPos = gPos + 4 + gLen;
        int kLen = BitConverter.ToInt32(data, kPos);
        if (kLen <= 0 || kPos + 4 + kLen > data.Length)
            return (false, [], [], "", "", "", $"kLen inválido ({kLen})");
        string keyHex = Encoding.ASCII.GetString(data, kPos + 4, kLen).Trim('\0');

        return (true, encIv, decIv, primeHex, genHex, keyHex, string.Empty);
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count, CancellationToken ct)
    {
        byte[] buffer = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct);
            if (read == 0)
                throw new EndOfStreamException($"El servidor cerró la conexión esperando {count - offset} bytes.");
            offset += read;
        }
        return buffer;
    }
}
