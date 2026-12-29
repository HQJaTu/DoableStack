using AppKit;
using DoableStack.Infrastructure;
using Foundation;

namespace DoableStack.Mac;

/// <summary>Light, dark, or as macOS is. Kept on this Mac, like every setting (SPEC-macOS §5.1).</summary>
internal static class ThemeSetting
{
    private const string Key = "theme";

    public static ThemeChoice Choice
    {
        get => Themes.Parse(NSUserDefaults.StandardUserDefaults.StringForKey(Key));
        set
        {
            NSUserDefaults.StandardUserDefaults.SetString(Themes.ToText(value), Key);
            Apply();
        }
    }

    public static void Apply() => NSApplication.SharedApplication.Appearance = Choice switch
    {
        ThemeChoice.Light => NSAppearance.GetAppearance(NSAppearance.NameAqua),
        ThemeChoice.Dark => NSAppearance.GetAppearance(NSAppearance.NameDarkAqua),
        _ => null, // follow macOS
    };
}
