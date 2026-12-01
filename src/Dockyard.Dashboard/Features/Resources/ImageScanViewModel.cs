using Dockyard.Dashboard.Common;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Resources;

sealed record VulnerabilityRow(Vulnerability Item)
{
    public string SeverityText => Item.Severity.ToString();
    public bool IsSevere => Item.Severity >= Severity.High;
    public bool IsMedium => Item.Severity == Severity.Medium;
    public string Versions => $"{Item.Installed} → {Item.FixedText}";
    public bool HasLink => Item.Url is not null;
    public override string ToString() => $"{Item.Id} {Item.Package}";
}

sealed record SeverityFilter(string Text, Severity? Severity, bool IsSelected, Command<SeverityFilter> Pick);

// One image's vulnerabilities on its Scan tab: the last scan's, kept from before or just made, with counts per severity
// that filter the list.
sealed class ImageScanViewModel : Observable
{
    ScanReport? report;
    DateTimeOffset? scannedAt;
    Severity? only;
    bool scanning;
    string status = "Updating Grype's vulnerability database…";
    string? error;

    public ImageScanViewModel(string image, Action<string> openUrl)
    {
        Image = image;
        OpenCommand = new Command<VulnerabilityRow>(r => { if (r.Item.Url is { } url) openUrl(url); return Task.CompletedTask; });
        PickCommand = new Command<SeverityFilter>(f => { Only = f.Severity; return Task.CompletedTask; });
    }

    public string Image { get; }
    public Command<VulnerabilityRow> OpenCommand { get; }
    Command<SeverityFilter> PickCommand { get; }
    public bool IsScanning => scanning;
    public bool IsUnscanned => !scanning && report is null && error is null;
    public bool HasReport => report is not null && !scanning;
    public string ScannedText => scannedAt is { } at ? $"Scanned {Format.Age(at, DateTimeOffset.UtcNow)}" : "";
    public string Status { get => status; set => Set(ref status, value); }
    public string? Error => error;
    public bool HasError => error is not null;
    public bool IsClean => report is { Vulnerabilities.Count: 0 };
    public string Summary => report?.Summary ?? "";

    public Severity? Only
    {
        get => only;
        set { if (Set(ref only, value)) Raise(nameof(Filters), nameof(Rows)); }
    }

    public IReadOnlyList<SeverityFilter> Filters => report is not { Vulnerabilities.Count: > 0 } r ? [] :
    [
        new($"All {r.Vulnerabilities.Count}", null, only is null, PickCommand),
        .. VulnerabilityScanner.Severities.Where(s => r.Count(s) > 0).Select(s => new SeverityFilter($"{s} {r.Count(s)}", s, only == s, PickCommand)),
    ];

    public IReadOnlyList<VulnerabilityRow> Rows => report is null ? [] : [.. report.Vulnerabilities.Where(v => only is null || v.Severity == only).Select(v => new VulnerabilityRow(v))];

    public void Start()
    {
        scanning = true;
        error = null;
        Status = "Updating Grype's vulnerability database…";
        RaiseAll();
    }

    public void Show(ScanReport scanned, DateTimeOffset at)
    {
        scanning = false;
        report = scanned;
        scannedAt = at;
        if (only is { } s && scanned.Count(s) == 0) only = null;
        RaiseAll();
    }

    public void Fail(string message)
    {
        scanning = false;
        error = message;
        RaiseAll();
    }

    void RaiseAll() => Raise(nameof(IsScanning), nameof(IsUnscanned), nameof(HasReport), nameof(ScannedText), nameof(Error), nameof(HasError), nameof(IsClean),
        nameof(Summary), nameof(Only), nameof(Filters), nameof(Rows));
}
