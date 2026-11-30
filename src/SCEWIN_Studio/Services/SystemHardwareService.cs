using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SCEWIN_Studio.Models;

namespace SCEWIN_Studio.Services;

/// <summary>
/// Reads live motherboard, BIOS, and CPU identity directly from Windows SMBIOS tables
/// via GetSystemFirmwareTable('RSMB') with clean fallback to the Windows Registry.
/// </summary>
public class SystemHardwareService : ISystemHardwareService
{
    private const uint SmbiosSignature = 0x52534D42; // 'RSMB'

    private static readonly Regex MsiCodeRegex = new(@"\(\s*(MS-[A-Z0-9]+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRegex = new(@"\s{2,}", RegexOptions.Compiled);

    private static readonly HashSet<string> ExactPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "default string",
        "to be filled by o.e.m.",
        "to be filled by oem",
        "system product name",
        "system manufacturer",
        "system version",
        "base board product name",
        "base board version",
        "baseboard product",
        "type2 - board product name1",
        "type2 - board version",
        "type2 - board vendor name1",
        "not specified",
        "not applicable",
        "none",
        "n/a",
        "na",
        "unknown",
        "o.e.m.",
        "oem",
        "tbd",
        "x.x",
        "xx",
        "0",
        "-",
        "123456789",
        "0123456789",
        "abcdef",
        "filled by oem"
    };

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(
        uint firmwareTableProviderSignature,
        uint firmwareTableID,
        byte[]? pFirmwareTableBuffer,
        uint bufferSize);

    private SystemHardwareInfo? _cached;
    private readonly object _cacheLock = new();

    public SystemHardwareInfo GetLocalHardwareInfo()
    {
        lock (_cacheLock)
        {
            if (_cached != null)
            {
                return _cached;
            }

            var info = ReadFromSmbios();
            var regInfo = ReadFromRegistry();

            if (info == null)
            {
                info = regInfo ?? new SystemHardwareInfo { Source = "Unknown" };
            }
            else if (regInfo != null)
            {
                MergeMissingFields(info, regInfo);
            }

            info.CpuName = ReadCpuNameFromRegistry();
            _cached = info;
            return info;
        }
    }

    private static SystemHardwareInfo? ReadFromSmbios()
    {
        try
        {
            uint size = GetSystemFirmwareTable(SmbiosSignature, 0, null, 0);
            if (size < 16 || size > 4 * 1024 * 1024)
            {
                return null;
            }

            var buffer = new byte[size];
            uint written = GetSystemFirmwareTable(SmbiosSignature, 0, buffer, size);
            if (written < 16)
            {
                return null;
            }

            return ParseSmbiosTable(buffer);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Parses a raw Windows GetSystemFirmwareTable('RSMB') buffer into SystemHardwareInfo.
    /// Exposed internally for deterministic unit testing.
    /// </summary>
    internal static SystemHardwareInfo? ParseSmbiosTable(byte[] rawRsmbBuffer)
    {
        if (rawRsmbBuffer == null || rawRsmbBuffer.Length < 12)
        {
            return null;
        }

        uint tableLen = BitConverter.ToUInt32(rawRsmbBuffer, 4);
        int tableStart = 8;
        int tableEnd = (int)Math.Min((long)rawRsmbBuffer.Length, (long)tableStart + tableLen);
        if (tableEnd <= tableStart)
        {
            return null;
        }

        string biosVendor = string.Empty;
        string biosVersion = string.Empty;
        string biosDate = string.Empty;

        string sysMfr = string.Empty;
        string sysProduct = string.Empty;
        string sysVersion = string.Empty;
        string sysFamily = string.Empty;

        string boardMfr = string.Empty;
        string boardProduct = string.Empty;
        string boardVersion = string.Empty;

        var oemStrings = new List<string>();

        int offset = tableStart;
        while (offset + 4 <= tableEnd)
        {
            byte type = rawRsmbBuffer[offset];
            byte length = rawRsmbBuffer[offset + 1];
            if (length < 4 || offset + length > tableEnd)
            {
                break;
            }

            int stringsStart = offset + length;
            var strings = ReadStructureStrings(rawRsmbBuffer, stringsStart, tableEnd, out int nextOffset);

            switch (type)
            {
                case 0: // BIOS Information
                    if (length > 0x04) biosVendor = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x04]);
                    if (length > 0x05) biosVersion = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x05]);
                    if (length > 0x08) biosDate = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x08]);
                    break;

                case 1: // System Information
                    if (length > 0x04) sysMfr = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x04]);
                    if (length > 0x05) sysProduct = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x05]);
                    if (length > 0x06) sysVersion = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x06]);
                    if (length > 0x1A) sysFamily = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x1A]);
                    break;

                case 2: // Baseboard Information
                    if (length > 0x04) boardMfr = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x04]);
                    if (length > 0x05) boardProduct = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x05]);
                    if (length > 0x06) boardVersion = GetSmbiosString(strings, rawRsmbBuffer[offset + 0x06]);
                    break;

                case 11: // OEM Strings
                    foreach (var s in strings)
                    {
                        if (!IsPlaceholder(s))
                        {
                            oemStrings.Add(s);
                        }
                    }
                    break;

                case 127: // End-of-Table
                    offset = tableEnd;
                    continue;
            }

            if (nextOffset <= offset)
            {
                break;
            }
            offset = nextOffset;
        }

        string rawMfr = PickFirstValid(boardMfr, sysMfr);
        string rawProduct = PickFirstValid(boardProduct, sysProduct, sysFamily);
        string rawRev = PickFirstValid(boardVersion, sysVersion);

        // Last-resort fallback: scan OEM strings for something resembling a board/system model
        if (string.IsNullOrEmpty(rawProduct))
        {
            foreach (var oem in oemStrings)
            {
                if (oem.Length >= 4 && oem.Length <= 64 && !oem.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    rawProduct = oem;
                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(rawMfr) && string.IsNullOrEmpty(rawProduct) && string.IsNullOrEmpty(biosVersion))
        {
            return null;
        }

        return BuildHardwareInfo(rawMfr, rawProduct, rawRev, biosVendor, biosVersion, biosDate, "SMBIOS");
    }

    private static List<string> ReadStructureStrings(byte[] buffer, int start, int end, out int nextOffset)
    {
        var result = new List<string>();
        int pos = start;

        // If structure has no strings, SMBIOS places two consecutive 0x00 bytes
        if (pos + 1 < end && buffer[pos] == 0 && buffer[pos + 1] == 0)
        {
            nextOffset = pos + 2;
            return result;
        }

        while (pos < end)
        {
            if (buffer[pos] == 0)
            {
                nextOffset = pos + 1;
                return result;
            }

            int strStart = pos;
            while (pos < end && buffer[pos] != 0)
            {
                pos++;
            }

            if (pos > strStart)
            {
                var str = Encoding.UTF8.GetString(buffer, strStart, pos - strStart).Trim();
                result.Add(str);
            }
            else
            {
                result.Add(string.Empty);
            }

            if (pos < end && buffer[pos] == 0)
            {
                pos++; // consume string null terminator
            }
        }

        nextOffset = end;
        return result;
    }

    private static string GetSmbiosString(List<string> strings, byte oneBasedIndex)
    {
        if (oneBasedIndex == 0 || oneBasedIndex > strings.Count)
        {
            return string.Empty;
        }
        return strings[oneBasedIndex - 1].Trim();
    }

    private static SystemHardwareInfo? ReadFromRegistry()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            if (key == null)
            {
                return null;
            }

            string boardMfr = key.GetValue("BaseBoardManufacturer")?.ToString()?.Trim() ?? string.Empty;
            string sysMfr = key.GetValue("SystemManufacturer")?.ToString()?.Trim() ?? string.Empty;
            string boardProd = key.GetValue("BaseBoardProduct")?.ToString()?.Trim() ?? string.Empty;
            string sysProd = key.GetValue("SystemProductName")?.ToString()?.Trim() ?? string.Empty;
            string sysFamily = key.GetValue("SystemFamily")?.ToString()?.Trim() ?? string.Empty;
            string boardRev = key.GetValue("BaseBoardVersion")?.ToString()?.Trim() ?? string.Empty;
            string biosVendor = key.GetValue("BIOSVendor")?.ToString()?.Trim() ?? string.Empty;
            string biosVer = key.GetValue("BIOSVersion")?.ToString()?.Trim() ?? string.Empty;
            string biosDate = key.GetValue("BIOSReleaseDate")?.ToString()?.Trim() ?? string.Empty;

            string rawMfr = PickFirstValid(boardMfr, sysMfr);
            string rawProd = PickFirstValid(boardProd, sysProd, sysFamily);
            string rawRev = PickFirstValid(boardRev);

            if (string.IsNullOrEmpty(rawMfr) && string.IsNullOrEmpty(rawProd) && string.IsNullOrEmpty(biosVer))
            {
                return null;
            }

            return BuildHardwareInfo(rawMfr, rawProd, rawRev, biosVendor, biosVer, biosDate, "Registry");
        }
        catch
        {
            return null;
        }
    }

    private static string ReadCpuNameFromRegistry()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var raw = key?.GetValue("ProcessorNameString")?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(raw) || IsPlaceholder(raw))
            {
                return string.Empty;
            }
            return MultiSpaceRegex.Replace(raw, " ").Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static void MergeMissingFields(SystemHardwareInfo target, SystemHardwareInfo fallback)
    {
        if (string.IsNullOrWhiteSpace(target.Manufacturer))
        {
            target.Manufacturer = fallback.Manufacturer;
            target.RawManufacturer = fallback.RawManufacturer;
        }
        if (string.IsNullOrWhiteSpace(target.ProductName))
        {
            target.ProductName = fallback.ProductName;
            target.ModelCode = fallback.ModelCode;
        }
        if (string.IsNullOrWhiteSpace(target.BoardRevision))
        {
            target.BoardRevision = fallback.BoardRevision;
        }
        if (string.IsNullOrWhiteSpace(target.BiosVendor))
        {
            target.BiosVendor = fallback.BiosVendor;
        }
        if (string.IsNullOrWhiteSpace(target.BiosVersion))
        {
            target.BiosVersion = fallback.BiosVersion;
        }
        if (string.IsNullOrWhiteSpace(target.BiosReleaseDate))
        {
            target.BiosReleaseDate = fallback.BiosReleaseDate;
        }
    }

    internal static SystemHardwareInfo BuildHardwareInfo(
        string rawMfr,
        string rawProduct,
        string rawRev,
        string biosVendor,
        string biosVersion,
        string biosDate,
        string source)
    {
        var cleanMfr = NormalizeVendor(rawMfr);
        var (cleanProd, modelCode) = CleanProductName(rawProduct, cleanMfr);

        // If manufacturer was missing/placeholder, try inferring from product name (e.g., "ROG STRIX B650E-F")
        if (string.IsNullOrWhiteSpace(cleanMfr) && !string.IsNullOrWhiteSpace(cleanProd))
        {
            cleanMfr = InferVendorFromProductName(cleanProd);
        }

        var cleanRev = NormalizeRevision(rawRev);
        var cleanBiosVer = IsPlaceholder(biosVersion) ? string.Empty : biosVersion.Trim();
        var cleanBiosDate = NormalizeBiosDate(biosDate);
        var cleanBiosVendor = IsPlaceholder(biosVendor) ? string.Empty : biosVendor.Trim();

        return new SystemHardwareInfo
        {
            RawManufacturer = IsPlaceholder(rawMfr) ? string.Empty : rawMfr.Trim(),
            Manufacturer = cleanMfr,
            ProductName = cleanProd,
            ModelCode = modelCode,
            BoardRevision = cleanRev,
            BiosVendor = cleanBiosVendor,
            BiosVersion = cleanBiosVer,
            BiosReleaseDate = cleanBiosDate,
            Source = source
        };
    }

    public static bool IsPlaceholder(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = MultiSpaceRegex.Replace(value.Trim(), " ");
        if (ExactPlaceholders.Contains(trimmed))
        {
            return true;
        }

        if (trimmed.Contains("to be filled", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("default string", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("not specified", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("system product", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("board product name", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string PickFirstValid(params string[] candidates)
    {
        foreach (var c in candidates)
        {
            if (!IsPlaceholder(c))
            {
                return MultiSpaceRegex.Replace(c.Trim(), " ");
            }
        }
        return string.Empty;
    }

    public static string NormalizeVendor(string? rawVendor)
    {
        if (IsPlaceholder(rawVendor))
        {
            return string.Empty;
        }

        var v = MultiSpaceRegex.Replace(rawVendor!.Trim(), " ");

        if (v.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase) ||
            v.Contains("ASUS", StringComparison.OrdinalIgnoreCase)) return "ASUS";
        if (v.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase) ||
            v.Equals("MSI", StringComparison.OrdinalIgnoreCase) ||
            v.StartsWith("MSI ", StringComparison.OrdinalIgnoreCase)) return "MSI";
        if (v.Contains("Gigabyte", StringComparison.OrdinalIgnoreCase) ||
            v.Contains("AORUS", StringComparison.OrdinalIgnoreCase)) return "GIGABYTE";
        if (v.Contains("ASRock", StringComparison.OrdinalIgnoreCase)) return "ASRock";
        if (v.Contains("BIOSTAR", StringComparison.OrdinalIgnoreCase)) return "BIOSTAR";
        if (v.Contains("EVGA", StringComparison.OrdinalIgnoreCase)) return "EVGA";
        if (v.Contains("NZXT", StringComparison.OrdinalIgnoreCase)) return "NZXT";
        if (v.Contains("Colorful", StringComparison.OrdinalIgnoreCase)) return "COLORFUL";
        if (v.Contains("Maxsun", StringComparison.OrdinalIgnoreCase)) return "MAXSUN";
        if (v.Contains("Supermicro", StringComparison.OrdinalIgnoreCase)) return "Supermicro";
        if (v.Contains("Huananzhi", StringComparison.OrdinalIgnoreCase)) return "HUANANZHI";
        if (v.Contains("Machinist", StringComparison.OrdinalIgnoreCase)) return "MACHINIST";
        if (v.Contains("Jginyue", StringComparison.OrdinalIgnoreCase)) return "JGINYUE";
        if (v.Contains("SOYO", StringComparison.OrdinalIgnoreCase)) return "SOYO";
        if (v.Contains("Sapphire", StringComparison.OrdinalIgnoreCase)) return "SAPPHIRE";
        if (v.Contains("Lenovo", StringComparison.OrdinalIgnoreCase)) return "Lenovo";
        if (v.Contains("Dell", StringComparison.OrdinalIgnoreCase)) return "Dell";
        if (v.Contains("Hewlett-Packard", StringComparison.OrdinalIgnoreCase) ||
            v.Equals("HP", StringComparison.OrdinalIgnoreCase) ||
            v.StartsWith("HP ", StringComparison.OrdinalIgnoreCase)) return "HP";
        if (v.Contains("Acer", StringComparison.OrdinalIgnoreCase)) return "Acer";
        if (v.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel";

        // Strip trailing corporate suffixes for clean display
        v = Regex.Replace(v, @",?\s*\b(Inc\.?|Corp\.?|Corporation|Co\.?,?\s*Ltd\.?|Ltd\.?|LLC|Technology|Technologies|Computer)\b\.?", "", RegexOptions.IgnoreCase).Trim(' ', ',', '.');
        return v;
    }

    private static string InferVendorFromProductName(string product)
    {
        if (Regex.IsMatch(product, @"\b(ROG|TUF|PRIME|PROART|CROSSHAIR|MAXIMUS|STRIX)\b", RegexOptions.IgnoreCase))
            return "ASUS";
        if (Regex.IsMatch(product, @"\b(MS-7[A-Z0-9]{2,}|MPG|MAG|MEG|TOMAHAWK|MORTAR|GODLIKE)\b", RegexOptions.IgnoreCase))
            return "MSI";
        if (Regex.IsMatch(product, @"\b(AORUS|UD AC|AERO [GD])\b", RegexOptions.IgnoreCase))
            return "GIGABYTE";
        if (Regex.IsMatch(product, @"\b(TAICHI|STEEL LEGEND|PHANTOM GAMING|PRO RS|PG RIPTIDE|NOVA WIFI)\b", RegexOptions.IgnoreCase))
            return "ASRock";
        return string.Empty;
    }

    private static (string cleanProduct, string modelCode) CleanProductName(string rawProduct, string normalizedVendor)
    {
        if (IsPlaceholder(rawProduct))
        {
            return (string.Empty, string.Empty);
        }

        string prod = MultiSpaceRegex.Replace(rawProduct.Trim(), " ");
        string modelCode = string.Empty;

        // Extract MSI internal model code like "(MS-7C56)" without losing it
        var msiMatch = MsiCodeRegex.Match(prod);
        if (msiMatch.Success)
        {
            modelCode = msiMatch.Groups[1].Value.ToUpperInvariant();
            prod = MsiCodeRegex.Replace(prod, "").Trim();
        }

        // Strip Gigabyte "-CF" / "-SI" OEM suffix noise if present
        if (normalizedVendor == "GIGABYTE" && prod.EndsWith("-CF", StringComparison.OrdinalIgnoreCase))
        {
            prod = prod[..^3].Trim();
        }

        return (MultiSpaceRegex.Replace(prod, " ").Trim(), modelCode);
    }

    private static string NormalizeRevision(string rawRev)
    {
        if (IsPlaceholder(rawRev))
        {
            return string.Empty;
        }

        var rev = rawRev.Trim();
        if (rev.Equals("Rev X.0x", StringComparison.OrdinalIgnoreCase) ||
            rev.Equals("Rev 1.xx", StringComparison.OrdinalIgnoreCase) ||
            rev.Equals("0.0", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return rev;
    }

    internal static string NormalizeBiosDate(string rawDate)
    {
        if (IsPlaceholder(rawDate))
        {
            return string.Empty;
        }

        var trimmed = rawDate.Trim();
        string[] formats = { "MM/dd/yyyy", "M/d/yyyy", "MM/dd/yy", "yyyy-MM-dd", "yyyy/MM/dd" };
        if (DateTime.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return trimmed;
    }
}
