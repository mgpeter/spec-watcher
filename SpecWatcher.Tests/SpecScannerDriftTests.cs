using SpecWatcher;
using Xunit;

namespace SpecWatcher.Tests;

public class SpecScannerDriftTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sw-drift-" + Guid.NewGuid().ToString("N"));

    public SpecScannerDriftTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private string MakeSpec(string folder, string status, string tasks)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "spec.md"), $"# Spec\n\n> Spec: {folder}\n> Status: {status}\n");
        File.WriteAllText(Path.Combine(dir, "tasks.md"), tasks);
        return dir;
    }

    [Fact]
    public async Task ScanAsync_Populates_Drift_On_Rows()
    {
        // Planning but with a checked box → Understated.
        MakeSpec("2026-07-20-a", "Planning", "- [x] one\n- [ ] two\n");

        var result = await SpecScanner.ScanAsync(_root, DateTimeOffset.UtcNow, DriftOptions.Default);

        var row = Assert.Single(result.Rows);
        Assert.Equal(DriftState.Understated, row.Drift);
        Assert.False(string.IsNullOrEmpty(row.DriftReason));
    }

    [Fact]
    public async Task ScanAsync_Captures_LastModifiedUtc()
    {
        MakeSpec("2026-07-20-b", "Planning", "- [ ] one\n");

        var result = await SpecScanner.ScanAsync(_root, DateTimeOffset.UtcNow, DriftOptions.Default);

        var row = Assert.Single(result.Rows);
        Assert.NotNull(row.LastModifiedUtc);
    }

    [Fact]
    public async Task ScanAsync_Idle_Off_By_Default_On_Fresh_Files()
    {
        // Fresh files (just written) are recent, so even in-progress specs are never idle by default.
        MakeSpec("2026-07-20-c", "In progress", "- [ ] one\n- [ ] two\n");

        var result = await SpecScanner.ScanAsync(_root, DateTimeOffset.UtcNow, DriftOptions.Default);

        Assert.Equal(DriftState.None, Assert.Single(result.Rows).Drift);
    }

    [Fact]
    public async Task ScanAsync_Reads_A_Migrated_Folder_With_Statuses_And_Drift()
    {
        // As `spec-status.sh migrate --write` leaves specs, next to one still on a legacy line.
        void Spec(string folder, string spec, string tasks)
        {
            var dir = Path.Combine(_root, folder);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "spec.md"), spec);
            File.WriteAllText(Path.Combine(dir, "tasks.md"), tasks);
        }
        Spec("2026-11-27-markets",
            "---\nstatus: ready\nstatus_note: \"Phase 2, after the NPC traffic spec\"\nstatus_updated: 2026-12-12\napproved: 2026-11-27\n---\n# Spec\n\n> Spec: Markets\n",
            "- [x] 1. one\n- [ ] 2. two\n");
        Spec("2026-11-28-docking",
            "---\nstatus: testing\nstatus_updated: 2026-12-12\n---\n# Spec\n\n> Spec: Docking\n",
            "- [x] 1. one\n- [x] 2. two\n");
        Spec("2026-11-29-hulls",
            "---\r\nstatus: on-hold\r\nstatus_note: \"waiting on art\"\r\nheld_from: in-progress\r\n---\r\n# Spec\r\n",
            "- [x] 1. one\n- [ ] 2. two\n");
        Spec("2026-11-30-legacy",
            "# Spec\n\n> Spec: Legacy\n> Status: Implemented (2026-12-10)\n",
            "- [x] 1. one\n- [ ] 2. two\n");

        var result = await SpecScanner.ScanAsync(_root, DateTimeOffset.UtcNow, DriftOptions.Default);
        var rows = result.Rows.ToDictionary(r => r.Folder);

        Assert.Equal(SpecStatus.Ready, rows["2026-11-27-markets"].Status);
        Assert.Equal("Phase 2, after the NPC traffic spec", rows["2026-11-27-markets"].StatusRaw);
        Assert.Equal(DriftState.Understated, rows["2026-11-27-markets"].Drift);

        Assert.Equal(SpecStatus.Testing, rows["2026-11-28-docking"].Status);
        Assert.Equal(DriftState.None, rows["2026-11-28-docking"].Drift);

        Assert.Equal(SpecStatus.OnHold, rows["2026-11-29-hulls"].Status);
        Assert.Equal("waiting on art", rows["2026-11-29-hulls"].StatusRaw);
        Assert.Equal(DriftState.None, rows["2026-11-29-hulls"].Drift);

        Assert.Equal(SpecStatus.Done, rows["2026-11-30-legacy"].Status);
        Assert.False(rows["2026-11-30-legacy"].StatusFromFrontmatter);
        Assert.Equal(DriftState.Overstated, rows["2026-11-30-legacy"].Drift);
        Assert.Equal("Marked Done, but 1/2 tasks checked", rows["2026-11-30-legacy"].DriftReason);
    }
}
