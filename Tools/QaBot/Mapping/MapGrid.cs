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
    private readonly short[] _portalIndex;

    public int Width { get; }
    public int Height { get; }
    public string FileName { get; }

    private MapGrid(string fileName, int width, int height, byte[] access, short[] portalIndex)
    {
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
        var index = new short[total];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int k = y * width + x;
                access[k] = reader.ReadByte();
                reader.ReadInt16(); // altura
                index[k] = reader.ReadInt16();
            }

        return new MapGrid(Path.GetFileName(path), width, height, access, index);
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

    public int CountWalkable(int x0, int y0, int w, int h)
    {
        int n = 0;
        for (int x = x0; x < x0 + Math.Max(1, w); x++)
            for (int y = y0; y < y0 + Math.Max(1, h); y++)
                if (IsWalkable(x, y)) n++;
        return n;
    }
}
