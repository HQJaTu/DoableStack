using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DoableStack.Poc;

/// <summary>The app group container: the one folder the sandboxed app and the sandboxed <c>ds</c> can both open
/// (SPEC-macOS §5.5). The group's name is written into both Info.plist files by Build-Poc.ps1.</summary>
public static partial class GroupContainer
{
    /// <summary>macOS allows 104 bytes for a socket path, and the last one is a terminating zero.</summary>
    public const int MaxSocketPath = 103;

    public static string SocketPath(string folder) => Path.Combine(folder, "ds.sock");
    public static string SpoolFolder(string folder) => Path.Combine(folder, "spool");

    /// <summary>The group's folder. Throws with the reason when there is none.</summary>
    public static string Find()
    {
        if (!OperatingSystem.IsMacOS()) // only for trying the pipe out on another system
            return Environment.GetEnvironmentVariable("DOABLESTACK_POC_GROUP") ?? throw new InvalidOperationException("Set DOABLESTACK_POC_GROUP.");
        var group = GroupName();
        var folder = ContainerPath(group) ?? throw new InvalidOperationException($"macOS gives no container for the app group {group}: the entitlement is missing.");
        Directory.CreateDirectory(folder);
        return folder;
    }

    // <bundle>/Contents/MacOS/<exe> -> <bundle>/Contents/Info.plist
    private static string GroupName()
    {
        var plist = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "..", "Info.plist"));
        var m = GroupKey().Match(File.ReadAllText(plist));
        return m.Success ? m.Groups[1].Value : throw new InvalidOperationException($"No DoableStackGroup in {plist}: build with Build-Poc.ps1.");
    }

    [GeneratedRegex(@"<key>DoableStackGroup</key>\s*<string>([^<]+)</string>")]
    private static partial Regex GroupKey();

    // [[NSFileManager defaultManager] containerURLForSecurityApplicationGroupIdentifier:group].path. Asking Foundation, not
    // building the path by hand, is what keeps macOS 15 and later from showing a permission prompt. Called through the
    // Objective-C runtime because ds is a plain .NET program without the macOS bindings.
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
