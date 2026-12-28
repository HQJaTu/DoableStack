using System.Runtime.InteropServices;
using CoreFoundation;
using Foundation;

namespace DoableStack.Poc;

/// <summary>This Mac's name in the shared folder: made once and kept in the app's container. Two Macs must never share a
/// name, because each writes the op file in its own device folder (SPEC §6.5).</summary>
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
        if (string.IsNullOrEmpty(local)) Report.Fail("Local host name: not available, using \"Mac\"");
        var name = $"{(string.IsNullOrEmpty(local) ? "Mac" : local)}-{Guid.NewGuid().ToString("N")[..6]}";
        defaults.SetString(name, Key);
        Report.Info($"Device name made: {name}");
        return name;
    }

    [DllImport("/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration")]
    private static extern IntPtr SCDynamicStoreCopyLocalHostName(IntPtr store);
}
