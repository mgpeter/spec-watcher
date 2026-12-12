using System.Collections.Immutable;
using SpecWatcher;
using SpecWatcher.Input;
using Xunit;

namespace SpecWatcher.Tests;

/// <summary>
/// The status picker on a migrated spec, driven through a real <see cref="WatchCommand"/> with real
/// key events over real files: open the spec, tab to its frontmatter status, pick a value, and check
/// both the frontmatter on disk and what the board shows.
/// </summary>
public class FrontmatterEditingEndToEndTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sw-fm-e2e-" + Guid.NewGuid().ToString("N"));
    private readonly string _specDir;

    private const string SpecMd =
        "---\n" +
        "status: ready\n" +
        "status_note: \"after the contract board spec\"\n" +
        "status_updated: 2026-12-01\n" +
        "approved: 2026-12-01\n" +
        "---\n" +
        "# Spec Requirements Document\n\n" +
        "> Spec: Markets\n" +
        "> Created: 2026-11-27\n\n" +
        "## Overview\n\nPrices move.\n";

    private const string TasksMd = "# Spec Tasks\n\n## Tasks\n\n- [ ] 1. First\n  - [ ] 1.1 Nested\n- [ ] 2. Second\n";

    public FrontmatterEditingEndToEndTests()
    {
        _specDir = Path.Combine(_root, "2026-11-27-markets");
        Directory.CreateDirectory(_specDir);
        File.WriteAllText(SpecPath, SpecMd);
        File.WriteAllText(Path.Combine(_specDir, "tasks.md"), TasksMd);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private string SpecPath => Path.Combine(_specDir, "spec.md");

    private (WatchCommand Command, ScanResult Data) Open()
    {
        var command = new WatchCommand { ViewportOverride = (120, 30) };
        command.ApplySettings(new WatchSettings { RepoPath = Directory.GetCurrentDirectory() });

        var row = SpecParser.Parse(_specDir);
        var data = new ScanResult(ImmutableArray.Create(row), DateTimeOffset.Now);

        command.HandleInput(InputEvent.FromKey(ConsoleKey.Enter), data);
        Assert.True(command.InDetailView);
        return (command, data);
    }

    private static void Press(WatchCommand command, ScanResult data, ConsoleKey key) =>
        command.HandleInput(InputEvent.FromKey(key, '\0', false), data);

    [Fact]
    public void The_Board_Shows_The_Frontmatter_Status()
    {
        var row = SpecParser.Parse(_specDir);

        Assert.Equal(SpecStatus.Ready, row.Status);
        Assert.Equal("after the contract board spec", row.StatusRaw);
    }

    [Fact]
    public void The_Picker_Offers_The_Seven_Values_And_Opens_On_The_Current_One()
    {
        var (command, data) = Open();

        Press(command, data, ConsoleKey.Tab);          // the frontmatter status line
        Press(command, data, ConsoleKey.Spacebar);

        Assert.True(command.PickerOpen);
        Assert.Equal(WatchCommand.FrontmatterStatusChoices, command.PickerChoices);
        Assert.Equal(1, command.PickerIndex);          // "ready"
    }

    [Fact]
    public void Choosing_A_Value_Rewrites_The_Frontmatter_And_The_Board()
    {
        var (command, data) = Open();
        var today = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd");

        Press(command, data, ConsoleKey.Tab);
        Press(command, data, ConsoleKey.Spacebar);     // on "ready"
        Press(command, data, ConsoleKey.DownArrow);    // "in-progress"
        Press(command, data, ConsoleKey.Enter);

        Assert.False(command.PickerOpen);
        Assert.Equal(
            "---\n" +
            "status: in-progress\n" +
            $"status_updated: {today}\n" +
            "approved: 2026-12-01\n" +
            $"started: {today}\n" +
            "---\n" +
            "# Spec Requirements Document\n\n> Spec: Markets\n> Created: 2026-11-27\n\n## Overview\n\nPrices move.\n",
            File.ReadAllText(SpecPath));

        var row = Assert.Single(command.Latest.Rows);
        Assert.Equal(SpecStatus.InProgress, row.Status);
        Assert.Equal(string.Empty, row.StatusRaw);
    }

    [Fact]
    public void A_Status_Ahead_Of_The_Ticks_Raises_Drift_Straight_Away()
    {
        var (command, data) = Open();

        Press(command, data, ConsoleKey.Tab);
        Press(command, data, ConsoleKey.Spacebar);
        Press(command, data, ConsoleKey.End);          // "superseded"
        Press(command, data, ConsoleKey.UpArrow);      // "on-hold"
        Press(command, data, ConsoleKey.UpArrow);      // "done"
        Press(command, data, ConsoleKey.Enter);

        var row = Assert.Single(command.Latest.Rows);
        Assert.Equal(SpecStatus.Done, row.Status);
        Assert.Equal(DriftState.Overstated, row.Drift);
        Assert.Equal("Marked Done, but 0/3 tasks checked", row.DriftReason);
    }

    [Fact]
    public void Escape_Closes_The_Picker_Without_Writing()
    {
        var (command, data) = Open();
        var before = File.ReadAllBytes(SpecPath);

        Press(command, data, ConsoleKey.Tab);
        Press(command, data, ConsoleKey.Spacebar);
        Press(command, data, ConsoleKey.DownArrow);
        Press(command, data, ConsoleKey.Escape);

        Assert.False(command.PickerOpen);
        Assert.Equal(before, File.ReadAllBytes(SpecPath));
    }

    [Fact]
    public void An_External_Status_Change_Is_Refused()
    {
        var (command, data) = Open();
        Press(command, data, ConsoleKey.Tab);
        Press(command, data, ConsoleKey.Spacebar);

        var external = SpecMd.Replace("status: ready", "status: in-progress");
        File.WriteAllText(SpecPath, external);

        Press(command, data, ConsoleKey.DownArrow);
        Press(command, data, ConsoleKey.Enter);

        Assert.Equal(external, File.ReadAllText(SpecPath));
    }
}
