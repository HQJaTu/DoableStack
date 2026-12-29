using DoableStack.Infrastructure.Agent;
using DoableStack.Mac;

namespace DoableStack.Cli;

/// <summary>Where <c>ds</c> meets the app: the pipe, and the spool for when the app does not answer. On a Mac both are in the
/// folder that the two sandboxed programs share (SPEC-macOS §5.5).</summary>
internal sealed record AgentPlace(string Pipe, Spool Spool)
{
    /// <summary>Throws with the reason when a Mac has no such folder.</summary>
    public static AgentPlace Find()
    {
        if (OperatingSystem.IsMacOS())
        {
            var (socket, spool) = GroupContainer.Find();
            return new AgentPlace(socket, new Spool(spool));
        }
        return new AgentPlace(AgentPipe.DefaultName, new Spool(Spool.DefaultFolder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))));
    }

    public Task<AgentReply?> TrySend(AgentRequest request) => AgentPipe.TrySendAsync(request, Pipe);
}
