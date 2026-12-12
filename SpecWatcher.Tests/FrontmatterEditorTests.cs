using System.Text;
using SpecWatcher;
using Xunit;

namespace SpecWatcher.Tests;

/// <summary>
/// Writing a migrated spec's status into its frontmatter, with the format rules spec-status.sh keeps:
/// flat keys, unknown keys left in place, empty keys omitted, line endings and BOM preserved, and the
/// rest of the file byte-identical. Every case asserts the whole file.
/// </summary>
public class FrontmatterEditorTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 13);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "sw-fm-" + Guid.NewGuid().ToString("N"));

    public FrontmatterEditorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch { /* best effort */ }
    }

    private string Write(string content, bool bom = false)
    {
        var path = Path.Combine(_root, "spec.md");
        var body = Encoding.UTF8.GetBytes(content);
        File.WriteAllBytes(path, bom ? Encoding.UTF8.GetPreamble().Concat(body).ToArray() : body);
        return path;
    }

    private static string ReadRaw(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));

    private const string Body = "# Spec Requirements Document\n\n> Spec: Markets\n> Created: 2026-11-27\n";

    private static EditResult Set(string path, SpecStatus status, string? expected = null) =>
        SpecEditor.SetFrontmatterStatus(path, status, expected, Today);

    // ---- status, status_updated, status_note ----------------------------

    [Fact]
    public void Writes_Status_Stamps_The_Date_And_Clears_The_Note()
    {
        var path = Write(
            "---\nstatus: in-progress\nstatus_note: \"QA pass still to run\"\nstatus_updated: 2026-12-11\napproved: 2026-12-10\nstarted: 2026-12-11\n---\n" + Body);

        Assert.Equal(EditResult.Ok, Set(path, SpecStatus.Testing, "status: in-progress"));

        Assert.Equal(
            "---\nstatus: testing\nstatus_updated: 2026-12-13\napproved: 2026-12-10\nstarted: 2026-12-11\n---\n" + Body,
            ReadRaw(path));
    }

    [Fact]
    public void Inserts_Status_Updated_After_Status_When_It_Is_Missing()
    {
        var path = Write("---\nstatus: testing\n---\n" + Body);

        Assert.Equal(EditResult.Ok, Set(path, SpecStatus.InProgress));

        Assert.Equal("---\nstatus: in-progress\nstatus_updated: 2026-12-13\nstarted: 2026-12-13\n---\n" + Body, ReadRaw(path));
    }

    [Fact]
    public void Keeps_Unknown_Keys_Where_They_Are()
    {
        var path = Write("---\nowner: piotr\nstatus: planning\nreviewer: sam\ndepends_on: [2026-11-27-npc-traffic]\n---\n" + Body);

        Assert.Equal(EditResult.Ok, Set(path, SpecStatus.Ready));

        Assert.Equal(
            "---\nowner: piotr\nstatus: ready\nstatus_updated: 2026-12-13\napproved: 2026-12-13\nreviewer: sam\ndepends_on: [2026-11-27-npc-traffic]\n---\n" + Body,
            ReadRaw(path));
    }

    // ---- lifecycle dates (the --force case of spec-status.sh set) --------

    [Fact]
    public void Entering_Ready_Stamps_Approved()
    {
        var path = Write("---\nstatus: planning\nstatus_updated: 2026-12-01\n---\n" + Body);

        Set(path, SpecStatus.Ready);

        Assert.Equal("---\nstatus: ready\nstatus_updated: 2026-12-13\napproved: 2026-12-13\n---\n" + Body, ReadRaw(path));
    }

    [Fact]
    public void Entering_InProgress_Keeps_An_Existing_Started_Date_And_Removes_Completed()
    {
        var path = Write("---\nstatus: done\nstatus_updated: 2026-12-10\nstarted: 2026-12-01\ncompleted: 2026-12-10\n---\n" + Body);

        Set(path, SpecStatus.InProgress);

        Assert.Equal("---\nstatus: in-progress\nstatus_updated: 2026-12-13\nstarted: 2026-12-01\n---\n" + Body, ReadRaw(path));
    }

    [Fact]
    public void Entering_Done_Stamps_Completed()
    {
        var path = Write("---\nstatus: testing\nstatus_updated: 2026-12-10\nstarted: 2026-12-01\n---\n" + Body);

        Set(path, SpecStatus.Done);

        Assert.Equal(
            "---\nstatus: done\nstatus_updated: 2026-12-13\nstarted: 2026-12-01\ncompleted: 2026-12-13\n---\n" + Body,
            ReadRaw(path));
    }

    [Fact]
    public void Entering_OnHold_Records_Where_It_Was_And_Leaving_Removes_It()
    {
        var path = Write("---\nstatus: in-progress\nstatus_updated: 2026-12-10\nstarted: 2026-12-01\n---\n" + Body);

        Set(path, SpecStatus.OnHold);
        Assert.Equal(
            "---\nstatus: on-hold\nstatus_updated: 2026-12-13\nstarted: 2026-12-01\nheld_from: in-progress\n---\n" + Body,
            ReadRaw(path));

        Set(path, SpecStatus.Superseded);
        Assert.Equal("---\nstatus: superseded\nstatus_updated: 2026-12-13\nstarted: 2026-12-01\n---\n" + Body, ReadRaw(path));
    }

    [Fact]
    public void Repairs_An_Invalid_Value_Without_Recording_It_As_Held_From()
    {
        var path = Write("---\nstatus: Blocked\n---\n" + Body);

        Assert.Equal(EditResult.Ok, Set(path, SpecStatus.OnHold, "status: Blocked"));

        Assert.Equal("---\nstatus: on-hold\nstatus_updated: 2026-12-13\n---\n" + Body, ReadRaw(path));
    }

    [Fact]
    public void Choosing_The_Current_Value_Writes_Nothing()
    {
        var content = "---\nstatus: ready\nstatus_note: \"keep me\"\nstatus_updated: 2026-12-01\n---\n" + Body;
        var path = Write(content);

        Assert.Equal(EditResult.Ok, Set(path, SpecStatus.Ready, "status: ready"));

        Assert.Equal(content, ReadRaw(path));
    }

    // ---- file shape ------------------------------------------------------

    [Fact]
    public void Keeps_CRLF_Line_Endings_Including_On_Inserted_Lines()
    {
        var path = Write("---\r\nstatus: planning\r\n---\r\n# Spec\r\n\r\n> Spec: X\r\n");

        Set(path, SpecStatus.Ready, "status: planning");

        Assert.Equal("---\r\nstatus: ready\r\nstatus_updated: 2026-12-13\r\napproved: 2026-12-13\r\n---\r\n# Spec\r\n\r\n> Spec: X\r\n", ReadRaw(path));
    }

    [Fact]
    public void Keeps_The_Byte_Order_Mark()
    {
        var path = Write("---\nstatus: planning\n---\n# Spec\n", bom: true);

        Set(path, SpecStatus.Ready);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        Assert.Equal("---\nstatus: ready\nstatus_updated: 2026-12-13\napproved: 2026-12-13\n---\n# Spec\n",
            Encoding.UTF8.GetString(bytes[3..]));
    }

    [Fact]
    public void Leaves_The_Body_Byte_Identical_Even_Without_A_Final_Newline()
    {
        var body = "# Spec\n\n> Status: Planning   \n\n- trailing spaces stay   \n\tand tabs";
        var path = Write("---\nstatus: planning\n---\n" + body);

        Set(path, SpecStatus.Ready);

        Assert.EndsWith("\n---\n" + body, ReadRaw(path));
    }

    [Fact]
    public void Leaves_No_Temporary_File_Behind()
    {
        var path = Write("---\nstatus: planning\n---\n# Spec\n");

        Set(path, SpecStatus.Ready);

        Assert.Equal(new[] { "spec.md" }, Directory.GetFiles(_root).Select(Path.GetFileName));
    }

    // ---- refusals --------------------------------------------------------

    [Fact]
    public void Conflict_When_The_Status_Line_Changed_On_Disk()
    {
        var content = "---\nstatus: testing\n---\n# Spec\n";
        var path = Write(content);

        Assert.Equal(EditResult.Conflict, Set(path, SpecStatus.Done, "status: in-progress"));
        Assert.Equal(content, ReadRaw(path));
    }

    [Fact]
    public void Conflict_When_The_Frontmatter_Status_Is_Gone()
    {
        var content = "# Spec\n\n> Status: Planning\n";
        var path = Write(content);

        Assert.Equal(EditResult.Conflict, Set(path, SpecStatus.Done));
        Assert.Equal(content, ReadRaw(path));
    }

    [Fact]
    public void NotFound_For_A_Missing_File()
    {
        Assert.Equal(EditResult.NotFound, Set(Path.Combine(_root, "nope.md"), SpecStatus.Done));
    }

    [Fact]
    public void Unwritable_For_A_Read_Only_File()
    {
        var content = "---\nstatus: testing\n---\n# Spec\n";
        var path = Write(content);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var result = Set(path, SpecStatus.Done);

        File.SetAttributes(path, FileAttributes.Normal);
        Assert.Equal(EditResult.Unwritable, result);
        Assert.Equal(content, ReadRaw(path));
    }

    // ---- round trip ------------------------------------------------------

    [Fact]
    public void Round_Trips_Through_SpecParser()
    {
        var dir = Path.Combine(_root, "2026-12-11-round-trip");
        Directory.CreateDirectory(dir);
        var spec = Path.Combine(dir, "spec.md");
        File.WriteAllText(spec, "---\nstatus: testing\nstatus_note: \"QA left\"\n---\n# Spec\n\n> Spec: Round Trip\n");
        File.WriteAllText(Path.Combine(dir, "tasks.md"), "- [x] 1. one\n");

        Assert.Equal(EditResult.Ok, SpecEditor.SetFrontmatterStatus(spec, SpecStatus.Done, "status: testing", Today));

        var row = SpecParser.Parse(dir);
        Assert.Equal(SpecStatus.Done, row.Status);
        Assert.True(row.StatusFromFrontmatter);
        Assert.Equal(string.Empty, row.StatusRaw);
    }
}
