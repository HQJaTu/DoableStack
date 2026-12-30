using System.Reflection;

namespace DoableStack.App;

/// <summary>Which DoableStack is running, for people: "DoableStack 0.2.9", or the commit when it was not built as a release.</summary>
internal static class AppVersion
{
    private const string Development = "0.0.0-dev"; // in DoableStack.App.csproj; the release builds pass their own

    public static string Text { get; } = Describe();

    // "0.2.9+<commit>": the SDK adds the commit.
    private static string Describe()
    {
        var parts = (typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+');
        if (parts[0] != Development) return $"DoableStack {parts[0]}";
        return parts.Length > 1 ? $"DoableStack development build ({parts[1][..Math.Min(7, parts[1].Length)]})" : "DoableStack development build";
    }
}
