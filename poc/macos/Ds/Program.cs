using DoableStack.Cli;
using DoableStack.Infrastructure.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DoableStack.Poc;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        AotJson.Use();
        AgentTools tools;
        try
        {
            var group = GroupContainer.Find();
            tools = new AgentTools(r => AgentPipe.TrySendAsync(r, GroupContainer.SocketPath(group)), new Spool(GroupContainer.SpoolFolder(group)));
        }
        catch (Exception ex) { return Tell(ToolAnswer.Refused(ex.Message)); }

        switch (args)
        {
            case ["add", _, ..]:
                var (add, error) = AddArgs.Parse(args[1..], Console.In.ReadToEnd);
                return Tell(add is null ? ToolAnswer.Refused(error!) : await tools.AddToInbox(add.Title, add.Notes, add.Link, add.Source, add.Later));
            case ["stack"]:
                return Tell(await tools.View(QueueScope.Stack));
            case ["mcp"]:
                return await Mcp(tools);
            default:
                return Tell(ToolAnswer.Refused("Usage: ds add <title> | ds stack | ds mcp"));
        }
    }

    private static int Tell(ToolAnswer answer)
    {
        (answer.Ok ? Console.Out : Console.Error).WriteLine(answer.Text);
        return answer.Ok ? 0 : 1;
    }

    private static async Task<int> Mcp(AgentTools tools)
    {
        var builder = Host.CreateApplicationBuilder([]);
        builder.Logging.ClearProviders(); // standard output is the protocol
        builder.Services.AddSingleton(tools);
        builder.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "doablestack-poc", Version = "0.0.1" })
            .WithStdioServerTransport().WithTools<DsMcpTools>();
        await builder.Build().RunAsync();
        return 0;
    }
}
