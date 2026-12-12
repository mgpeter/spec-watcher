using System.Text;
using SpecWatcher;
using Xunit;

namespace SpecWatcher.Tests;

/// <summary>
/// How a spec's status is read: the YAML frontmatter written by ue-specs' spec-status.sh first, the
/// legacy <c>&gt; Status:</c> blockquote line as a fallback, and the legacy head table that maps old
/// free-text values onto the seven-value enum.
/// </summary>
public class SpecParserStatusTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sw-status-" + Guid.NewGuid().ToString("N"));

    public SpecParserStatusTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private string MakeSpec(string spec, string? tasks = null, bool bom = false, string folder = "2026-12-11-x")
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        var body = Encoding.UTF8.GetBytes(spec);
        File.WriteAllBytes(Path.Combine(dir, "spec.md"), bom ? Encoding.UTF8.GetPreamble().Concat(body).ToArray() : body);
        if (tasks is not null) File.WriteAllText(Path.Combine(dir, "tasks.md"), tasks);
        return dir;
    }

    // A spec exactly as `spec-status.sh migrate --write` leaves it.
    private const string Migrated =
        "---\n" +
        "status: ready\n" +
        "status_note: \"Phase 2, after the NPC traffic spec\"\n" +
        "status_updated: 2026-12-12\n" +
        "approved: 2026-11-27\n" +
        "---\n" +
        "# Spec Requirements Document\n\n" +
        "> Spec: Dynamic markets and trading\n" +
        "> Created: 2026-11-27\n\n" +
        "## Overview\n\nPrices move with supply.\n";

    // ---- frontmatter -----------------------------------------------------

    [Fact]
    public void Reads_The_Status_From_The_Frontmatter()
    {
        var row = SpecParser.Parse(MakeSpec(Migrated));

        Assert.Equal(SpecStatus.Ready, row.Status);
        Assert.True(row.StatusFromFrontmatter);
    }

    [Fact]
    public void StatusRaw_Holds_The_Status_Note_For_A_Frontmatter_Spec()
    {
        var row = SpecParser.Parse(MakeSpec(Migrated));

        Assert.Equal("Phase 2, after the NPC traffic spec", row.StatusRaw);
    }

    [Fact]
    public void StatusRaw_Is_Empty_When_There_Is_No_Note()
    {
        var row = SpecParser.Parse(MakeSpec("---\nstatus: done\nstatus_updated: 2026-12-12\n---\n# Spec\n"));

        Assert.Equal(SpecStatus.Done, row.Status);
        Assert.Equal(string.Empty, row.StatusRaw);
    }

    [Fact]
    public void The_Blockquote_Header_Still_Gives_Name_Created_And_Overview()
    {
        var row = SpecParser.Parse(MakeSpec(Migrated));

        Assert.Equal("Dynamic markets and trading", row.Name);
        Assert.Equal(new DateOnly(2026, 11, 27), row.Created);
        Assert.Equal("Prices move with supply.", row.Description);
    }

    [Theory]
    [InlineData("planning", SpecStatus.Planning)]
    [InlineData("ready", SpecStatus.Ready)]
    [InlineData("in-progress", SpecStatus.InProgress)]
    [InlineData("testing", SpecStatus.Testing)]
    [InlineData("done", SpecStatus.Done)]
    [InlineData("on-hold", SpecStatus.OnHold)]
    [InlineData("superseded", SpecStatus.Superseded)]
    public void Reads_Each_Of_The_Seven_Values(string value, SpecStatus expected)
    {
        var row = SpecParser.Parse(MakeSpec($"---\nstatus: {value}\n---\n# Spec\n"));

        Assert.Equal(expected, row.Status);
    }

    [Fact]
    public void Unescapes_A_Quoted_Note()
    {
        var row = SpecParser.Parse(MakeSpec("---\nstatus: on-hold\nstatus_note: \"the \\\"owner\\\" said C:\\\\wait\"\n---\n# Spec\n"));

        Assert.Equal("the \"owner\" said C:\\wait", row.StatusRaw);
    }

    [Fact]
    public void Accepts_A_Quoted_Status_Value_As_The_Script_Does()
    {
        var row = SpecParser.Parse(MakeSpec("---\nstatus: \"testing\"\n---\n# Spec\n"));

        Assert.Equal(SpecStatus.Testing, row.Status);
    }

    [Fact]
    public void Reads_A_CRLF_Frontmatter()
    {
        var spec = Migrated.Replace("\n", "\r\n");

        var row = SpecParser.Parse(MakeSpec(spec));

        Assert.Equal(SpecStatus.Ready, row.Status);
        Assert.Equal("Phase 2, after the NPC traffic spec", row.StatusRaw);
        Assert.Equal("Dynamic markets and trading", row.Name);
    }

    [Fact]
    public void Reads_A_Frontmatter_After_A_Byte_Order_Mark()
    {
        var row = SpecParser.Parse(MakeSpec(Migrated, bom: true));

        Assert.Equal(SpecStatus.Ready, row.Status);
    }

    [Fact]
    public void The_Frontmatter_Wins_Over_A_Leftover_Status_Line()
    {
        var spec = "---\nstatus: done\ncompleted: 2026-12-10\n---\n# Spec\n\n> Spec: X\n> Status: Planning\n";

        var row = SpecParser.Parse(MakeSpec(spec));

        Assert.Equal(SpecStatus.Done, row.Status);
        Assert.True(row.StatusFromFrontmatter);
    }

    [Fact]
    public void Unknown_Keys_Do_Not_Get_In_The_Way()
    {
        var spec = "---\nowner: piotr\nstatus: in-progress\ndepends_on: [2026-11-27-contract-board]\n---\n# Spec\n";

        Assert.Equal(SpecStatus.InProgress, SpecParser.Parse(MakeSpec(spec)).Status);
    }

    [Theory]
    [InlineData("Done")]                       // the script writes lowercase only; `check` calls this invalid
    [InlineData("complete")]
    [InlineData("Implemented (2026-12-10)")]
    [InlineData("blocked")]
    public void A_Value_Outside_The_Enum_Reads_As_Unknown_And_Shows_The_Raw_Value(string value)
    {
        var spec = $"---\nstatus: {value}\nstatus_note: \"a note\"\n---\n# Spec\n";

        var row = SpecParser.Parse(MakeSpec(spec));

        Assert.Equal(SpecStatus.Unknown, row.Status);
        Assert.True(row.StatusFromFrontmatter);
        Assert.Equal(value, row.StatusRaw);
    }

    // ---- blockquote fallback ---------------------------------------------

    [Fact]
    public void Falls_Back_To_The_Blockquote_Line_Without_A_Frontmatter()
    {
        var row = SpecParser.Parse(MakeSpec("# Spec\n\n> Spec: X\n> Status: In progress (approved 2026-12-11)\n"));

        Assert.Equal(SpecStatus.InProgress, row.Status);
        Assert.False(row.StatusFromFrontmatter);
        Assert.Equal("In progress (approved 2026-12-11)", row.StatusRaw);
    }

    [Fact]
    public void Falls_Back_When_The_Frontmatter_Has_No_Status_Key()
    {
        var row = SpecParser.Parse(MakeSpec("---\nowner: piotr\n---\n# Spec\n\n> Status: Ready for implementation\n"));

        Assert.Equal(SpecStatus.Ready, row.Status);
        Assert.False(row.StatusFromFrontmatter);
    }

    [Fact]
    public void An_Unclosed_Frontmatter_Is_Not_A_Frontmatter()
    {
        var row = SpecParser.Parse(MakeSpec("---\nstatus: done\n# Spec\n\n> Status: Planning\n"));

        Assert.Equal(SpecStatus.Planning, row.Status);
        Assert.False(row.StatusFromFrontmatter);
    }

    [Fact]
    public void A_Frontmatter_Must_Start_On_The_First_Line()
    {
        var row = SpecParser.Parse(MakeSpec("# Spec\n\n---\nstatus: done\n---\n\n> Status: Planning\n"));

        Assert.Equal(SpecStatus.Planning, row.Status);
        Assert.False(row.StatusFromFrontmatter);
    }

    [Fact]
    public void Reads_A_CRLF_Legacy_Status_Line()
    {
        var row = SpecParser.Parse(MakeSpec("# Spec\r\n\r\n> Spec: X\r\n> Status: Implemented (2026-12-10)\r\n"));

        Assert.Equal(SpecStatus.Done, row.Status);
        Assert.Equal("Implemented (2026-12-10)", row.StatusRaw);
    }

    // ---- the all-ticked inference ----------------------------------------

    [Fact]
    public void A_Legacy_Spec_With_No_Status_And_Every_Box_Ticked_Reads_As_Done()
    {
        var row = SpecParser.Parse(MakeSpec("# Spec\n\n> Spec: X\n", "- [x] one\n- [x] two\n"));

        Assert.Equal(SpecStatus.Done, row.Status);
    }

    [Fact]
    public void A_Frontmatter_Spec_Is_Never_Inferred_From_Its_Ticks()
    {
        var row = SpecParser.Parse(MakeSpec("---\nstatus: planning\n---\n# Spec\n", "- [x] one\n- [x] two\n"));

        Assert.Equal(SpecStatus.Planning, row.Status);
    }

    [Fact]
    public void An_Invalid_Frontmatter_Status_Is_Not_Inferred_Either()
    {
        var row = SpecParser.Parse(MakeSpec("---\nstatus: finished\n---\n# Spec\n", "- [x] one\n"));

        Assert.Equal(SpecStatus.Unknown, row.Status);
    }

    // ---- the legacy head table (technical-spec section 6) ---------------

    [Theory]
    [InlineData("Planning", SpecStatus.Planning)]
    [InlineData("planning", SpecStatus.Planning)]
    [InlineData("PLANNING", SpecStatus.Planning)]
    [InlineData("Planned", SpecStatus.Planning)]
    [InlineData("Draft", SpecStatus.Planning)]
    [InlineData("Proposed", SpecStatus.Planning)]
    [InlineData("Ready", SpecStatus.Ready)]
    [InlineData("Ready for implementation (reviewed 2026-11-27)", SpecStatus.Ready)]
    [InlineData("Ready for Implementation (after the contract board spec)", SpecStatus.Ready)]
    [InlineData("Approved", SpecStatus.Ready)]
    [InlineData("In progress (approved 2026-12-11; tasks 1 to 3 done, ...)", SpecStatus.InProgress)]
    [InlineData("in-progress", SpecStatus.InProgress)]
    [InlineData("WIP", SpecStatus.InProgress)]
    [InlineData("Started", SpecStatus.InProgress)]
    [InlineData("Testing", SpecStatus.Testing)]
    [InlineData("QA", SpecStatus.Testing)]
    [InlineData("Verifying", SpecStatus.Testing)]
    [InlineData("In review", SpecStatus.Testing)]
    [InlineData("Implemented", SpecStatus.Done)]
    [InlineData("Implemented (2026-12-10)", SpecStatus.Done)]
    [InlineData("Implemented (2026-12-03; reviewed 2026-11-29)", SpecStatus.Done)]
    [InlineData("Complete (QA fixes of 2026-12-10 applied and verified)", SpecStatus.Done)]
    [InlineData("Completed", SpecStatus.Done)]
    [InlineData("Done", SpecStatus.Done)]
    [InlineData("Shipped", SpecStatus.Done)]
    [InlineData("On hold", SpecStatus.OnHold)]
    [InlineData("on-hold", SpecStatus.OnHold)]
    [InlineData("Paused", SpecStatus.OnHold)]
    [InlineData("Parked", SpecStatus.OnHold)]
    [InlineData("Superseded", SpecStatus.Superseded)]
    [InlineData("Replaced", SpecStatus.Superseded)]
    [InlineData("Obsolete", SpecStatus.Superseded)]
    [InlineData("Cancelled", SpecStatus.Superseded)]
    [InlineData("Dropped (folded into the markets spec)", SpecStatus.Superseded)]
    [InlineData("Ready; queued after repositioning guidance", SpecStatus.Ready)]
    [InlineData("  In   Progress  ", SpecStatus.InProgress)]
    public void NormaliseStatus_Maps_The_Legacy_Heads(string raw, SpecStatus expected)
    {
        Assert.Equal(expected, SpecParser.NormaliseStatus(raw));
    }

    [Theory]
    [InlineData("Complete - awaiting sign-off", SpecStatus.Done)]   // old prefix rule, kept
    [InlineData("Done 2026-07-20", SpecStatus.Done)]
    [InlineData("WIP: the HUD", SpecStatus.InProgress)]
    [InlineData("Drafting", SpecStatus.Planning)]
    public void NormaliseStatus_Keeps_The_Old_Prefix_Rules_For_Other_Legacy_Values(string raw, SpecStatus expected)
    {
        Assert.Equal(expected, SpecParser.NormaliseStatus(raw));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Banana (2026-12-01)")]
    [InlineData("Blocked")]
    [InlineData("(2026-12-01) Done")]
    public void NormaliseStatus_Leaves_Anything_Else_Unknown(string raw)
    {
        Assert.Equal(SpecStatus.Unknown, SpecParser.NormaliseStatus(raw));
    }

    // ---- frontmatter reader ----------------------------------------------

    [Fact]
    public void ReadFrontmatter_Returns_Null_Without_One()
    {
        Assert.Null(SpecParser.ReadFrontmatter("# Spec\n"));
        Assert.Null(SpecParser.ReadFrontmatter(null));
        Assert.Null(SpecParser.ReadFrontmatter("---\nstatus: done\n"));
    }

    [Fact]
    public void ReadFrontmatter_Returns_Flat_Keys_With_Their_Line_Index()
    {
        var fm = SpecParser.ReadFrontmatter(Migrated);

        Assert.NotNull(fm);
        Assert.Equal("ready", fm!.Get("status"));
        Assert.Equal(1, fm.LineOf("status"));
        Assert.Equal("2026-11-27", fm.Get("approved"));
        Assert.Null(fm.Get("completed"));
        Assert.Equal(-1, fm.LineOf("completed"));
        Assert.Equal(5, fm.EndLine);
    }
}
