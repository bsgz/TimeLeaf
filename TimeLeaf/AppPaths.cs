using System;
using System.Collections.Generic;
using System.IO;

namespace TimeLeaf;

internal static class AppPaths
{
#if PORTABLE
    public const bool Portable = true;
#else
    public const bool Portable = false;
#endif
    public static string HomeDir => Portable
        ? Path.Combine(AppContext.BaseDirectory, "Data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimeLeaf");
    public static string AlternateDir => Portable
        ? Path.Combine(AppContext.BaseDirectory, "Data-Backup")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "TimeLeafData");
    public static IEnumerable<string> UsageRoots => new[] { HomeDir, AlternateDir };

    public static void For(bool portable, string baseDir, string localAppData, string profile, out string home, out string alternate)
    {
        home = portable ? Path.Combine(baseDir, "Data") : Path.Combine(localAppData, "TimeLeaf");
        alternate = portable ? Path.Combine(baseDir, "Data-Backup") : Path.Combine(profile, "TimeLeafData");
    }
}
