using DoableStack.Core;
using DoableStack.Infrastructure;
using DoableStack.Infrastructure.Agent;
using DoableStack.Poc;

// Two devices on one temporary folder, a compaction, the spool and the pipe: every kind of JSON the app writes and reads.
var root = Directory.CreateTempSubdirectory("doablestack-aot-").FullName;
int failures = 0;
AotJson.Use();
Console.WriteLine(AotJson.IsNativeAot ? "Runtime: Native AOT" : "Runtime: CoreCLR");
try
{
    var place = new StorageLocation(Path.Combine(root, "stack"), StorageKind.Custom, "check");
    var (a, b) = (new WorkStack(), new WorkStack());
    using (var sa = QueueStorage.Open(a, place, "A", watch: false))
    using (var sb = QueueStorage.Open(b, place, "B", watch: false))
    {
        var one = a.Capture("One", "source", "https://example.com/", "notes");
        var two = a.Capture("Two");
        a.NowSolo(one.Id); a.Wait(two.Id, "Matti"); a.Edit(one.Id, "One, edited"); a.Undo();
        sb.SyncNow();
        Check("device B reads device A's changes", b.Now.Count == 1 && b.Now[0].Title == "One" && b.Waiting.Count == 1 && b.Waiting[0].WaitingOn == "Matti");
        b.Capture("From B"); sa.SyncNow();
        Check("device A reads device B's change", a.Inbox.Count == 1);
        var compacted = await sa.CompactAsync(onlyIfDue: false);
        Check($"compaction: {compacted.Summary}", compacted.Ran && !compacted.Failed);
    }
    var c = new WorkStack();
    using (QueueStorage.Open(c, place, "C", watch: false))
        Check("a new device reads the snapshot", c.Now.Count == 1 && c.Inbox.Count == 1 && c.Waiting.Count == 1);

    var spool = new Spool(Path.Combine(root, "spool"));
    spool.Write(new AddRequest("Spooled", "notes"));
    Check("the spool", spool.Drain(r => r.Title == "Spooled") == 1);

    var socket = Path.Combine(root, "ds.sock");
    using (new AgentPipeServer(r => AgentActions.Handle(c, r), socket))
    {
        var reply = await AgentPipe.TrySendAsync(AgentRequest.ForView(QueueScope.Stack), socket, 3000);
        Check("ds over the socket", reply is { Ok: true } && reply.Text!.Contains("One"));
    }
}
catch (Exception ex) { failures++; Console.WriteLine($"FAIL {ex}"); }
finally { Directory.Delete(root, recursive: true); }
Console.WriteLine(failures == 0 ? "All passed" : $"{failures} failed");
return failures;

void Check(string what, bool ok) { if (!ok) failures++; Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {what}"); }
