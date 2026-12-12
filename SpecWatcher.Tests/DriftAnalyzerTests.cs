using SpecWatcher;
using Xunit;

namespace SpecWatcher.Tests;

public class DriftAnalyzerTests
{
    private static readonly DateTimeOffset Now = new(2026, 07, 20, 12, 0, 0, TimeSpan.Zero);

    private static SpecRow Row(
        SpecStatus status, int done, int total, bool hasTasks = true, DateTimeOffset? modified = null) =>
        new("Name", "desc", status, status.ToString(), null, done, total, hasTasks, "2026-07-20-x", "/x", modified);

    // ---- Task 1: data contract defaults ----

    [Fact]
    public void SpecRow_HasSafeDriftDefaults()
    {
        var row = new SpecRow("N", "d", SpecStatus.Planning, "", null, 0, 0, false, "f", "/f");
        Assert.Null(row.LastModifiedUtc);
        Assert.Equal(DriftState.None, row.Drift);
        Assert.Null(row.DriftReason);
    }

    // ---- Task 2: contradiction detection ----

    [Fact]
    public void Complete_But_Unchecked_Is_Overstated()
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(SpecStatus.Done, 4, 9), Now, DriftOptions.Default);
        Assert.Equal(DriftState.Overstated, state);
        Assert.Equal("Marked Done, but 4/9 tasks checked", reason);
    }

    [Fact]
    public void Testing_But_Unchecked_Is_Overstated()
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(SpecStatus.Testing, 4, 9), Now, DriftOptions.Default);
        Assert.Equal(DriftState.Overstated, state);
        Assert.Equal("Marked Testing, but 4/9 tasks checked", reason);
    }

    [Fact]
    public void Ready_With_Some_Checked_Is_Understated()
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(SpecStatus.Ready, 1, 6), Now, DriftOptions.Default);
        Assert.Equal(DriftState.Understated, state);
        Assert.Equal("Marked Ready, but 1/6 tasks in progress", reason);
    }

    [Fact]
    public void InProgress_With_Every_Box_Checked_Is_Understated()
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(SpecStatus.InProgress, 6, 6), Now, DriftOptions.Default);
        Assert.Equal(DriftState.Understated, state);
        Assert.Equal("All 6 tasks checked, still marked In progress", reason);
    }

    [Theory]
    [InlineData(SpecStatus.OnHold, 0, 5)]
    [InlineData(SpecStatus.OnHold, 3, 5)]
    [InlineData(SpecStatus.OnHold, 5, 5)]
    [InlineData(SpecStatus.Superseded, 0, 5)]
    [InlineData(SpecStatus.Superseded, 2, 5)]
    [InlineData(SpecStatus.Superseded, 5, 5)]
    public void OnHold_And_Superseded_Never_Drift(SpecStatus status, int done, int total)
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(status, done, total), Now, DriftOptions.Default);
        Assert.Equal(DriftState.None, state);
        Assert.Null(reason);
    }

    [Fact]
    public void OnHold_Is_Never_Idle()
    {
        var row = Row(SpecStatus.OnHold, 2, 5, modified: Now.AddDays(-100));
        var (state, _) = DriftAnalyzer.Analyze(row, Now, new DriftOptions(7));
        Assert.Equal(DriftState.None, state);
    }

    [Theory]
    [InlineData(SpecStatus.Planning)]
    [InlineData(SpecStatus.Ready)]
    [InlineData(SpecStatus.InProgress)]
    public void AllChecked_But_NotComplete_Is_Understated(SpecStatus status)
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(status, 5, 5), Now, DriftOptions.Default);
        Assert.Equal(DriftState.Understated, state);
        Assert.Contains("All 5 tasks checked", reason);
    }

    [Fact]
    public void Planning_With_Some_Checked_Is_Understated()
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(SpecStatus.Planning, 2, 6), Now, DriftOptions.Default);
        Assert.Equal(DriftState.Understated, state);
        Assert.Equal("Marked Planning, but 2/6 tasks in progress", reason);
    }

    [Theory]
    [InlineData(SpecStatus.Done, 5, 5)]   // healthy complete
    [InlineData(SpecStatus.Testing, 5, 5)] // every box ticked, QA still to come
    [InlineData(SpecStatus.InProgress, 0, 5)] // in progress, nothing yet
    [InlineData(SpecStatus.InProgress, 3, 5)]
    [InlineData(SpecStatus.Ready, 0, 5)]
    [InlineData(SpecStatus.Planning, 0, 5)]
    public void Healthy_Is_None(SpecStatus status, int done, int total)
    {
        var (state, reason) = DriftAnalyzer.Analyze(Row(status, done, total), Now, DriftOptions.Default);
        Assert.Equal(DriftState.None, state);
        Assert.Null(reason);
    }

    [Fact]
    public void NoTasks_Is_None()
    {
        var (state, _) = DriftAnalyzer.Analyze(Row(SpecStatus.Done, 0, 0, hasTasks: false), Now, DriftOptions.Default);
        Assert.Equal(DriftState.None, state);
    }

    [Fact]
    public void EmptyTasks_Is_None()
    {
        var (state, _) = DriftAnalyzer.Analyze(Row(SpecStatus.Done, 0, 0, hasTasks: true), Now, DriftOptions.Default);
        Assert.Equal(DriftState.None, state);
    }

    [Fact]
    public void Unknown_Status_Is_None()
    {
        var (state, _) = DriftAnalyzer.Analyze(Row(SpecStatus.Unknown, 3, 5), Now, DriftOptions.Default);
        Assert.Equal(DriftState.None, state);
    }

    // ---- Task 3: idle detection (opt-in) ----

    [Fact]
    public void InProgress_Old_Is_Idle_When_Enabled()
    {
        var row = Row(SpecStatus.InProgress, 2, 5, modified: Now.AddDays(-10));
        var (state, reason) = DriftAnalyzer.Analyze(row, Now, new DriftOptions(7));
        Assert.Equal(DriftState.Idle, state);
        Assert.Equal("In progress, no file change in 10d", reason);
    }

    [Fact]
    public void InProgress_Recent_Is_None()
    {
        var row = Row(SpecStatus.InProgress, 2, 5, modified: Now.AddDays(-2));
        var (state, _) = DriftAnalyzer.Analyze(row, Now, new DriftOptions(7));
        Assert.Equal(DriftState.None, state);
    }

    [Fact]
    public void Idle_Off_By_Default()
    {
        var row = Row(SpecStatus.InProgress, 2, 5, modified: Now.AddDays(-100));
        var (state, _) = DriftAnalyzer.Analyze(row, Now, DriftOptions.Default);
        Assert.Equal(DriftState.None, state);
    }

    [Fact]
    public void Null_Mtime_Never_Idle()
    {
        var row = Row(SpecStatus.InProgress, 2, 5, modified: null);
        var (state, _) = DriftAnalyzer.Analyze(row, Now, new DriftOptions(7));
        Assert.Equal(DriftState.None, state);
    }

    [Fact]
    public void Future_Mtime_Is_None()
    {
        var row = Row(SpecStatus.InProgress, 2, 5, modified: Now.AddDays(+5));
        var (state, _) = DriftAnalyzer.Analyze(row, Now, new DriftOptions(7));
        Assert.Equal(DriftState.None, state);
    }

    [Fact]
    public void Contradiction_Beats_Idle()
    {
        // Complete-but-unchecked AND old: contradiction wins.
        var row = Row(SpecStatus.Done, 3, 9, modified: Now.AddDays(-100));
        var (state, _) = DriftAnalyzer.Analyze(row, Now, new DriftOptions(7));
        Assert.Equal(DriftState.Overstated, state);
    }
}
