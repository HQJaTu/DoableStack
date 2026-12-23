using System.Text.Json.Serialization;
using DoableStack.Core;
using DoableStack.Infrastructure;
using DoableStack.Infrastructure.Agent;

namespace DoableStack.Poc;

/// <summary>Generated JSON code for the shared types. Native AOT cannot build the reflection-based converters at run time, so
/// without this the storage fails when it opens. If the port goes ahead, this belongs in DoableStack.Infrastructure.</summary>
internal static class AotJson
{
    /// <summary>Compiled programs have no assembly files. Do not ask RuntimeFeature.IsDynamicCodeSupported: PublishAot in
    /// the project turns that off for ordinary runs too.</summary>
    public static bool IsNativeAot => typeof(object).Assembly.Location.Length == 0;

    /// <summary>Call before the first JSON use, while the options can still be changed.</summary>
    public static void Use()
    {
        LogJson.Options.Converters.Clear();
        LogJson.Options.Converters.Add(new JsonStringEnumConverter<WorkState>());
        LogJson.Options.TypeInfoResolver = LogTypes.Default;
        AddRequest.Json.TypeInfoResolver = AgentTypes.Default;
    }
}

[JsonSerializable(typeof(LogEntry))]
[JsonSerializable(typeof(Snapshot))]
[JsonSerializable(typeof(DeviceInfo))]
[JsonSerializable(typeof(ArchiveLine))]
[JsonSerializable(typeof(WorkItem))]
internal sealed partial class LogTypes : JsonSerializerContext;

[JsonSerializable(typeof(AgentRequest))]
[JsonSerializable(typeof(AgentReply))]
[JsonSerializable(typeof(AddRequest))]
internal sealed partial class AgentTypes : JsonSerializerContext;
