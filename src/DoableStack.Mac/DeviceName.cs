using System.Runtime.InteropServices;
using CoreFoundation;
using DoableStack.Infrastructure;
using Foundation;

namespace DoableStack.Mac;

/// <summary>This Mac's name in the shared folder: made once and kept in the app's container (SPEC-macOS §5.1). Two Macs must
/// never share a name, because each writes the op file in its own device folder. So the name is kept with the hardware it was
/// made on, and a Mac set up from another one's backup makes its own.</summary>
internal static class DeviceName
{
    private const string NameKey = "deviceName", HardwareKey = "deviceHardware";

    public static string Get()
    {
        var defaults = NSUserDefaults.StandardUserDefaults;
        var saved = defaults.StringForKey(NameKey);
        var device = DeviceIdentity.Resolve(saved, defaults.StringForKey(HardwareKey), HardwareId(), New);
        if (device.Name != saved) defaults.SetString(device.Name, NameKey);
        if (device.Hardware is { } hardware) defaults.SetString(hardware, HardwareKey);
        return device.Name;
    }

    // Not Environment.MachineName: without a fixed host name, macOS takes that one from the network ("dhcp15"), so it
    // can change, and can later belong to another Mac. The random part keeps two Macs with the same name apart.
    private static string New()
    {
        var local = CFString.FromHandle(SCDynamicStoreCopyLocalHostName(IntPtr.Zero), releaseHandle: true);
        return $"{(string.IsNullOrEmpty(local) ? "Mac" : local)}-{Guid.NewGuid().ToString("N")[..6]}";
    }

    // The "Hardware UUID" of System Information. Null when macOS does not tell.
    private static string? HardwareId()
    {
        var mac = IOServiceGetMatchingService(0, IOServiceMatching("IOPlatformExpertDevice")); // consumes the dictionary
        if (mac == 0) return null;
        using var key = new CFString("IOPlatformUUID");
        var id = CFString.FromHandle(IORegistryEntryCreateCFProperty(mac, key.Handle, IntPtr.Zero, 0), releaseHandle: true);
        _ = IOObjectRelease(mac);
        return string.IsNullOrEmpty(id) ? null : id;
    }

    [DllImport("/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration")]
    private static extern IntPtr SCDynamicStoreCopyLocalHostName(IntPtr store);

    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    [DllImport(IOKit)] private static extern IntPtr IOServiceMatching([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(IOKit)] private static extern uint IOServiceGetMatchingService(uint mainPort, IntPtr matching);
    [DllImport(IOKit)] private static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr allocator, uint options);
    [DllImport(IOKit)] private static extern int IOObjectRelease(uint entry);
}
