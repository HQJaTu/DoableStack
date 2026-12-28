using AppKit;

namespace DoableStack.Mac;

internal static class Program
{
    private static void Main()
    {
        NSApplication.Init();
        var app = NSApplication.SharedApplication;
        app.ActivationPolicy = NSApplicationActivationPolicy.Accessory; // in the menu bar only, no Dock icon
        app.Delegate = new AppDelegate();
        app.Run();
    }
}
