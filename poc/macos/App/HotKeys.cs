using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DoableStack.Poc;

/// <summary>System-wide shortcuts through Carbon's RegisterEventHotKey, the only public API for them.</summary>
internal static unsafe partial class HotKeys
{
    public const uint Command = 0x0100, Option = 0x0800, Control = 0x1000;
    public const uint KeyN = 0x2D, KeyS = 0x01; // places on the keyboard (kVK_ANSI_N, kVK_ANSI_S), not letters
    private const uint Signature = 0x44535043;  // 'DSPC'

    private static readonly Dictionary<uint, Action> Actions = [];
    private static bool _installed;

    /// <summary>0 when registered, else the OSStatus (-9878: another app has it).</summary>
    public static int Register(uint key, uint modifiers, Action action)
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
        return RegisterEventHotKey(key, modifiers, new HotKeyId { Signature = Signature, Id = id }, GetApplicationEventTarget(), 0, out _);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnPressed(nint next, nint theEvent, nint userData)
    {
        HotKeyId id;
        var status = GetEventParameter(theEvent, 0x2D2D2D2D /* '----' */, 0x686B6964 /* 'hkid' */, 0, (nuint)sizeof(HotKeyId), 0, &id);
        if (status != 0) return status;
        try { if (Actions.TryGetValue(id.Id, out var action)) action(); }
        catch (Exception ex) { Report.Fail($"Shortcut: {ex.Message}"); } // must not cross into native code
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
