using System;
using System.Collections.Generic;

namespace SCEWIN_Studio.Models;

public enum DumpIdentitySource
{
    Unknown,
    TokenFingerprint,
    LocalCrcMatch,
    ExactMetadata
}

public class SystemHardwareInfo
{
    public string RawManufacturer { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string ModelCode { get; set; } = string.Empty;
    public string BoardRevision { get; set; } = string.Empty;
    public string BiosVendor { get; set; } = string.Empty;
    public string BiosVersion { get; set; } = string.Empty;
    public string BiosReleaseDate { get; set; } = string.Empty;
    public string CpuName { get; set; } = string.Empty;
    public string Source { get; set; } = "Unknown";

    public string DisplayBoardName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ProductName))
            {
                if (!string.IsNullOrWhiteSpace(Manufacturer) &&
                    !ProductName.StartsWith(Manufacturer, StringComparison.OrdinalIgnoreCase))
                {
                    return $"{Manufacturer} {ProductName}";
                }
                return ProductName;
            }
            return !string.IsNullOrWhiteSpace(Manufacturer) ? Manufacturer : string.Empty;
        }
    }

    public string DetailedBoardName
    {
        get
        {
            var baseName = DisplayBoardName;
            if (string.IsNullOrWhiteSpace(baseName)) return string.Empty;

            var extras = new List<string>();
            if (!string.IsNullOrWhiteSpace(ModelCode) &&
                !baseName.Contains(ModelCode, StringComparison.OrdinalIgnoreCase))
            {
                extras.Add(ModelCode);
            }
            if (!string.IsNullOrWhiteSpace(BoardRevision))
            {
                var rev = BoardRevision.StartsWith("Rev", StringComparison.OrdinalIgnoreCase)
                    ? BoardRevision
                    : $"Rev {BoardRevision}";
                extras.Add(rev);
            }

            return extras.Count > 0
                ? $"{baseName} ({string.Join(" · ", extras)})"
                : baseName;
        }
    }

    public string DisplayBios => !string.IsNullOrWhiteSpace(BiosVersion)
        ? $"BIOS {BiosVersion}"
        : "UEFI BIOS";

    public string DetailedBios => !string.IsNullOrWhiteSpace(BiosVersion) && !string.IsNullOrWhiteSpace(BiosReleaseDate)
        ? $"BIOS {BiosVersion} ({BiosReleaseDate})"
        : DisplayBios;
}

public class KnownBoardProfile
{
    public string BoardName { get; set; } = string.Empty;
    public string ModelCode { get; set; } = string.Empty;
    public string BoardRevision { get; set; } = string.Empty;
    public string BiosVersion { get; set; } = string.Empty;
    public string BiosReleaseDate { get; set; } = string.Empty;
    public string CpuName { get; set; } = string.Empty;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public static KnownBoardProfile FromHardware(SystemHardwareInfo hw) => new()
    {
        BoardName = hw.DisplayBoardName,
        ModelCode = hw.ModelCode,
        BoardRevision = hw.BoardRevision,
        BiosVersion = hw.BiosVersion,
        BiosReleaseDate = hw.BiosReleaseDate,
        CpuName = hw.CpuName,
        UpdatedAtUtc = DateTime.UtcNow
    };
}

public class DumpBoardIdentity
{
    public DumpIdentitySource Source { get; set; } = DumpIdentitySource.Unknown;

    // Exact metadata parsed from // SCEWIN-Studio-* comments or matched via local CRC32
    public string BoardName { get; set; } = string.Empty;
    public string BoardRevision { get; set; } = string.Empty;
    public string BiosVersion { get; set; } = string.Empty;
    public string BiosReleaseDate { get; set; } = string.Empty;
    public string CpuName { get; set; } = string.Empty;

    // Heuristic fingerprint inferred from NVRAM tokens (always populated as supplemental info)
    public string DetectedVendor { get; set; } = string.Empty;
    public string DetectedPlatform { get; set; } = string.Empty;
    public string DetectedMemoryType { get; set; } = string.Empty;
    public string DetectedChipsetHint { get; set; } = string.Empty;
    public string TokenBiosVersion { get; set; } = string.Empty;

    public bool HasExactBoardName => !string.IsNullOrWhiteSpace(BoardName);

    public string EffectiveBiosVersion => !string.IsNullOrWhiteSpace(BiosVersion)
        ? BiosVersion
        : TokenBiosVersion;

    public string GetFingerprintLabel()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(DetectedVendor))
            parts.Add(DetectedVendor);

        if (!string.IsNullOrWhiteSpace(DetectedPlatform))
        {
            var platformText = DetectedPlatform;
            if (!string.IsNullOrWhiteSpace(DetectedMemoryType) &&
                !platformText.Contains(DetectedMemoryType, StringComparison.OrdinalIgnoreCase))
            {
                platformText = $"{platformText} ({DetectedMemoryType})";
            }
            parts.Add(platformText);
        }
        else if (!string.IsNullOrWhiteSpace(DetectedMemoryType))
        {
            parts.Add(DetectedMemoryType);
        }

        if (!string.IsNullOrWhiteSpace(DetectedChipsetHint) &&
            (parts.Count == 0 || !string.Join(" ", parts).Contains(DetectedChipsetHint, StringComparison.OrdinalIgnoreCase)))
        {
            parts.Add(DetectedChipsetHint);
        }

        return string.Join(" · ", parts);
    }

    public string GetShortDisplayLabel(bool isRussian)
    {
        if (HasExactBoardName)
        {
            return BoardName;
        }

        var fp = GetFingerprintLabel();
        if (!string.IsNullOrWhiteSpace(fp))
        {
            return fp;
        }

        return isRussian ? "Внешний дамп NVRAM" : "External NVRAM Dump";
    }

    public string GetComparisonTag()
    {
        var label = HasExactBoardName ? BoardName : GetFingerprintLabel();
        var bios = EffectiveBiosVersion;

        if (!string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(bios))
        {
            return $"{label} (BIOS {bios})";
        }
        if (!string.IsNullOrWhiteSpace(label))
        {
            return label;
        }
        if (!string.IsNullOrWhiteSpace(bios))
        {
            return $"BIOS {bios}";
        }
        return string.Empty;
    }
}
