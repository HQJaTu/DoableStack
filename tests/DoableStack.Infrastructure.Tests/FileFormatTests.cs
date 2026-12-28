using System.Text;
using DoableStack.Core;
using DoableStack.Infrastructure.Agent;

namespace DoableStack.Infrastructure.Tests;

/// <summary>The exact text of every file that devices share or that outlives an update. Other devices, and older versions of
/// the app, read these files: a change here is a change of format, not a detail.</summary>
public class FileFormatTests
{
    private static readonly Guid Id1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Id2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime At = new(2026, 12, 28, 9, 30, 15, 120, DateTimeKind.Utc);

    private static string OnlyFile(string folder, string pattern) => File.ReadAllText(Assert.Single(Directory.GetFiles(folder, pattern)));

    [Fact]
    public void An_op_with_few_fields_leaves_the_others_out()
    {
        using var t = new TempDir();
        var log = new FileOpLog(t.Path, "PC");

        log.Append(new LogEntry(1, "h1", new Op(OpTypes.Capture, At, Id1, "Työ <b> & \"x\"", Num: 7)));

        Assert.Equal("""{"seq":1,"hlc":"h1","op":{"type":"Capture","at":"2026-12-28T09:30:15.12Z","id":"11111111-1111-1111-1111-111111111111","title":"Ty\u00F6 \u003Cb\u003E \u0026 \u0022x\u0022","num":7}}""" + "\n",
            OnlyFile(log.DeviceDirectory, "ops-2026-12.jsonl"));
    }

    [Fact]
    public void An_op_with_every_field()
    {
        using var t = new TempDir();
        var log = new FileOpLog(t.Path, "PC");
        var entry = new RestoreEntry(Id1, true, WorkState.Waiting, "Matti", At, At, [Id2], Id2, 1, true, "T", "https://e.com/", "n");

        log.Append(new LogEntry(2, "h2", new Op(OpTypes.Restore, At, Id1, "T", "N", "S", "https://e.com/", "W", 3, -1, Id2, [entry], true, 8, "Claude Code", false)));

        Assert.Equal("""{"seq":2,"hlc":"h2","op":{"type":"Restore","at":"2026-12-28T09:30:15.12Z","id":"11111111-1111-1111-1111-111111111111","title":"T","notes":"N","sourceText":"S","sourceLink":"https://e.com/","waitingOn":"W","index":3,"direction":-1,"anchorId":"22222222-2222-2222-2222-222222222222","entries":[{"id":"11111111-1111-1111-1111-111111111111","deleted":true,"state":"Waiting","waitingOn":"Matti","completedUtc":"2026-12-28T09:30:15.12Z","waitingSinceUtc":"2026-12-28T09:30:15.12Z","mates":["22222222-2222-2222-2222-222222222222"],"beforeId":"22222222-2222-2222-2222-222222222222","indexInLevel":1,"textOnly":true,"title":"T","sourceLink":"https://e.com/","unappendNotes":"n"}],"low":true,"num":8,"by":"Claude Code","instructed":false}}""" + "\n",
            OnlyFile(log.DeviceDirectory, "ops-2026-12.jsonl"));
    }

    [Fact]
    public void Every_field_of_an_op_is_read_back()
    {
        using var t = new TempDir();
        var log = new FileOpLog(t.Path, "PC");
        var entry = new RestoreEntry(Id1, true, WorkState.Waiting, "Matti", At, At, [Id2], Id2, 1, true, "T", "https://e.com/", "n");
        var op = new Op(OpTypes.Restore, At, Id1, "T", "N", "S", "https://e.com/", "W", 3, -1, Id2, [entry], true, 8, "Claude Code", false);
        log.Append(new LogEntry(2, "h2", op));

        var read = Assert.Single(new DevicesReader(t.Path).ReadAll().Entries).Op;

        // Records compare lists by reference, so the lists are compared on their own.
        var readEntry = Assert.Single(read.Entries!);
        Assert.Equal([Id2], readEntry.Mates!);
        Assert.Equal(entry with { Mates = null }, readEntry with { Mates = null });
        Assert.Equal(op with { Entries = null }, read with { Entries = null });
    }

    [Theory]
    [InlineData("""{"seq":1,"op":{"type":"Capture","at":"2026-12-28T09:30:15Z","title":"no clock"}}""", "no clock")]
    [InlineData("""{"seq":1,"hlc":null,"new":{"a":[1]},"op":{"type":"Capture","at":"2026-12-28T09:30:15Z","title":"from a newer version","later":5}}""", "from a newer version")]
    public void Lines_of_older_and_newer_versions_are_read(string line, string title)
    {
        using var t = new TempDir();
        var dir = Path.Combine(t.Path, "devices", "PC");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "ops-2026-12.jsonl"), line + "\n");

        var (entries, skipped) = new DevicesReader(t.Path).ReadAll();

        Assert.Empty(skipped);
        Assert.Equal(title, Assert.Single(entries).Op.Title);
    }

    [Fact]
    public void The_device_file()
    {
        using var t = new TempDir();
        var log = new FileOpLog(t.Path, "PC");

        log.Initialize();

        Assert.Matches("""^\{"formatVersion":3,"name":"PC","createdUtc":"\d{4}-\d\d-\d\dT[\d:.]+Z"\}$""", OnlyFile(log.DeviceDirectory, "device.json"));
    }

    [Fact]
    public void The_snapshot()
    {
        using var t = new TempDir();
        var full = Item(Id1, WorkState.Waiting);
        var plain = new WorkItem { Id = Id2, Title = "Plain", CreatedUtc = At };

        const string text = """{"formatVersion":1,"device":"PC","writtenUtc":"2026-12-28T09:30:15.12Z","clock":"h9","covered":{"PC":5,"Mac-1":2},"state":{"inbox":[{"id":"22222222-2222-2222-2222-222222222222","title":"Plain","number":0,"notes":"","state":"Inbox","lowPriority":false,"createdUtc":"2026-12-28T09:30:15.12Z"}],"levels":[[{"id":"22222222-2222-2222-2222-222222222222","title":"Plain","number":0,"notes":"","state":"Inbox","lowPriority":false,"createdUtc":"2026-12-28T09:30:15.12Z"}]],"waiting":[{"id":"11111111-1111-1111-1111-111111111111","title":"Full","number":7,"notes":"N","state":"Waiting","sourceText":"S","sourceLink":"https://e.com/","lowPriority":true,"waitingOn":"Matti","waitingSinceUtc":"2026-12-28T09:30:15.12Z","createdUtc":"2026-12-28T09:30:15.12Z","completedUtc":"2026-12-28T09:30:15.12Z"}],"history":[],"lastNumber":12}}""";

        SnapshotFile.Write(t.Path, new Snapshot(1, "PC", At, "h9", new() { ["PC"] = 5, ["Mac-1"] = 2 },
            new StackState([plain], [[plain]], [full], [], 12)));

        Assert.Equal(text, OnlyFile(t.Path, "snapshot.json"));
        var read = SnapshotFile.Read(t.Path)!;
        Assert.Equal(5, read.CoveredSeq("pc"));
        Assert.Equal(WorkState.Waiting, Assert.Single(read.State.Waiting).State);
        Assert.Equal("Plain", Assert.Single(Assert.Single(read.State.Levels)).Title);
        SnapshotFile.Write(t.Path, read);
        Assert.Equal(text, OnlyFile(t.Path, "snapshot.json"));
    }

    [Fact]
    public void The_archive()
    {
        using var t = new TempDir();

        ArchiveFile.Append(t.Path, [Item(Id1, WorkState.Done)]);

        Assert.Equal("""{"id":"11111111-1111-1111-1111-111111111111","number":7,"title":"Full","state":"Done","sourceText":"S","sourceLink":"https://e.com/","createdUtc":"2026-12-28T09:30:15.12Z","completedUtc":"2026-12-28T09:30:15.12Z"}""" + "\n", OnlyFile(Path.Combine(t.Path, "archive"), "done-2026.jsonl"));
        Assert.Equal(WorkState.Done, Assert.Single(ArchiveFile.ReadAll(t.Path)).State);
    }

    [Fact]
    public void A_spooled_task()
    {
        using var t = new TempDir();

        new Spool(t.Path).Write(new AddRequest("Työ", Source: "S", Later: true));

        Assert.Equal("""{"title":"Ty\u00F6","source":"S","later":true}""", OnlyFile(t.Path, "*.json"));
    }

    [Fact]
    public void The_settings_file_keeps_its_names_and_its_empty_values()
    {
        using var t = new TempDir();
        var store = new SettingsStore(t.Path);

        store.Save(new AppSettings { StorageDirectory = "/data" });

        Assert.Equal("""{"StorageDirectory": "/data","Theme": null}""",
            string.Concat(OnlyFile(t.Path, "settings.json").Split('\n', '\r').Select(l => l.Trim())));
        Assert.Equal("/data", store.Load().StorageDirectory);
    }

    private static WorkItem Item(Guid id, WorkState state) => new()
    {
        Id = id, Title = "Full", Number = 7, Notes = "N", State = state, SourceText = "S", SourceLink = "https://e.com/",
        LowPriority = true, WaitingOn = "Matti", WaitingSinceUtc = At, CreatedUtc = At, CompletedUtc = At,
    };
}
