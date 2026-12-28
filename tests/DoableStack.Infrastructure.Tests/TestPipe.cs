namespace DoableStack.Infrastructure.Tests;

internal static class TestPipe
{
    /// <summary>A pipe name of its own for each test. Short, because on a Mac the pipe is a socket in the temporary folder,
    /// and macOS allows about 104 bytes for the whole path.</summary>
    public static string NewName() => "ds-test-" + Guid.NewGuid().ToString("N")[..12];
}
