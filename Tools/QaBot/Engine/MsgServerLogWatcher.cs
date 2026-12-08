using System.Text;

namespace QaBot.Engine;

/// <summary>
/// Vigila el archivo syslog de MsgServer para detectar excepciones o errores internos
/// producidos justo durante la ejecución de un caso de prueba.
/// </summary>
public sealed class MsgServerLogWatcher
{
    private readonly string _syslogDir;
    private long _lastOffset;
    private string? _lastFile;

    public MsgServerLogWatcher(string repoRoot)
    {
        _syslogDir = Path.Combine(repoRoot, "MsgServer", "bin", "Debug", "net8.0", "syslog");
        ResetCursor();
    }

    private string CurrentLogPath() =>
        Path.Combine(_syslogDir, $"CQ_Server{DateTime.Now:yyyy-M-dd}.log");

    public void ResetCursor()
    {
        string path = CurrentLogPath();
        _lastFile = path;
        _lastOffset = File.Exists(path) ? new FileInfo(path).Length : 0;
    }

    public List<string> ReadNewInterestingLines()
    {
        var results = new List<string>();
        string path = CurrentLogPath();
        if (!File.Exists(path)) return results;

        if (!string.Equals(path, _lastFile, StringComparison.OrdinalIgnoreCase))
        {
            _lastFile = path;
            _lastOffset = 0;
        }

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < _lastOffset) _lastOffset = 0;
            fs.Seek(_lastOffset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Contains("EXCEPTION", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("Missing Packet Handler", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("System.NullReferenceException", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(line);
                }
            }
            _lastOffset = fs.Position;
        }
        catch
        {
            // El servidor puede estar rotando o escribiendo; ignorar errores transitorios de lectura
        }

        return results;
    }
}
