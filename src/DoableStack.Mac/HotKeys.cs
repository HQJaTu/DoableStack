using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DoableStack.Mac;

/// <summary>A system-wide shortcut. <paramref name="Key"/> is a place on the keyboard (kVK_…), not a letter.</summary>
internal sealed record Shortcut(string Label, uint Key, uint Modifiers)
{
    private const uint Command = 0x0100, Option = 0x0800, Control = 0x1000;

    // SPEC-macOS §5.3. Settings will be able to change them (§10.16).
    public static readonly Shortcut NewTask = new("⌃⌥⌘N", 0x2D, Control | Option | Command);
    public static readonly Shortcut ShowStack = new("⌃⌥⌘S", 0x01, Control | Option | Command);
}

/// <summary>Registers shortcuts through Carbon's RegisterEventHotKey, the only public API for them.</summary>
internal static unsafe partial class HotKeys
{
    private const uint Signature = 0x4453544B; // 'DSTK'

    private static readonly Dictionary<uint, Action> Actions = [];
    private static bool _installed;

    /// <summary>0 when registered, else the OSStatus (-9878: another app has it).</summary>
    public static int Register(Shortcut shortcut, Action action)
    {
        if (!_installed)
        {
            var pressed = new EventType { Class = 0x6B657962 /* 'keyb' */, Kind = 5 /* kEventHotKeyPressed */ };
            var status = InstallEventHandler(GetApplicationEventTarget(), &OnPressed, 1, &pressed, 0, out _);
            if (status != 0) return status;
            _installed = true;
        }
        var id = (uint)Actions.Count + 1;
        Actions[id] = action;
        return RegisterEventHotKey(shortcut.Key, shortcut.Modifiers, new HotKeyId { Signature = Signature, Id = id }, GetApplicationEventTarget(), 0, out _);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnPressed(nint next, nint theEvent, nint userData)
    {
        HotKeyId id;
        var status = GetEventParameter(theEvent, 0x2D2D2D2D /* '----' */, 0x686B6964 /* 'hkid' */, 0, (nuint)sizeof(HotKeyId), 0, &id);
        if (status != 0) return status;
        // Run from the event loop, not from here: an exception must not cross into native code.
        if (Actions.TryGetValue(id.Id, out var action)) AppKit.NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct EventType { public uint Class, Kind; }
    [StructLayout(LayoutKind.Sequential)] private struct HotKeyId { public uint Signature, Id; }

    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    [LibraryImport(Carbon)] private static partial nint GetApplicationEventTarget();
    [LibraryImport(Carbon)] private static partial int InstallEventHandler(nint target, delegate* unmanaged[Cdecl]<nint, nint, nint, int> handler,
        nuint count, EventType* types, nint userData, out nint handlerRef);
    [LibraryImport(Carbon)] private static partial int RegisterEventHotKey(uint key, uint modifiers, HotKeyId id, nint target, uint options, out nint hotKeyRef);
    [LibraryImport(Carbon)] private static partial int GetEventParameter(nint theEvent, uint name, uint type, nint actualType, nuint size, nint actualSize, void* data);
}
