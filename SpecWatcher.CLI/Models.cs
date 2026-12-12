using System.Collections.Immutable;

namespace SpecWatcher;

/// <summary>
/// A spec's status: the seven values ue-specs writes to spec.md's frontmatter, plus
/// <see cref="Unknown"/> for a missing or unrecognised status.
/// </summary>
public enum SpecStatus
{
    Unknown,
    Planning,
    Ready,
    InProgress,
    Testing,
    Done,
    OnHold,
    Superseded,
}

/// <summary>The kebab-case keyword for each <see cref="SpecStatus"/>, as written to frontmatter and JSON.</summary>
internal static class StatusKeyword
{
    /// <summary>The seven frontmatter values in lifecycle order (no <see cref="SpecStatus.Unknown"/>).</summary>
    public static readonly SpecStatus[] Enum =
    [
        SpecStatus.Planning, SpecStatus.Ready, SpecStatus.InProgress, SpecStatus.Testing,
        SpecStatus.Done, SpecStatus.OnHold, SpecStatus.Superseded,
    ];

    public static string ToKebab(SpecStatus status) => status switch
    {
        SpecStatus.Planning => "planning",
        SpecStatus.Ready => "ready",
        SpecStatus.InProgress => "in-progress",
        SpecStatus.Testing => "testing",
        SpecStatus.Done => "done",
        SpecStatus.OnHold => "on-hold",
        SpecStatus.Superseded => "superseded",
        _ => "unknown",
    };

    /// <summary>
    /// Map an exact frontmatter value (lowercase kebab, as spec-status.sh writes it) to a status.
    /// Anything else is not a status, which is what <c>spec-status.sh check</c> reports too.
    /// </summary>
    public static bool TryParse(string? value, out SpecStatus status)
    {
        foreach (var candidate in Enum)
        {
            if (string.Equals(value, ToKebab(candidate), StringComparison.Ordinal))
            {
                status = candidate;
                return true;
            }
        }
        status = SpecStatus.Unknown;
        return false;
    }
}

/// <summary>
/// Whether a spec's declared status contradicts its real checkbox progress, or it has gone idle.
/// </summary>
public enum DriftState
{
    /// <summary>No contradiction and (if enabled) not idle.</summary>
    None,

    /// <summary>Status claims more than the boxes show (Testing or Done with a box unchecked).</summary>
    Overstated,

    /// <summary>Boxes are ahead of the status (Planning/Ready with a tick, or InProgress with every box ticked).</summary>
    Understated,

    /// <summary>An In-progress spec whose newest file is older than the idle threshold (opt-in).</summary>
    Idle,
}

/// <summary>
/// One parsed spec. Immutable so it can be published across threads safely.
/// </summary>
/// <param name="Name">Human title from <c>&gt; Spec:</c> (fallback: de-slugged folder name).</param>
/// <param name="Description">One-line summary from spec-lite.md / Overview.</param>
/// <param name="Status">Normalised status.</param>
/// <param name="StatusRaw">
/// For a frontmatter spec, its <c>status_note</c> (or the raw value when <c>status</c> is not one of the
/// seven). For a legacy spec, the full text after <c>&gt; Status:</c> (freeform annotations preserved).
/// </param>
/// <param name="Created">Creation date from <c>&gt; Created:</c> or the folder prefix, if any.</param>
/// <param name="Done">Completed checkbox count from tasks.md.</param>
/// <param name="Total">Total checkbox count from tasks.md (0 when no tasks.md).</param>
/// <param name="HasTasks">True when a tasks.md was found.</param>
/// <param name="Folder">The raw folder slug (e.g. 2026-07-19-starter-check-selection).</param>
/// <param name="FullPath">Absolute path to the spec folder (used by the detail view).</param>
/// <param name="LastModifiedUtc">Newest file mtime among spec.md/tasks.md/spec-lite.md (null if none readable).</param>
/// <param name="Drift">Whether the declared status contradicts checkbox reality or has gone idle.</param>
/// <param name="DriftReason">One-line human explanation of the drift, or null when <see cref="Drift"/> is None.</param>
/// <param name="IsCurrent">True when this spec matches the checked-out branch (or the last-touched fallback).</param>
/// <param name="LastCommit">Most recent commit touching this spec folder, or null when git history has none.</param>
/// <param name="RecentCommits">A small, newest-first slice of commits touching this folder (default = empty).</param>
/// <param name="StatusFromFrontmatter">True when the status came from spec.md's YAML frontmatter (a migrated spec).</param>
public sealed record SpecRow(
    string Name,
    string Description,
    SpecStatus Status,
    string StatusRaw,
    DateOnly? Created,
    int Done,
    int Total,
    bool HasTasks,
    string Folder,
    string FullPath,
    DateTimeOffset? LastModifiedUtc = null,
    DriftState Drift = DriftState.None,
    string? DriftReason = null,
    bool IsCurrent = false,
    GitCommit? LastCommit = null,
    ImmutableArray<GitCommit> RecentCommits = default,
    bool StatusFromFrontmatter = false)
{
    /// <summary>Task completion as a fraction 0..1, or null when there are no tasks.</summary>
    public double? Progress => Total > 0 ? (double)Done / Total : null;
}

/// <summary>
/// One commit read from the repo's local history, shaped for display. Immutable so it can be
/// published across threads inside a <see cref="SpecRow"/>.
/// </summary>
/// <param name="Sha">The full 40-char commit hash.</param>
/// <param name="ShortSha">The abbreviated hash (git <c>%h</c>).</param>
/// <param name="When">Committer date (git <c>%cI</c>, strict ISO-8601).</param>
/// <param name="Author">Author name (git <c>%an</c>).</param>
/// <param name="Subject">Commit subject line (git <c>%s</c>).</param>
public sealed record GitCommit(
    string Sha, string ShortSha, DateTimeOffset When, string Author, string Subject);

/// <summary>Raw spec.md / tasks.md text loaded on demand for the detail view.</summary>
public sealed record SpecDetail(string? SpecText, string? TasksText);

/// <summary>The kind of interactive element found in a rendered detail document.</summary>
public enum DetailElementKind
{
    /// <summary>A <c>- [ ]</c> / <c>- [x]</c> task line in tasks.md.</summary>
    Checkbox,

    /// <summary>The <c>status:</c> frontmatter line, or for a legacy spec the <c>&gt; Status:</c> line, in spec.md.</summary>
    Status,
}

/// <summary>
/// One interactive element in the detail view: the only bridge between what is on screen and where
/// it lives on disk. Emitted alongside the rendered line arrays, so the two cannot drift.
/// </summary>
/// <param name="Kind">What kind of element this is.</param>
/// <param name="ContentLine">Index into the detail line arrays (what the user sees).</param>
/// <param name="SourceFile">Absolute path of the file the line came from.</param>
/// <param name="SourceLine">0-based line index within that file, counted as <c>Split('\n')</c> counts.</param>
/// <param name="SourceText">The raw line as read, used as the optimistic-concurrency token on write.</param>
/// <param name="IsChecked">Current mark; meaningful for <see cref="DetailElementKind.Checkbox"/> only.</param>
/// <param name="IsFrontmatter">For a status element: true when it is the frontmatter <c>status:</c> line.</param>
public sealed record DetailElement(
    DetailElementKind Kind,
    int ContentLine,
    string SourceFile,
    int SourceLine,
    string SourceText,
    bool IsChecked = false,
    bool IsFrontmatter = false);

/// <summary>An immutable snapshot of one scan, published to the UI thread.</summary>
/// <param name="Rows">The parsed spec rows.</param>
/// <param name="CompletedAt">When the scan finished.</param>
/// <param name="Error">A scan-level error message, or null on success.</param>
/// <param name="GitAvailable">True when a git worktree + git binary were usable this scan.</param>
/// <param name="CurrentBranch">Abbreviated current branch name, or null (detached / unavailable).</param>
public sealed record ScanResult(
    ImmutableArray<SpecRow> Rows,
    DateTimeOffset CompletedAt,
    string? Error = null,
    bool GitAvailable = false,
    string? CurrentBranch = null)
{
    public static readonly ScanResult Empty =
        new(ImmutableArray<SpecRow>.Empty, DateTimeOffset.MinValue);
}
