using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SCEWIN_Studio.Models;

namespace SCEWIN_Studio.Services;

/// <summary>
/// Identifies motherboard/platform metadata from an AMISCE / SCEWIN NVRAM dump:
/// 1) Parses exact // SCEWIN-Studio-* header comments (when exported by SCEWIN Studio).
/// 2) Extracts token-encoded BIOS versions (e.g. ASRock BIOS Major/Minor Version).
/// 3) Fingerprints vendor, CPU platform, memory generation, and chipset hints from HII tokens.
/// </summary>
public static class DumpBoardIdentifier
{
    public const string BoardHeaderPrefix = "// SCEWIN-Studio-Board :";
    public const string BoardRevHeaderPrefix = "// SCEWIN-Studio-BoardRev :";
    public const string BiosHeaderPrefix = "// SCEWIN-Studio-BIOS :";
    public const string CpuHeaderPrefix = "// SCEWIN-Studio-CPU :";

    private static readonly Regex BiosDateInParensRegex = new(@"^(.+?)\s*\((\d{4}-\d{2}-\d{2})\)$", RegexOptions.Compiled);

    public static DumpBoardIdentity Identify(ScewinDump dump)
    {
        var id = new DumpBoardIdentity();
        if (dump == null)
        {
            return id;
        }

        // 1. Parse exact // SCEWIN-Studio-* metadata comments if present
        ParseMetadataComments(dump.HeaderComments, id);

        // 2. Scan tokens for vendor, platform, memory, chipset, and token-encoded BIOS version
        AnalyzeTokens(dump.Tokens, id);

        if (id.HasExactBoardName)
        {
            id.Source = DumpIdentitySource.ExactMetadata;
        }
        else if (!string.IsNullOrWhiteSpace(id.GetFingerprintLabel()) || !string.IsNullOrWhiteSpace(id.TokenBiosVersion))
        {
            id.Source = DumpIdentitySource.TokenFingerprint;
        }
        else
        {
            id.Source = DumpIdentitySource.Unknown;
        }

        return id;
    }

    public static IReadOnlyList<string> BuildMetadataHeaderLines(SystemHardwareInfo? hw)
    {
        var lines = new List<string>();
        if (hw == null)
        {
            return lines;
        }

        var board = !string.IsNullOrWhiteSpace(hw.DetailedBoardName)
            ? hw.DetailedBoardName
            : hw.DisplayBoardName;

        if (!string.IsNullOrWhiteSpace(board))
        {
            lines.Add($"{BoardHeaderPrefix} {SanitizeHeaderValue(board)}");
        }

        if (!string.IsNullOrWhiteSpace(hw.BoardRevision))
        {
            lines.Add($"{BoardRevHeaderPrefix} {SanitizeHeaderValue(hw.BoardRevision)}");
        }

        if (!string.IsNullOrWhiteSpace(hw.BiosVersion))
        {
            var bios = !string.IsNullOrWhiteSpace(hw.BiosReleaseDate)
                ? $"{hw.BiosVersion} ({hw.BiosReleaseDate})"
                : hw.BiosVersion;
            lines.Add($"{BiosHeaderPrefix} {SanitizeHeaderValue(bios)}");
        }

        if (!string.IsNullOrWhiteSpace(hw.CpuName))
        {
            lines.Add($"{CpuHeaderPrefix} {SanitizeHeaderValue(hw.CpuName)}");
        }

        return lines;
    }

    /// <summary>
    /// Prepends AMISCE-safe // SCEWIN-Studio-* metadata comments to an exported NVRAM dump file.
    /// Idempotent: skips writing if metadata headers are already present.
    /// </summary>
    public static bool TryPrependMetadataToFile(string filePath, SystemHardwareInfo? hw)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || hw == null)
        {
            return false;
        }

        var metaLines = BuildMetadataHeaderLines(hw);
        if (metaLines.Count == 0)
        {
            return false;
        }

        try
        {
            var content = File.ReadAllText(filePath);
            if (content.Contains(BoardHeaderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var nl = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var prefix = string.Join(nl, metaLines) + nl;
            var updated = prefix + content;

            var tmpPath = filePath + ".meta.tmp";
            File.WriteAllText(tmpPath, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpPath, filePath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string SanitizeHeaderValue(string value)
    {
        return value.Replace("\r", " ").Replace("\n", " ").Trim();
    }

    private static void ParseMetadataComments(List<string>? comments, DumpBoardIdentity id)
    {
        if (comments == null || comments.Count == 0)
        {
            return;
        }

        foreach (var raw in comments)
        {
            var line = raw.Trim();
            if (line.StartsWith(BoardHeaderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var val = line[BoardHeaderPrefix.Length..].Trim();
                if (!SystemHardwareService.IsPlaceholder(val))
                {
                    id.BoardName = val;
                }
            }
            else if (line.StartsWith(BoardRevHeaderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var val = line[BoardRevHeaderPrefix.Length..].Trim();
                if (!SystemHardwareService.IsPlaceholder(val))
                {
                    id.BoardRevision = val;
                }
            }
            else if (line.StartsWith(BiosHeaderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var val = line[BiosHeaderPrefix.Length..].Trim();
                var m = BiosDateInParensRegex.Match(val);
                if (m.Success)
                {
                    id.BiosVersion = m.Groups[1].Value.Trim();
                    id.BiosReleaseDate = m.Groups[2].Value.Trim();
                }
                else if (!SystemHardwareService.IsPlaceholder(val))
                {
                    id.BiosVersion = val;
                }
            }
            else if (line.StartsWith(CpuHeaderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var val = line[CpuHeaderPrefix.Length..].Trim();
                if (!SystemHardwareService.IsPlaceholder(val))
                {
                    id.CpuName = val;
                }
            }
        }
    }

    private static void AnalyzeTokens(List<ScewinToken>? tokens, DumpBoardIdentity id)
    {
        if (tokens == null || tokens.Count == 0)
        {
            return;
        }

        var vendorScores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int amdScore = 0;
        int intelScore = 0;
        int ddr4Score = 0;
        int ddr5Score = 0;
        int am4Score = 0;
        int am5Score = 0;
        bool hasProm21 = false;
        bool hasIntelHybrid = false;

        string? biosMajorRaw = null;
        string? biosMinorRaw = null;
        string? biosRevLetter = null;

        void AddVendor(string vendor, int weight)
        {
            vendorScores[vendor] = vendorScores.TryGetValue(vendor, out var cur) ? cur + weight : weight;
        }

        foreach (var token in tokens)
        {
            var q = token.Question ?? string.Empty;
            var h = token.HelpString ?? string.Empty;

            // --- Token-encoded BIOS version (e.g. ASRock BIOS Major/Minor Version) ---
            var numVal = !string.IsNullOrWhiteSpace(token.OriginalNumericValue)
                ? token.OriginalNumericValue.Trim().Trim('<', '>')
                : token.CustomNumericValue?.Trim().Trim('<', '>');

            if (q.Equals("BIOS Major Version", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(numVal))
            {
                biosMajorRaw ??= numVal;
            }
            else if (q.Equals("BIOS Minor Version", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(numVal))
            {
                biosMinorRaw ??= numVal;
            }
            else if ((q.Equals("BIOS Revison", StringComparison.OrdinalIgnoreCase) ||
                      q.Equals("BIOS Revision", StringComparison.OrdinalIgnoreCase)) &&
                     token.CurrentOption != null)
            {
                var revName = token.CurrentOption.DisplayText?.Trim();
                if (!string.IsNullOrEmpty(revName) && revName.Length == 1 && char.IsLetter(revName[0]))
                {
                    biosRevLetter ??= revName;
                }
            }

            // --- Vendor signatures (avoid bare "MSI" / "HP" to prevent PCIe MSI & HPET false positives) ---
            if (ContainsAny(q, "MSI Fast Boot", "MSI Driver Utility", "MSI Center", "A-XMP", "Memory Try It", "Game Boost", "Click BIOS", "M-Flash", "OC Explore Mode") ||
                ContainsAny(h, "MSI Fast Boot", "MSI M.2 XPANDER", "MSI Driver Utility", "Click BIOS", "Memory Try It"))
            {
                AddVendor("MSI", 5);
            }

            if (ContainsAny(q, "ASRock", "{a1#", "Polychrome", "Instant Flash", "Auto Driver Installer") ||
                ContainsAny(h, "ASRock", "ASRock motherboard", "Base Frequency Boost"))
            {
                AddVendor("ASRock", 5);
            }

            if (ContainsAny(q, "Armoury Crate", "ASUS ", "ASUSTeK", "Ai Overclock Tuner", "Ai Tweaker", "D.O.C.P", "DOCP", "Q-Fan", "MyASUS", "EZ Flash", "Flexkey") ||
                ContainsAny(h, "Armoury Crate", "ASUSTeK", "ASUS Performance Enhancement", "ASUS MultiCore"))
            {
                AddVendor("ASUS", 5);
            }

            if (ContainsAny(q, "GIGABYTE", "AORUS", "Q-Flash", "Smart Fan 6", "High Bandwidth Support", "Low Latency Support", "APP Center") ||
                ContainsAny(h, "GIGABYTE", "AORUS", "Smart Fan 6", "GIGABYTE Utilities"))
            {
                AddVendor("GIGABYTE", 5);
            }

            if (ContainsAny(q, "BIOSTAR", "A.I FAN", "Smart BIOS Update") || ContainsAny(h, "BIOSTAR"))
            {
                AddVendor("BIOSTAR", 5);
            }

            if (ContainsAny(q, "EVGA", "ELEET") || ContainsAny(h, "EVGA"))
            {
                AddVendor("EVGA", 5);
            }

            if (ContainsAny(q, "NZXT") || ContainsAny(h, "NZXT"))
            {
                AddVendor("NZXT", 5);
            }

            if (ContainsAny(q, "COLORFUL", "iGame") || ContainsAny(h, "COLORFUL"))
            {
                AddVendor("COLORFUL", 5);
            }

            // --- CPU Platform: AMD vs Intel ---
            if (ContainsAny(q, "Curve Optimizer", "Precision Boost", "PBO Limits", "Infinity Fabric", "Global C-state", "CPPC", "A-XMP", "AMD CBS", "AMD PBS", "xGMI", "Core Performance Boost", "SVM Mode", "FCLK", "UCLK", "DF Cstates", "PROM21", "Promontory") ||
                ContainsAny(h, "AGESA", "Infinity Fabric", "Precision Boost", "PcdAmd", "AMD CPU fTPM", "AMD CBS", "PROM21"))
            {
                amdScore += 3;
            }

            if (ContainsAny(q, "PCH ", "Ring Ratio", "SA GV", "Thermal Velocity Boost", "TVB", "Intel Speed Shift", "Intel SpeedStep", "Multi Core Enhancement", "CPU  Cache Ratio", "CPU Cache Ratio", "Load Optimized CPU OC Setting", "BCLK Aware", "AVX2 Ratio", "AVX3 Ratio", "VMD ", "Active Atom Cores", "Active Efficient-cores", "E-Core", "P-Core") ||
                ContainsAny(h, "Intel(R)", "PCH-IO", "Thermal Velocity Boost", "Intel Speed Shift", "Ring Ratio", "SA GV"))
            {
                intelScore += 3;
            }

            if (ContainsAny(q, "Active Atom Cores", "Active Efficient-cores", "E-Core", "P-Core", "Efficient Core") ||
                ContainsAny(h, "Alder Lake", "Raptor Lake", "Arrow Lake", "Efficient-core"))
            {
                hasIntelHybrid = true;
            }

            // --- AMD AM4 vs AM5 & Chipset ---
            if (ContainsWord(q, "PROM21") || ContainsWord(h, "PROM21"))
            {
                hasProm21 = true;
                am5Score += 8;
                amdScore += 4;
            }

            if (ContainsWord(q, "EXPO") || ContainsAny(q, "DRAM PDA Enumerate", "RTT_NOM_WR P0", "Dram DQ drive strengths Pull Up P0", "UCLK DIV1 MODE", "USB4 Non-Prefetch") ||
                ContainsWord(h, "Raphael") || ContainsAny(h, "Granite Ridge", "AMD EXPO") || ContainsWord(h, "AM5") || ContainsWord(h, "EXPO"))
            {
                am5Score += 4;
            }

            if (ContainsAny(q, "A-XMP", "Gear Down Mode") ||
                ContainsWord(h, "AM4") || ContainsAny(h, "Bristol", "Summit", "Pinnacle", "Matisse", "Vermeer", "Cezanne", "Renoir"))
            {
                am4Score += 3;
            }

            // --- Memory generation (DDR4 vs DDR5) ---
            if (ContainsAny(q, "DDR5", "DRAM PDA Enumerate", "On-Die ECC", "RTT_NOM_WR P0") ||
                ContainsWord(q, "EXPO") ||
                ContainsAny(h, "DDR5", "On-Die ECC", "AMD EXPO") ||
                (ContainsWord(h, "EXPO") && ContainsAny(q, "Memory", "DRAM", "OC", "Overclock", "Profile", "Timing")))
            {
                ddr5Score += 4;
            }

            if (ContainsAny(q, "DDR4") || ContainsAny(h, "DDR4"))
            {
                ddr4Score += 2;
            }

            // Check options of memory speed tokens for DDR4-xxxx / DDR5-xxxx
            if (token.HasOptions && token.Options.Count > 0 &&
                (q.Contains("Memory", StringComparison.OrdinalIgnoreCase) ||
                 q.Contains("DRAM", StringComparison.OrdinalIgnoreCase) ||
                 q.Contains("XMP", StringComparison.OrdinalIgnoreCase) ||
                 ContainsWord(q, "EXPO")))
            {
                foreach (var opt in token.Options)
                {
                    var name = opt.DisplayText ?? string.Empty;
                    if (name.Contains("DDR5", StringComparison.OrdinalIgnoreCase) ||
                        ContainsWord(name, "EXPO"))
                    {
                        ddr5Score += 3;
                    }
                    else if (name.Contains("DDR4", StringComparison.OrdinalIgnoreCase))
                    {
                        ddr4Score += 3;
                    }
                }
            }
        }

        // Finalize token-encoded BIOS version
        if (!string.IsNullOrEmpty(biosMajorRaw) && !string.IsNullOrEmpty(biosMinorRaw) &&
            int.TryParse(biosMajorRaw, out int maj) && int.TryParse(biosMinorRaw, out int min) &&
            (maj > 0 || min > 0))
        {
            var minorFormatted = biosMinorRaw.Length == 1 ? $"0{biosMinorRaw}" : biosMinorRaw;
            id.TokenBiosVersion = string.IsNullOrEmpty(biosRevLetter)
                ? $"{maj}.{minorFormatted}"
                : $"{maj}.{minorFormatted}{biosRevLetter}";
        }

        // Finalize vendor
        var bestVendor = vendorScores
            .OrderByDescending(kv => kv.Value)
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(bestVendor.Key) && bestVendor.Value >= 5)
        {
            id.DetectedVendor = bestVendor.Key;
        }

        // Finalize memory type
        if (ddr5Score > 0 && ddr5Score >= ddr4Score)
        {
            id.DetectedMemoryType = "DDR5";
        }
        else if (ddr4Score > 0 && ddr4Score > ddr5Score)
        {
            id.DetectedMemoryType = "DDR4";
        }

        // Finalize platform
        if (amdScore >= 3 && amdScore >= intelScore)
        {
            if (am5Score > am4Score || (am5Score == am4Score && id.DetectedMemoryType == "DDR5"))
            {
                id.DetectedPlatform = "AMD AM5";
            }
            else if (am4Score > 0 || id.DetectedMemoryType == "DDR4")
            {
                id.DetectedPlatform = "AMD AM4";
            }
            else
            {
                id.DetectedPlatform = "AMD";
            }

            if (hasProm21)
            {
                id.DetectedChipsetHint = "PROM21";
            }
        }
        else if (intelScore >= 3 && intelScore > amdScore)
        {
            id.DetectedPlatform = hasIntelHybrid ? "Intel (Hybrid)" : "Intel";
        }
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var n in needles)
        {
            if (text.Contains(n, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool ContainsWord(string text, string word)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(word))
        {
            return false;
        }

        int idx = 0;
        while ((idx = text.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool startOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            int endIdx = idx + word.Length;
            bool endOk = endIdx >= text.Length || !char.IsLetterOrDigit(text[endIdx]);
            if (startOk && endOk)
            {
                return true;
            }
            idx = endIdx;
        }
        return false;
    }
}
