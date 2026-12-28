using System.Runtime.InteropServices;
using CoreFoundation;
using Foundation;

namespace DoableStack.Mac;

/// <summary>This Mac's name in the shared folder: made once and kept in the app's container (SPEC-macOS §5.1). Two Macs must
/// never share a name, because each writes the op file in its own device folder.</summary>
internal static class DeviceName
{
    private const string Key = "deviceName";

    public static string Get()
    {
        var defaults = NSUserDefaults.StandardUserDefaults;
        if (defaults.StringForKey(Key) is { Length: > 0 } saved) return saved;

        // Not Environment.MachineName: without a fixed host name, macOS takes that one from the network ("dhcp15"), so it
        // can change, and can later belong to another Mac. The random part keeps two Macs with the same name apart.
        var local = CFString.FromHandle(SCDynamicStoreCopyLocalHostName(IntPtr.Zero), releaseHandle: true);
        var name = $"{(string.IsNullOrEmpty(local) ? "Mac" : local)}-{Guid.NewGuid().ToString("N")[..6]}";
        defaults.SetString(name, Key);
        return name;
    }

    [DllImport("/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration")]
    private static extern IntPtr SCDynamicStoreCopyLocalHostName(IntPtr store);
}
