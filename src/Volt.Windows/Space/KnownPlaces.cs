namespace Volt.Windows.Space;

/// <summary>
/// Large folders everybody finds on the map and nobody dares to touch, or worse, deletes. "WinSxS", "Installer" and others look
/// like rubbish and are not; some do have a proper way to become smaller. The key is the end of "space.about.&lt;key&gt;".
/// </summary>
public static class KnownPlaces
{
    /// <summary>What a file or folder belongs to, also when it lies deep inside; "" when Volt does not know it.</summary>
    public static string Of(string path) => Of(path, Path.GetPathRoot(Environment.SystemDirectory)!);

    internal static string Of(string path, string systemDrive)
    {
        if (Path.GetPathRoot(path) is not { Length: 3 } root) return "";
        var parts = path[root.Length..].ToUpperInvariant().Split('\\', StringSplitOptions.RemoveEmptyEntries);
        string At(int i) => i < parts.Length ? parts[i] : "";
        switch (At(0))
        {
            case "$RECYCLE.BIN": return "recycle";
            case "SYSTEM VOLUME INFORMATION": return "restore";
        }
        // Folders of these names on another drive may be anything.
        if (!root.Equals(systemDrive, StringComparison.OrdinalIgnoreCase)) return "";
        return At(0) switch
        {
            "WINDOWS" => At(1) switch
            {
                "WINSXS" => "winsxs",
                "INSTALLER" => "installer",
                "SOFTWAREDISTRIBUTION" => "updates",
                "SYSTEM32" when At(2) == "DRIVERSTORE" => "drivers",
                _ => "windows",
            },
            "WINDOWS.OLD" => "oldwindows",
            "$WINDOWS.~BT" or "$WINDOWS.~WS" => "setup",
            "PAGEFILE.SYS" or "SWAPFILE.SYS" => "pagefile",
            "HIBERFIL.SYS" => "hibernation",
            "PROGRAM FILES" or "PROGRAM FILES (X86)" => "programs",
            "PROGRAMDATA" when At(1) == "PACKAGE CACHE" => "installer",
            "USERS" when At(2) == "APPDATA" => "appdata",
            _ => "",
        };
    }
}
