using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using QaBot.Engine;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

string repoRoot = FindRepoRoot();
var runner = new QaRunner(repoRoot);

// Modo CLI directo: dotnet run --project Tools/QaBot -- --run --suite all --novelty 60
if (args.Contains("--run", StringComparer.OrdinalIgnoreCase))
{
    string suite = GetArgValue(args, "--suite") ?? "all";
    int novelty = int.TryParse(GetArgValue(args, "--novelty"), out int n) ? Math.Clamp(n, 1, 2000) : 40;
    bool backup = args.Contains("--backup", StringComparer.OrdinalIgnoreCase);

    var snapshot = await runner.RunBlockingAsync(new QaRunRequest(suite, novelty, backup));
    Console.WriteLine();
    Console.WriteLine($"RESUMEN: casos={snapshot.Cases.Count}, hallazgos={snapshot.Findings.Count}, firmas={snapshot.NoveltyDiscoveries}");
    foreach (var f in snapshot.Findings)
        Console.WriteLine($"  [{f.Severity}] {f.Id} {f.Title} :: {f.Evidence}");

    Environment.ExitCode = snapshot.Findings.Any(f => f.Severity is FindingSeverity.Critico or FindingSeverity.Alto) ? 2 : 0;
    return;
}

string webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (!Directory.Exists(webRoot))
    webRoot = Path.Combine(repoRoot, "Tools", "QaBot", "wwwroot");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = webRoot
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/status", async () =>
{
    var (dbOk, dbErr) = await runner.Db.CheckConnectionAsync();
    bool loginOk = await CheckPortAsync("127.0.0.1", 9958);
    bool msgOk = await CheckPortAsync("127.0.0.1", 5816);
    return Results.Ok(new
    {
        mariadb = dbOk,
        mariadbError = dbErr,
        loginServer = loginOk,
        msgServer = msgOk,
        dbPort = runner.Db.Settings.Port
    });
});

app.MapGet("/api/state", () => Results.Ok(runner.GetSnapshot()));

app.MapPost("/api/run", (QaRunRequest? req) =>
{
    var effective = req ?? new QaRunRequest();
    if (!runner.TryStartRun(effective, out string message))
        return Results.Conflict(new { error = message });
    return Results.Ok(new { message });
});

app.MapPost("/api/stop", () =>
{
    runner.StopRun();
    return Results.Ok(new { message = "Señal de detención enviada." });
});

app.MapGet("/api/reports", () =>
{
    string reportDir = Path.Combine(repoRoot, "Tools", "QaBot", "reports");
    if (!Directory.Exists(reportDir))
        return Results.Ok(Array.Empty<object>());

    var files = Directory.GetFiles(reportDir, "report_*.json")
        .OrderByDescending(f => f)
        .Take(20)
        .Select(f => new
        {
            name = Path.GetFileName(f),
            markdown = Path.GetFileName(f).Replace(".json", ".md"),
            mapping = File.Exists(Path.Combine(reportDir, Path.GetFileName(f).Replace("report_", "mapeo_").Replace(".json", ".md")))
                ? Path.GetFileName(f).Replace("report_", "mapeo_").Replace(".json", ".md")
                : null,
            modifiedUtc = File.GetLastWriteTimeUtc(f),
            sizeBytes = new FileInfo(f).Length
        });
    return Results.Ok(files);
});

app.MapGet("/api/reports/{fileName}", (string fileName) =>
{
    string safeName = Path.GetFileName(fileName);
    string fullPath = Path.Combine(repoRoot, "Tools", "QaBot", "reports", safeName);
    if (!File.Exists(fullPath))
        return Results.NotFound();

    string contentType = safeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
        ? "application/json"
        : "text/markdown; charset=utf-8";
    return Results.File(fullPath, contentType, safeName);
});

string url = GetArgValue(args, "--url") ?? "http://127.0.0.1:5080";
app.Run(url);

static async Task<bool> CheckPortAsync(string host, int port)
{
    try
    {
        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(450));
        await client.ConnectAsync(host, port, cts.Token);
        return true;
    }
    catch
    {
        return false;
    }
}

static string? GetArgValue(string[] args, string flag)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }
    return null;
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "FoxConquer5517.sln")))
            return dir.FullName;
        dir = dir.Parent;
    }
    dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir != null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "FoxConquer5517.sln")))
            return dir.FullName;
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}
