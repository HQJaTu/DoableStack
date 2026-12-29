using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

namespace DoableStack.Mac;

/// <summary>The app group container: the one folder that the sandboxed app and the sandboxed <c>ds</c> can both open
/// (SPEC-macOS §5.5). Compiled into both. Build-Mac.ps1 writes the group's name into the Info.plist of each.</summary>
[SupportedOSPlatform("macos")]
internal static partial class GroupContainer
{
    // macOS allows 104 bytes for a socket's path, and the last one is a terminating zero.
    private const int MaxSocketPath = 103;

    /// <summary>The socket and the spool folder. Throws with the reason when there is no container.</summary>
    public static (string Socket, string Spool) Find()
    {
        var group = GroupName();
        var folder = ContainerPath(group) ?? throw new InvalidOperationException($"macOS gives no folder for the app group {group}.");
        Directory.CreateDirectory(folder);
        var socket = Path.Combine(folder, "ds.sock");
        if (Encoding.UTF8.GetByteCount(socket) > MaxSocketPath) throw new InvalidOperationException($"This path is too long for macOS: {socket}");
        return (socket, Path.Combine(folder, "spool"));
    }

    // <bundle>/Contents/MacOS/<program> -> <bundle>/Contents/Info.plist
    private static string GroupName()
    {
        var plist = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "..", "Info.plist"));
        var m = File.Exists(plist) ? GroupKey().Match(File.ReadAllText(plist)) : Match.Empty;
        return m.Success ? m.Groups[1].Value : throw new InvalidOperationException("This program works only inside DoableStack.app, built with Build-Mac.ps1.");
    }

    [GeneratedRegex(@"<key>DoableStackGroup</key>\s*<string>([^<]+)</string>")]
    private static partial Regex GroupKey();

    // [[NSFileManager defaultManager] containerURLForSecurityApplicationGroupIdentifier:group].path. Asking Foundation, instead of
    // building the path by hand, keeps macOS 15 and later from showing a permission prompt. Called through the Objective-C
    // runtime because ds is a plain .NET program without the macOS bindings.
    private static string? ContainerPath(string group)
    {
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        var name = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), group);
        var manager = Send(objc_getClass("NSFileManager"), sel_registerName("defaultManager"));
        var url = Send(manager, sel_registerName("containerURLForSecurityApplicationGroupIdentifier:"), name);
        if (url == 0) return null;
        var path = Send(url, sel_registerName("path"));
        return Marshal.PtrToStringUTF8(Send(path, sel_registerName("UTF8String")));
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint self, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint self, nint selector, nint argument);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)] private static partial nint Send(nint self, nint selector, string argument);
}
