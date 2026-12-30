namespace DoableStack.Infrastructure;

/// <summary>A device's name in the shared folder, with the hardware it was made on. A computer set up from another one's backup
/// starts with that one's settings, and two devices with one name would write the same op file (SPEC-macOS §5.1).</summary>
/// <param name="Hardware">Null when the computer does not tell. Stays on the computer, never in the shared folder.</param>
public sealed record DeviceIdentity(string Name, string? Hardware)
{
    /// <param name="name">The remembered name, if any.</param>
    /// <param name="hardware">The hardware it was made on; null in settings from before it was remembered.</param>
    /// <param name="thisHardware">The hardware the app runs on now.</param>
    public static DeviceIdentity Resolve(string? name, string? hardware, string? thisHardware, Func<string> newName)
    {
        if (string.IsNullOrEmpty(name)) return new(newName(), thisHardware);
        if (thisHardware is null) return new(name, hardware);
        return hardware is null || hardware == thisHardware ? new(name, thisHardware) : new(newName(), thisHardware);
    }
}
