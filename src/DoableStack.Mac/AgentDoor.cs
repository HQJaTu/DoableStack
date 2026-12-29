using AppKit;
using DoableStack.Core;
using DoableStack.Infrastructure.Agent;

namespace DoableStack.Mac;

/// <summary>Claude Code's door (SPEC §7.4, SPEC-macOS §5.5): takes the requests of <c>ds</c>, and the tasks it left in the spool.
/// Open only while a stack is open. Otherwise <c>ds add</c> would put the task in a stack that is not saved anywhere; with the
/// door shut it leaves the task in the spool, as it does when the app is not running.</summary>
internal sealed class AgentDoor(WorkStack stack, StackFolder folder) : IDisposable
{
    private AgentPipeServer? _server;

    /// <summary>Something the user must hear about.</summary>
    public event Action<string>? Problem;

    /// <summary>Opens or shuts the door after a change of the folder's state.</summary>
    public void Follow()
    {
        if (folder.State != FolderState.Open) { Dispose(); return; }
        if (_server is not null) return;
        try
        {
            var (socket, spool) = GroupContainer.Find();
            new Spool(spool).Drain(r => AgentActions.Handle(stack, AgentRequest.ForAdd(r)).Ok);
            _server = new AgentPipeServer(OnRequest, socket);
        }
        catch (Exception ex) // the stack itself works without ds
        {
            Problem?.Invoke($"Claude Code cannot reach DoableStack: {ex.Message}");
        }
    }

    private AgentReply OnRequest(AgentRequest request)
    {
        AgentReply reply = new(false, "No answer.");
        // The folder can be closed while the request waits for its turn.
        NSApplication.SharedApplication.InvokeOnMainThread(() => reply = folder.State == FolderState.Open
            ? AgentActions.Handle(stack, request)
            : new AgentReply(false, "No stack is open in DoableStack."));
        return reply;
    }

    public void Dispose()
    {
        _server?.Dispose();
        _server = null;
    }
}
