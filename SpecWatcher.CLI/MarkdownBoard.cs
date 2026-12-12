using System.Collections.Immutable;
using System.Text;

namespace SpecWatcher;

/// <summary>
/// Renders the board as a GitHub-flavored Markdown table plus a summary line — plain text, safe to
/// paste into a wiki, PR description, or status email. No ANSI / Spectre markup.
/// </summary>
public static class MarkdownBoard
{
    /// <summary>Render the board to a Markdown string ending in a trailing newline.</summary>
    public static string Render(WatchSettings settings, ScanResult result, GateOutcome? gate)
    {
        var rows = result.Rows.IsDefaultOrEmpty ? ImmutableArray<SpecRow>.Empty : result.Rows;
        var sb = new StringBuilder();

        sb.Append("# spec-watcher\n\n");

        if (result.Error is { } err)
            sb.Append($"> Error: {Cell(err)}\n\n");

        var counts = StatusKeyword.Enum.Append(SpecStatus.Unknown)
            .Select(status => $"{rows.Count(r => r.Status == status)} {StatusKeyword.ToKebab(status)}");
        sb.Append($"**{rows.Length} spec{(rows.Length == 1 ? "" : "s")}**: ")
          .Append(string.Join(", ", counts)).Append("\n\n");

        sb.Append("| Name | Status | Progress | Folder |\n");
        sb.Append("| --- | --- | --- | --- |\n");
        if (rows.Length == 0)
            sb.Append("| _no specs found_ |  |  |  |\n");
        else
            foreach (var r in rows)
                sb.Append($"| {Cell(r.Name)} | {StatusLabel(r)} | {Progress(r)} | {Cell(r.Folder)} |\n");

        if (gate is not null)
        {
            sb.Append('\n');
            sb.Append($"**Gate:** {(gate.Passed ? "passed" : "failed")}\n");
            foreach (var v in gate.Violations)
                sb.Append($"- `{Cell(v.Folder)}` — {v.Reason}: {Cell(v.Detail)}\n");
        }

        return sb.ToString();
    }

    private static string Progress(SpecRow row)
    {
        if (!row.HasTasks || row.Total == 0) return "—";
        var pct = (int)Math.Round((row.Progress ?? 0) * 100);
        return $"{pct}% ({row.Done}/{row.Total})";
    }

    /// <summary>The kebab value, with the frontmatter note in brackets when there is one.</summary>
    private static string StatusLabel(SpecRow row)
    {
        if (row.Status == SpecStatus.Unknown)
            return string.IsNullOrWhiteSpace(row.StatusRaw) ? "unknown" : Cell(row.StatusRaw);

        var keyword = StatusKeyword.ToKebab(row.Status);
        return row.StatusFromFrontmatter && !string.IsNullOrWhiteSpace(row.StatusRaw)
            ? $"{keyword} ({Cell(row.StatusRaw)})"
            : keyword;
    }

    /// <summary>Escape a table cell: pipes must be backslash-escaped and newlines collapsed to spaces.</summary>
    private static string Cell(string s) =>
        s.Replace("\r", " ").Replace("\n", " ").Replace("|", "\\|");
}
