namespace QaBot.Engine;

public enum FindingSeverity
{
    Critico,
    Alto,
    Medio,
    Info
}

public sealed record QaFinding(
    string Id,
    string Suite,
    string TestName,
    FindingSeverity Severity,
    string Title,
    string Description,
    string Evidence,
    string ReproSteps,
    DateTime TimestampUtc);

public sealed record QaCaseResult(
    string Suite,
    string Name,
    bool Passed,
    int NewSignatures,
    long DurationMs,
    string Summary);

public sealed record QaRunRequest(
    string Suite = "all",
    int NoveltyIterations = 60,
    bool AutoBackupAndRestore = false,
    bool DemoMode = false,
    int DemoDelayMs = 1500,
    int LivePortals = 20,
    int LiveBosses = 8);

/// <summary>Lo que el panel dibuja en "Bot en vivo".</summary>
public sealed record QaBotLiveView(
    bool Online,
    string CharacterName,
    uint MapId,
    ushort X,
    ushort Y,
    uint Silver,
    uint ConquerPoints,
    int InventoryCount,
    string CurrentCase,
    bool DemoMode,
    IReadOnlyList<int[]> Trail);

public sealed class QaRunSnapshot
{
    public bool IsRunning { get; init; }
    public string RunId { get; init; } = string.Empty;
    public string Suite { get; init; } = "all";
    public string CurrentPhase { get; init; } = "Listo";
    public int CompletedCases { get; init; }
    public int TotalPlannedCases { get; init; }
    public int NoveltyDiscoveries { get; init; }
    public DateTime? StartedAtUtc { get; init; }
    public DateTime? FinishedAtUtc { get; init; }
    public string? BackupDirectory { get; init; }
    public string? LastError { get; init; }
    public IReadOnlyList<QaFinding> Findings { get; init; } = [];
    public IReadOnlyList<QaCaseResult> Cases { get; init; } = [];
    public IReadOnlyList<string> RecentLogs { get; init; } = [];
    public QaBotLiveView? Live { get; init; }
}
