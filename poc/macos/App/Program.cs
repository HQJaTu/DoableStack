using AppKit;

namespace DoableStack.Poc;

internal static class Program
{
    private static void Main()
    {
        // Written before AppKit is touched: the ordinary .NET runtime is reported to abort right there in the sandbox.
        AotJson.Use();
        var runtime = AotJson.IsNativeAot ? "Native AOT" : "CoreCLR";
        var sandbox = Environment.GetEnvironmentVariable("APP_SANDBOX_CONTAINER_ID");
        Report.Info($"DoableStack PoC, {runtime}, .NET {Environment.Version}, macOS {Environment.OSVersion.Version}");
        if (sandbox is null) Report.Fail("Not sandboxed: every other result is worthless"); else Report.Ok($"Sandboxed as {sandbox}");

        NSApplication.Init();
        var app = NSApplication.SharedApplication;
        app.ActivationPolicy = NSApplicationActivationPolicy.Accessory;
        Report.Ok("AppKit started");
        app.Delegate = new AppDelegate();
        app.Run();
    }
}
