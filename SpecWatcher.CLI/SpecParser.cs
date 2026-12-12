using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SpecWatcher;

/// <summary>
/// Pure parsing of a single spec folder (Agent OS convention) into a <see cref="SpecRow"/>.
/// Every method is static and side-effect free apart from reading the given files,
/// which keeps it straightforward to unit test against fixture folders.
/// </summary>
public static partial class SpecParser
{
    private const int MaxDescriptionLength = 200;

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}-")]
    private static partial Regex DatePrefix();

    // A markdown task checkbox: optional indent, "- [ ]" / "- [x]" / "* [X]".
    [GeneratedRegex(@"^\s*[-*]\s*\[(?<mark>[ xX])\]")]
    private static partial Regex Checkbox();

    /// <summary>Parse the spec folder at <paramref name="folderPath"/>. Never throws for a
    /// well-formed directory; missing sub-files simply yield fallbacks.</summary>
    public static SpecRow Parse(string folderPath)
    {
        var fullPath = Path.GetFullPath(folderPath);
        var folder = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        var specText = TryRead(Path.Combine(folderPath, "spec.md"));
        var liteText = TryRead(Path.Combine(folderPath, "spec-lite.md"));
        var tasksText = TryRead(Path.Combine(folderPath, "tasks.md"));

        var specName = FindBlockquoteField(specText, "Spec");
        var name = !string.IsNullOrWhiteSpace(specName) ? specName! : DeslugFolder(folder);

        var (status, statusRaw, fromFrontmatter) = ReadStatus(specText);

        var created = ParseDate(FindBlockquoteField(specText, "Created")) ?? FolderDate(folder);

        var description = FirstParagraph(liteText) ?? OverviewParagraph(specText) ?? string.Empty;
        description = Truncate(CollapseWhitespace(description), MaxDescriptionLength);

        var (done, total, hasTasks) = CountCheckboxes(tasksText);

        // A legacy spec with a full tasks.md, every box checked and no recognisable status still
        // reads as done. A frontmatter status is the source of truth, so it is never second-guessed.
        if (!fromFrontmatter && status == SpecStatus.Unknown && hasTasks && total > 0 && done == total)
            status = SpecStatus.Done;

        var lastModified = NewestWriteTimeUtc(folderPath);

        // Parse stays time-agnostic: it never computes Drift (no `now`/options here). Drift is filled
        // in by SpecScanner, which owns `now`. Leave Drift = None / DriftReason = null.
        return new SpecRow(name, description, status, statusRaw, created, done, total, hasTasks, folder, fullPath, lastModified,
            StatusFromFrontmatter: fromFrontmatter);
    }

    /// <summary>
    /// The frontmatter <c>status</c> first (with <c>status_note</c> as the raw text), falling back to
    /// the legacy <c>&gt; Status:</c> line when spec.md has no frontmatter status.
    /// </summary>
    internal static (SpecStatus Status, string Raw, bool FromFrontmatter) ReadStatus(string? specText)
    {
        var frontmatter = ReadFrontmatter(specText);
        if (frontmatter?.Get("status") is { Length: > 0 } value)
        {
            return StatusKeyword.TryParse(value, out var status)
                ? (status, frontmatter.Get("status_note") ?? string.Empty, true)
                : (SpecStatus.Unknown, value, true);
        }

        var raw = (FindBlockquoteField(specText, "Status") ?? string.Empty).Trim();
        return (NormaliseStatus(raw), raw, false);
    }

    /// <summary>Newest mtime among spec.md / tasks.md / spec-lite.md; null if none is readable.</summary>
    private static DateTimeOffset? NewestWriteTimeUtc(string folderPath)
    {
        DateTimeOffset? newest = null;
        foreach (var file in new[] { "spec.md", "tasks.md", "spec-lite.md" })
        {
            try
            {
                var path = Path.Combine(folderPath, file);
                if (!File.Exists(path)) continue;
                var t = new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
                if (newest is null || t > newest) newest = t;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignore unreadable files, exactly like TryRead.
            }
        }
        return newest;
    }

    /// <summary>Read the full spec.md and tasks.md text for the detail view (fresh from disk).</summary>
    public static SpecDetail LoadDetail(string fullPath)
    {
        var specText = TryRead(Path.Combine(fullPath, "spec.md"));
        var tasksText = TryRead(Path.Combine(fullPath, "tasks.md"));
        return new SpecDetail(specText, tasksText);
    }

    private static string? TryRead(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Find a <c>&gt; Field: value</c> line in a spec.md blockquote header.</summary>
    internal static string? FindBlockquoteField(string? text, string field)
    {
        if (text is null) return null;
        foreach (var rawLine in EnumerateLines(text))
            if (BlockquoteKey(rawLine) is { } key && key.Equals(field, StringComparison.OrdinalIgnoreCase))
                return BlockquoteValue(rawLine);
        return null;
    }

    /// <summary>
    /// The key of a <c>&gt; Key: value</c> line, or null when the line is not one. The single
    /// definition of that shape, shared by the parser, the editor and the detail view.
    /// </summary>
    internal static string? BlockquoteKey(string line)
    {
        var trimmed = line.TrimStart();
        if (!trimmed.StartsWith('>')) return null;
        var content = trimmed[1..].TrimStart();
        var colon = content.IndexOf(':');
        return colon > 0 ? content[..colon].Trim() : null;
    }

    /// <summary>The value of a <c>&gt; Key: value</c> line; empty when the line is not one.</summary>
    internal static string BlockquoteValue(string line)
    {
        var content = line.TrimStart();
        if (!content.StartsWith('>')) return string.Empty;
        content = content[1..].TrimStart();
        var colon = content.IndexOf(':');
        return colon > 0 ? content[(colon + 1)..].Trim() : string.Empty;
    }

    /// <summary>
    /// Map a legacy free-text status to the enum. The head (the text before the first <c>(</c> or
    /// <c>;</c>, lowercased, spaces collapsed) goes through the same table as
    /// <c>spec-status.sh migrate</c>; values it does not know fall back to spec-watcher's older prefix
    /// rules, so a legacy spec reads the same as it did before the enum.
    /// </summary>
    internal static SpecStatus NormaliseStatus(string raw)
    {
        var head = LegacyHead(raw);
        if (head.Length == 0) return SpecStatus.Unknown;

        var mapped = head switch
        {
            "planning" or "planned" or "draft" or "proposed" => SpecStatus.Planning,
            "ready" or "ready for implementation" or "approved" => SpecStatus.Ready,
            "in progress" or "in-progress" or "wip" or "started" => SpecStatus.InProgress,
            "testing" or "qa" or "verifying" or "in review" => SpecStatus.Testing,
            "implemented" or "complete" or "completed" or "done" or "shipped" => SpecStatus.Done,
            "on hold" or "on-hold" or "paused" or "parked" => SpecStatus.OnHold,
            "superseded" or "replaced" or "obsolete" or "cancelled" or "dropped" => SpecStatus.Superseded,
            _ => SpecStatus.Unknown,
        };
        if (mapped != SpecStatus.Unknown) return mapped;

        if (head.StartsWith("complete") || head.StartsWith("done") || head.StartsWith("shipped"))
            return SpecStatus.Done;
        if (head.StartsWith("in progress") || head.StartsWith("in-progress") || head.StartsWith("wip") || head.StartsWith("started"))
            return SpecStatus.InProgress;
        if (head.StartsWith("planning") || head.StartsWith("planned") || head.StartsWith("proposed") || head.StartsWith("draft"))
            return SpecStatus.Planning;
        return SpecStatus.Unknown;
    }

    private static string LegacyHead(string raw)
    {
        var cut = raw.IndexOfAny(['(', ';']);
        var head = cut >= 0 ? raw[..cut] : raw;
        return CollapseWhitespace(head).ToLowerInvariant();
    }

    /// <summary>
    /// The YAML frontmatter at the top of a spec.md, in the flat <c>key: value</c> form
    /// spec-status.sh writes: <c>---</c> on the first line, up to the next <c>---</c>. Null when the
    /// text has none (or it is never closed). Values are trimmed and double-quoted ones unescaped.
    /// </summary>
    internal static Frontmatter? ReadFrontmatter(string? text)
    {
        if (text is null) return null;
        var lines = text.Split('\n');
        if (lines.Length == 0 || lines[0].TrimEnd('\r') != "---") return null;

        var entries = new List<FrontmatterEntry>();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line == "---") return new Frontmatter(entries, i);

            var colon = line.IndexOf(':');
            if (colon < 1) continue;
            entries.Add(new FrontmatterEntry(line[..colon], FrontmatterLineValue(line), i));
        }
        return null;
    }

    /// <summary>The value of one <c>key: value</c> frontmatter line, trimmed and unquoted.</summary>
    internal static string FrontmatterLineValue(string line)
    {
        var colon = line.IndexOf(':');
        return colon < 1 ? string.Empty : Unquote(line[(colon + 1)..].Trim(' ', '\t', '\r'));
    }

    /// <summary>Strip surrounding double quotes and undo backslash escapes, as spec-status.sh's reader does.</summary>
    private static string Unquote(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"') return value;
        var inner = value[1..^1];
        var sb = new StringBuilder(inner.Length);
        for (var i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '\\' && i + 1 < inner.Length) i++;
            sb.Append(inner[i]);
        }
        return sb.ToString();
    }

    /// <summary>Count "- [ ]" / "- [x]" checkboxes. Returns (done, total, foundTasksFile).</summary>
    internal static (int Done, int Total, bool HasTasks) CountCheckboxes(string? tasksText)
    {
        if (tasksText is null) return (0, 0, false);
        int done = 0, total = 0;
        foreach (var line in EnumerateLines(tasksText))
        {
            var m = Checkbox().Match(line);
            if (!m.Success) continue;
            total++;
            if (m.Groups["mark"].Value is "x" or "X") done++;
        }
        return (done, total, true);
    }

    /// <summary>First non-heading, non-blank paragraph (consecutive text lines joined).</summary>
    internal static string? FirstParagraph(string? text)
    {
        if (text is null) return null;
        var sb = new StringBuilder();
        foreach (var raw in EnumerateLines(text))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                if (sb.Length > 0) break; // end of the first paragraph
                continue;                 // leading blank lines
            }
            if (line.StartsWith('#')) continue;   // skip the H1 heading
            if (line.StartsWith('>')) continue;    // skip blockquote metadata
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(line);
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    /// <summary>First paragraph under a "## Overview" heading in spec.md.</summary>
    internal static string? OverviewParagraph(string? specText)
    {
        if (specText is null) return null;
        var lines = EnumerateLines(specText).ToArray();
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith("## ")) continue;
            var heading = lines[i].TrimStart()[3..].Trim();
            if (!heading.Equals("Overview", StringComparison.OrdinalIgnoreCase)) continue;
            var sb = new StringBuilder();
            for (var j = i + 1; j < lines.Length; j++)
            {
                var line = lines[j].Trim();
                if (line.StartsWith("## ")) break;
                if (line.Length == 0)
                {
                    if (sb.Length > 0) break;
                    continue;
                }
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(line);
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }
        return null;
    }

    internal static string DeslugFolder(string folder)
    {
        var name = DatePrefix().Replace(folder, string.Empty);
        var words = name.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0
            ? folder
            : string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static DateOnly? FolderDate(string folder)
    {
        var m = DatePrefix().Match(folder);
        return m.Success && DateOnly.TryParseExact(
            m.Value.TrimEnd('-'), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
    }

    private static DateOnly? ParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        // Take the leading YYYY-MM-DD if present (annotations may follow).
        var token = raw.Trim().Split(' ', '\t')[0];
        return DateOnly.TryParseExact(token, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
    }

    private static IEnumerable<string> EnumerateLines(string text)
    {
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
            yield return line;
    }

    private static string CollapseWhitespace(string s) =>
        string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
}

/// <summary>One <c>key: value</c> line of a spec's frontmatter.</summary>
/// <param name="Key">The key, exactly as written.</param>
/// <param name="Value">The value, trimmed and unquoted.</param>
/// <param name="Line">0-based line index in spec.md, counted the way <c>Split('\n')</c> counts.</param>
internal sealed record FrontmatterEntry(string Key, string Value, int Line);

/// <summary>A parsed frontmatter block.</summary>
/// <param name="Entries">Its key lines, in file order.</param>
/// <param name="EndLine">Line index of the closing <c>---</c>.</param>
internal sealed record Frontmatter(IReadOnlyList<FrontmatterEntry> Entries, int EndLine)
{
    /// <summary>The first value for <paramref name="key"/>, or null when it is absent.</summary>
    public string? Get(string key) => Entries.FirstOrDefault(e => e.Key == key)?.Value;

    /// <summary>The line index of <paramref name="key"/>, or -1 when it is absent.</summary>
    public int LineOf(string key) => Entries.FirstOrDefault(e => e.Key == key)?.Line ?? -1;
}
