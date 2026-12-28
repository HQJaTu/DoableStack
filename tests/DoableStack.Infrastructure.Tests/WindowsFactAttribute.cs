namespace DoableStack.Infrastructure.Tests;

/// <summary>A test of something only Windows has. Elsewhere it is reported as skipped, not as passed.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Only on Windows.";
    }
}
