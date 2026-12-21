namespace SmTool;

/// <summary>
/// Where a dump command may write data decoded from the install (melee-1221 repair g2, review-1 R4; first for <c>smtool cloth-dump --out</c> and <c>--still-dir</c>): never inside the game install
/// and never inside a git checkout (any parent of the output with a <c>.git</c>, whatever the working directory). The same rule as the Musou authoring guard and <c>gfx-dump</c>'s
/// <c>SafeOutput</c>, in the core tool so a build without added content has it. Whole path segments are compared, so a sibling folder that merely starts with the same letters is outside.
/// </summary>
static class DumpOutputGuard
{
    /// <summary>
    /// Null when <paramref name="path"/> may be written; else why not. <paramref name="file"/>: the path names a file (its folder is checked), else a folder.
    /// </summary>
    public static string? Refuses(string path, string? installDir, bool file)
    {
        string full = Path.GetFullPath(path);
        string dir = file ? Path.GetDirectoryName(full) ?? full : full;
        if (installDir is { Length: > 0 } && IsInside(dir, installDir)) return $"refusing an output inside the game install ({full}): give a private folder";
        for (var d = new DirectoryInfo(dir); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git")))
                return $"refusing an output inside the git checkout at {d.FullName} ({full}): give a private folder";
        return null;
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="dir"/> or lies under it (whole segments, any case).</summary>
    static bool IsInside(string path, string dir)
    {
        static string Trim(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar;
        return Trim(path).StartsWith(Trim(dir), StringComparison.OrdinalIgnoreCase);
    }
}
