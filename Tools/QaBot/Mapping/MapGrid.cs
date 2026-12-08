namespace QaBot.Mapping;

/// <summary>
/// Casillas de un mapa tal como las usa MsgServer: los archivos de MsgServer\bin\...\Maps
/// (formato que escribe Floor.Save: ancho, alto y por casilla 1 byte de acceso + 2 de altura + 2 de índice de portal).
/// </summary>
public sealed class MapGrid
{
    // Mismo orden que MsgServer.Structures.World.TileType
    public const byte Terrain = 0, Npc = 1, Monster = 2, Portal = 3, Item = 4, MarketSpot = 5, Available = 6;

    private readonly byte[] _access;
    private readonly short[] _elevation;
    private readonly short[] _portalIndex;

    // Reglas de salto de MsgServer (Calculations.MAX_DIFFERENCE_IN_ELEVATION / SCREEN_DISTANCE)
    private const int MaxElevationClimb = 210;

    public int Width { get; }
    public int Height { get; }
    public string FileName { get; }

    private MapGrid(string fileName, int width, int height, byte[] access, short[] elevation, short[] portalIndex)
    {
        _elevation = elevation;
        FileName = fileName;
        Width = width;
        Height = height;
        _access = access;
        _portalIndex = portalIndex;
    }

    public static MapGrid? Load(string path)
    {
        if (!File.Exists(path))
            return null;

        using var reader = new BinaryReader(File.OpenRead(path));
        int width = reader.ReadInt32();
        int height = reader.ReadInt32();
        if (width <= 0 || height <= 0 || width > 5000 || height > 5000)
            return null;

        int total = width * height;
        var access = new byte[total];
        var elevation = new short[total];
        var index = new short[total];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int k = y * width + x;
                access[k] = reader.ReadByte();
                elevation[k] = reader.ReadInt16();
                index[k] = reader.ReadInt16();
            }

        return new MapGrid(Path.GetFileName(path), width, height, access, elevation, index);
    }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public byte AccessAt(int x, int y) => InBounds(x, y) ? _access[y * Width + x] : Terrain;

    /// <summary>Casilla donde un jugador puede estar parado.</summary>
    public bool IsWalkable(int x, int y)
    {
        byte a = AccessAt(x, y);
        return a is Available or MarketSpot or Portal;
    }

    /// <summary>Centro de cada portal del mapa (bloques de 3x3 casillas con el mismo índice).</summary>
    public Dictionary<int, (int X, int Y)> PortalEntrances()
    {
        var sums = new Dictionary<int, (long Sx, long Sy, int N)>();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int k = y * Width + x;
                if (_access[k] != Portal) continue;
                int idx = _portalIndex[k];
                sums.TryGetValue(idx, out var s);
                sums[idx] = (s.Sx + x, s.Sy + y, s.N + 1);
            }

        return sums.ToDictionary(kv => kv.Key, kv => ((int)(kv.Value.Sx / kv.Value.N), (int)(kv.Value.Sy / kv.Value.N)));
    }

    /// <summary>Busca la casilla caminable (no portal) más cercana dentro de un radio.</summary>
    public (int X, int Y)? FindStandable(int cx, int cy, int radius)
    {
        for (int r = 0; r <= radius; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    int x = cx + dx, y = cy + dy;
                    byte a = AccessAt(x, y);
                    if (a is Available or MarketSpot)
                        return (x, y);
                }
        return null;
    }

    public short ElevationAt(int x, int y) => InBounds(x, y) ? _elevation[y * Width + x] : (short)999;

    public int PortalIndexAt(int x, int y) => AccessAt(x, y) == Portal ? _portalIndex[y * Width + x] : -1;

    /// <summary>Misma comprobación que Map.SampleElevation al saltar.</summary>
    private bool JumpAllowed(int sx, int sy, int tx, int ty)
    {
        if (!IsWalkable(tx, ty)) return false;
        int dx = tx - sx, dy = ty - sy;
        int dist = (int)Math.Sqrt(dx * dx + dy * dy);
        short start = ElevationAt(sx, sy);
        int violations = 0;
        for (int i = 1; i <= dist; i++)
        {
            int x = sx + (int)((double)(i * dx) / dist);
            int y = sy + (int)((double)(i * dy) / dist);
            if (ElevationAt(x, y) - start >= MaxElevationClimb && ++violations > 1)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Camino de saltos desde (sx,sy) hasta cualquier casilla del portal <paramref name="portalIndex"/>.
    /// Busca a pie (8 direcciones) y luego agrupa los pasos en saltos de hasta <paramref name="maxJump"/> casillas
    /// que el servidor acepta. Devuelve solo los puntos de salto (el último es una casilla del portal) o null.
    /// </summary>
    public List<(int X, int Y)>? FindJumpPathToPortal(int sx, int sy, int portalIndex, int maxJump = 8, int maxNodes = 400_000)
    {
        if (!InBounds(sx, sy)) return null;
        int total = Width * Height;
        var parent = new int[total];
        Array.Fill(parent, -2);
        int start = sy * Width + sx;
        parent[start] = -1;
        var queue = new Queue<int>();
        queue.Enqueue(start);
        int goal = -1, visited = 0;

        while (queue.Count > 0 && visited++ < maxNodes)
        {
            int k = queue.Dequeue();
            int x = k % Width, y = k / Width;
            if (_access[k] == Portal && _portalIndex[k] == portalIndex) { goal = k; break; }
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (!InBounds(nx, ny)) continue;
                    int nk = ny * Width + nx;
                    if (parent[nk] != -2 || !IsWalkable(nx, ny)) continue;
                    if (_elevation[nk] - _elevation[k] >= MaxElevationClimb) continue;
                    parent[nk] = k;
                    queue.Enqueue(nk);
                }
        }
        if (goal < 0) return null;

        var steps = new List<(int X, int Y)>();
        for (int k = goal; k != -1; k = parent[k])
            steps.Add((k % Width, k / Width));
        steps.Reverse();

        var jumps = new List<(int X, int Y)>();
        int i = 0;
        while (i < steps.Count - 1)
        {
            int best = i + 1;
            for (int j = steps.Count - 1; j > i + 1; j--)
            {
                var a = steps[i]; var b = steps[j];
                if (Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)) <= maxJump && JumpAllowed(a.X, a.Y, b.X, b.Y))
                { best = j; break; }
            }
            jumps.Add(steps[best]);
            i = best;
        }
        return jumps;
    }

    public int CountWalkable(int x0, int y0, int w, int h)
    {
        int n = 0;
        for (int x = x0; x < x0 + Math.Max(1, w); x++)
            for (int y = y0; y < y0 + Math.Max(1, h); y++)
                if (IsWalkable(x, y)) n++;
        return n;
    }
}
