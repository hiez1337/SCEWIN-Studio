using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace SCEWIN_Studio.Services;

public class ScewinDownloader : IScewinDownloader
{
    private const long MaxZipEntrySizeBytes = 20L * 1024 * 1024; // 20 MB guard against zip bombs

    private static readonly string[] RequiredFiles = new[]
    {
        "SCEWIN_64.exe",
        "amifldrv64.sys",
        "amigendrv64.sys"
    };

    private static readonly HashSet<string> AllowedZipFileNames = new(RequiredFiles, StringComparer.OrdinalIgnoreCase);

    public async Task<(bool success, string exePath, string message)> DownloadOrProvisionScewinAsync(
        string targetDirectory,
        IProgress<(int percentage, string status)> progress,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                targetDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "SCEWIN");
            }

            targetDirectory = Path.GetFullPath(targetDirectory);
            Directory.CreateDirectory(targetDirectory);
            progress?.Report((5, "Проверка компонентов SCEWIN..."));

            var targetExe = Path.Combine(targetDirectory, "SCEWIN_64.exe");

            // 1. Check if already fully provisioned with drivers
            if (IsFullyProvisioned(targetDirectory))
            {
                progress?.Report((100, "SCEWIN и драйверы уже установлены!"));
                return (true, targetExe, "SCEWIN 5.05.01.0002 готов к использованию.");
            }

            // 2. Primary source: Extract from embedded or bundled SCEWIN.zip
            progress?.Report((20, "Распаковка проверенного пакета SCEWIN 5.05.01..."));
            bool extracted = await TryExtractBundledZipAsync(targetDirectory, progress, ct);
            if (extracted && IsFullyProvisioned(targetDirectory))
            {
                progress?.Report((100, "Установка успешно завершена!"));
                return (true, targetExe, "SCEWIN 5.05.01.0002 и драйверы ядра AMI успешно установлены.");
            }

            // 3. Secondary source: Copy ONLY from trusted application-local directories
            // (Never copy elevated executables/kernel drivers from untrusted Downloads or hardcoded drives,
            //  and never download unverified third-party executables without integrity checks.)
            progress?.Report((50, "Поиск локальных компонентов SCEWIN в каталоге приложения..."));
            var localSources = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "publish", "bin", "SCEWIN"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SCEWIN")
            };

            foreach (var localSrc in localSources)
            {
                if (Directory.Exists(localSrc) && IsFullyProvisioned(localSrc))
                {
                    progress?.Report((75, "Копирование компонентов SCEWIN из локального каталога приложения..."));
                    foreach (var rf in RequiredFiles)
                    {
                        ct.ThrowIfCancellationRequested();
                        var destFile = Path.Combine(targetDirectory, rf);
                        EnsureNotReparsePoint(destFile);
                        File.Copy(Path.Combine(localSrc, rf), destFile, overwrite: true);
                    }

                    if (IsFullyProvisioned(targetDirectory))
                    {
                        progress?.Report((100, "Установка успешно завершена!"));
                        return (true, targetExe, "SCEWIN 5.05.01.0002 успешно установлен.");
                    }
                }
            }

            return (false, string.Empty, "Встроенный пакет SCEWIN.zip не найден. Укажите путь к SCEWIN_64.exe вручную в настройках.");
        }
        catch (OperationCanceledException)
        {
            return (false, string.Empty, "Установка отменена пользователем.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Ошибка установки: {ex.Message}");
        }
    }

    private static bool IsFullyProvisioned(string directory)
    {
        if (!Directory.Exists(directory)) return false;
        foreach (var rf in RequiredFiles)
        {
            var p = Path.Combine(directory, rf);
            if (!File.Exists(p) || new FileInfo(p).Length == 0)
                return false;
        }
        return true;
    }

    private static void EnsureNotReparsePoint(string filePath)
    {
        if (File.Exists(filePath))
        {
            var attrs = File.GetAttributes(filePath);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException($"Security: refusing to overwrite symbolic link or reparse point '{filePath}'.");
            }
        }
    }

    private static async Task<bool> TryExtractBundledZipAsync(string targetDirectory, IProgress<(int percentage, string status)>? progress, CancellationToken ct)
    {
        Stream? zipStream = null;

        // 1. Try manifest resource (highest trust: bundled inside assembly)
        var asm = Assembly.GetExecutingAssembly();
        var resName = $"{asm.GetName().Name}.Resources.SCEWIN.zip";
        zipStream = asm.GetManifestResourceStream(resName);

        // 2. Try file system relative to app base
        if (zipStream == null)
        {
            var candidates = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "SCEWIN.zip"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SCEWIN.zip"),
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "src", "SCEWIN_Studio", "Resources", "SCEWIN.zip"))
            };

            foreach (var cand in candidates)
            {
                if (File.Exists(cand))
                {
                    zipStream = File.OpenRead(cand);
                    break;
                }
            }
        }

        if (zipStream == null) return false;

        var targetDirFull = Path.GetFullPath(targetDirectory);
        if (!targetDirFull.EndsWith(Path.DirectorySeparatorChar.ToString()))
        {
            targetDirFull += Path.DirectorySeparatorChar;
        }

        using (zipStream)
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read))
        {
            int total = archive.Entries.Count;
            int idx = 0;
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name)) continue;

                // Reject traversal segments in FullName and enforce strict allowlist of required files
                if (entry.FullName.Contains("..", StringComparison.Ordinal) ||
                    !AllowedZipFileNames.Contains(entry.Name))
                {
                    throw new InvalidOperationException($"Security: unexpected or unsafe zip entry '{entry.FullName}'.");
                }

                if (entry.Length > MaxZipEntrySizeBytes)
                {
                    throw new InvalidOperationException($"Security: zip entry '{entry.Name}' exceeds maximum allowed size.");
                }

                var dest = Path.GetFullPath(Path.Combine(targetDirectory, entry.Name));
                if (!dest.StartsWith(targetDirFull, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Security: zip entry '{entry.Name}' attempts path traversal outside target directory.");
                }

                EnsureNotReparsePoint(dest);
                entry.ExtractToFile(dest, overwrite: true);
                idx++;
                int p = 20 + (idx * 60 / Math.Max(1, total));
                progress?.Report((p, $"Распаковка: {entry.Name}"));
            }
        }

        await Task.Yield();
        return true;
    }
}
