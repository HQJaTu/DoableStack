using System.Text.Json;
using System.Text.Json.Serialization;
using DoableStack.Core;
using DoableStack.Infrastructure.Agent;

namespace DoableStack.Infrastructure;

// JSON code generated at build time. The Mac app is compiled to native code, where JSON by reflection fails at run time
// (SPEC-macOS §2.2). The settings here are the file formats: FileFormatTests has the exact text of each.

/// <summary>The files in the shared folder: ops, <c>device.json</c>, the snapshot and the archive. States are written by
/// name ("Inbox", "Stack"), readable in the files.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(LogEntry))]
[JsonSerializable(typeof(DeviceInfo))]
[JsonSerializable(typeof(Snapshot))]
[JsonSerializable(typeof(ArchiveLine))]
internal sealed partial class LogTypes : JsonSerializerContext;

/// <summary>What <c>ds</c> and the app say to each other, on the pipe and in the spool.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AgentRequest))]
[JsonSerializable(typeof(AgentReply))]
[JsonSerializable(typeof(AddRequest))]
internal sealed partial class AgentTypes : JsonSerializerContext;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsTypes : JsonSerializerContext;
