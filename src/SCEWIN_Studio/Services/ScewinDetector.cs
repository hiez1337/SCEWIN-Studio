using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SCEWIN_Studio.Models;

namespace SCEWIN_Studio.Services;

public class ScewinDetector : IScewinDetector
{
    public async Task<DetectionResult> AutoDetectAsync()
    {
        return await Task.Run(() =>
        {
            var candidates = GetSearchPaths();
            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    var result = ValidatePath(candidate);
                    if (result.Found && result.DriversReady)
                    {
                        return result; // Best match: exe + both drivers
                    }
                }
            }

            // Secondary pass: found exe even if drivers missing in directory
            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    var result = ValidatePath(candidate);
                    if (result.Found)
                    {
                        return result;
                    }
                }
            }

            return new DetectionResult
            {
                Found = false,
                Details = "SCEWIN_64.exe not found in standard paths"
            };
        });
    }

    private const int MaxDirectoriesToScan = 500;

    public DetectionResult ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new DetectionResult { Found = false, Details = "File does not exist" };
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            return new DetectionResult { Found = false, Details = "Invalid file path" };
        }

        if (!File.Exists(fullPath))
        {
            return new DetectionResult { Found = false, Details = "File does not exist" };
        }

        if (!fullPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return new DetectionResult { Found = false, Details = "Selected file is not an executable (.exe)" };
        }

        var dir = Path.GetDirectoryName(fullPath) ?? "";
        var fldrvPath = Path.Combine(dir, "amifldrv64.sys");
        var gendrvPath = Path.Combine(dir, "amigendrv64.sys");
        bool hasFldrv = File.Exists(fldrvPath) && new FileInfo(fldrvPath).Length > 0;
        bool hasGendrv = File.Exists(gendrvPath) && new FileInfo(gendrvPath).Length > 0;

        string version = "Unknown";
        try
        {
            var info = FileVersionInfo.GetVersionInfo(fullPath);
            if (!string.IsNullOrEmpty(info.FileVersion)) version = info.FileVersion;
            else if (!string.IsNullOrEmpty(info.ProductVersion)) version = info.ProductVersion;
        }
        catch { }

        return new DetectionResult
        {
            Found = true,
            ExePath = fullPath,
            Version = version,
            HasAmiFldrv = hasFldrv,
            HasAmiGendrv = hasGendrv,
            Details = (hasFldrv && hasGendrv) ? "SCEWIN and required drivers ready" : "SCEWIN found, but drivers (amifldrv64.sys / amigendrv64.sys) missing in folder"
        };
    }

    private static IEnumerable<string> GetSearchPaths()
    {
        var list = new List<string>();
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        int scannedDirs = 0;

        // 1. App local folder (provisioned or bundled)
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        list.Add(Path.Combine(baseDir, "bin", "SCEWIN", "SCEWIN_64.exe"));
        list.Add(Path.Combine(baseDir, "SCEWIN", "SCEWIN_64.exe"));
        list.Add(Path.Combine(baseDir, "SCEWIN_64.exe"));
        try
        {
            var devPublish = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "publish", "bin", "SCEWIN", "SCEWIN_64.exe"));
            list.Add(devPublish);
        }
        catch { }

        // 2. Fixed drive standard tool directories
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
            {
                var driveRoot = drive.RootDirectory.FullName;
                list.Add(Path.Combine(driveRoot, "SCEWIN", "SCEWIN_64.exe"));
                list.Add(Path.Combine(driveRoot, "Tools", "SCEWIN", "SCEWIN_64.exe"));
            }
        }
        catch { }

        // 3. PATH environment variable
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var p in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (Directory.Exists(p))
                {
                    list.Add(Path.Combine(p, "SCEWIN_64.exe"));
                    list.Add(Path.Combine(p, "SCEWIN.exe"));
                }
            }
            catch { }
        }

        // 4. Bounded fallback scan of User Downloads/Desktop/Documents (skipping symlinks/junctions)
        if (!string.IsNullOrEmpty(userProfile))
        {
            ScanFolderForScewin(Path.Combine(userProfile, "Downloads"), list, maxDepth: 4, ref scannedDirs);
            ScanFolderForScewin(Path.Combine(userProfile, "Desktop"), list, maxDepth: 2, ref scannedDirs);
            ScanFolderForScewin(Path.Combine(userProfile, "Documents"), list, maxDepth: 2, ref scannedDirs);
        }

        return list.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static void ScanFolderForScewin(string root, List<string> results, int maxDepth, ref int scannedDirs, int currentDepth = 0)
    {
        if (currentDepth > maxDepth || scannedDirs >= MaxDirectoriesToScan || !Directory.Exists(root)) return;

        try
        {
            var rootAttrs = File.GetAttributes(root);
            if ((rootAttrs & FileAttributes.ReparsePoint) != 0)
            {
                return;
            }

            scannedDirs++;

            foreach (var file in Directory.EnumerateFiles(root, "SCEWIN*.exe", SearchOption.TopDirectoryOnly))
            {
                results.Add(file);
            }

            foreach (var sub in Directory.EnumerateDirectories(root))
            {
                if (scannedDirs >= MaxDirectoriesToScan) break;

                var name = Path.GetFileName(sub);
                // Filter out non-relevant large directories
                if (name.StartsWith(".") || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) || name.Equals("AppData", StringComparison.OrdinalIgnoreCase))
                    continue;

                ScanFolderForScewin(sub, results, maxDepth, ref scannedDirs, currentDepth + 1);
            }
        }
        catch { }
    }
}
