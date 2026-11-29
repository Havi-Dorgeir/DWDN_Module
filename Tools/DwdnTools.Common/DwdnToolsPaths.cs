#nullable enable
using System;
using System.IO;

namespace DwdnTools.Common;

/// <summary>
/// Single source of truth for build-related paths shared by all DWDN dev tools
/// (MechanicsTester, ModValidator, WeaponCalibrator, DuchyLoadoutStudio).
/// Pure functions: the start folder and environment values are passed as arguments,
/// so resolution is deterministic and unit-testable without touching process state.
/// </summary>
public static class DwdnToolsPaths
{
    /// <summary>Author's local scratch hub; when absent tools write under gitignored Tools/&lt;tool&gt;/output.</summary>
    public const string BanAiRoot = @"d:\banAImod";

    /// <summary>
    /// Module root = the nearest ancestor of <paramref name="startDir"/> containing SubModule.xml.
    /// The folder name is not checked: the clone may live anywhere and be named anything.
    /// </summary>
    /// <returns>The module root, or <c>null</c> when no ancestor contains SubModule.xml.</returns>
    public static string? FindModRoot(string startDir)
    {
        for (var dir = new DirectoryInfo(startDir); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SubModule.xml")))
                return dir.FullName;
        }
        return null;
    }

    /// <summary>
    /// Game folder: <paramref name="bannerlordDirEnv"/> (BANNERLORD_DIR) first, then the
    /// &lt;game&gt;\Modules\&lt;module&gt; layout derived from the mod root, then
    /// steamapps\common\Mount &amp; Blade II Bannerlord above the mod root.
    /// </summary>
    /// <returns>The game folder, or <c>null</c> when it cannot be located.</returns>
    public static string? FindBannerlordDir(string? modRoot, string? bannerlordDirEnv = null)
    {
        if (!string.IsNullOrWhiteSpace(bannerlordDirEnv) &&
            Directory.Exists(Path.Combine(bannerlordDirEnv, "bin", "Win64_Shipping_Client")))
            return bannerlordDirEnv;

        if (string.IsNullOrEmpty(modRoot)) return null;

        var modulesDir = Directory.GetParent(modRoot);
        var gameDir = modulesDir?.Parent;
        if (modulesDir != null && gameDir != null &&
            modulesDir.Name.Equals("Modules", StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(Path.Combine(gameDir.FullName, "bin", "Win64_Shipping_Client")))
            return gameDir.FullName;

        for (var dir = new DirectoryInfo(modRoot); dir != null; dir = dir.Parent)
        {
            if (!dir.Name.Equals("common", StringComparison.OrdinalIgnoreCase)) continue;
            string candidate = Path.Combine(dir.FullName, "Mount & Blade II Bannerlord");
            if (Directory.Exists(Path.Combine(candidate, "bin", "Win64_Shipping_Client")))
                return candidate;
        }
        return null;
    }

    /// <summary>
    /// Dedicated server bin: <paramref name="serverDirEnv"/> (BANNERLORD_SERVER_DIR) first,
    /// otherwise &lt;steamapps\common&gt;\Mount &amp; Blade II Dedicated Server next to the game folder.
    /// </summary>
    /// <returns>The server bin folder, or <c>null</c> when no dedicated server is installed.</returns>
    public static string? FindServerBinDir(string? bannerlordDir, string? serverDirEnv = null)
    {
        if (!string.IsNullOrWhiteSpace(serverDirEnv))
        {
            string inEnv = Path.Combine(serverDirEnv, "bin", "Win64_Shipping_Server");
            return Directory.Exists(inEnv) ? inEnv : serverDirEnv;
        }
        if (string.IsNullOrEmpty(bannerlordDir)) return null;

        string? commonDir = Directory.GetParent(bannerlordDir)?.FullName;
        if (string.IsNullOrEmpty(commonDir)) return null;
        string serverBin = Path.Combine(commonDir, "Mount & Blade II Dedicated Server", "bin", "Win64_Shipping_Server");
        return Directory.Exists(serverBin) ? serverBin : null;
    }

    /// <summary>
    /// TaleWorlds Native module folder: the Modules folder of the mod root when the module sits
    /// in a game installation, otherwise &lt;BANNERLORD_DIR&gt;\Modules\Native.
    /// </summary>
    /// <returns>The Native folder, or <c>null</c> when it cannot be located.</returns>
    public static string? FindNativeRoot(string? modRoot, string? bannerlordDirEnv = null)
    {
        var modulesDir = string.IsNullOrEmpty(modRoot) ? null : Directory.GetParent(modRoot);
        if (modulesDir != null && modulesDir.Name.Equals("Modules", StringComparison.OrdinalIgnoreCase))
        {
            string candidate = Path.Combine(modulesDir.FullName, "Native");
            if (Directory.Exists(candidate)) return candidate;
        }
        if (!string.IsNullOrWhiteSpace(bannerlordDirEnv))
        {
            string candidate = Path.Combine(bannerlordDirEnv, "Modules", "Native");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// Tool output directory: the banAImod scratch hub when it exists, otherwise the gitignored
    /// Tools/&lt;toolName&gt;/output inside the module root, otherwise %TEMP%.
    /// </summary>
    public static string ResolveToolOutputDir(string? modRoot, string toolName)
    {
        if (Directory.Exists(BanAiRoot))
            return Path.Combine(BanAiRoot, toolName, "output");
        if (!string.IsNullOrEmpty(modRoot))
            return Path.Combine(modRoot!, "Tools", toolName, "output");
        return Path.Combine(Path.GetTempPath(), "DWDN_" + toolName + "_output");
    }
}
