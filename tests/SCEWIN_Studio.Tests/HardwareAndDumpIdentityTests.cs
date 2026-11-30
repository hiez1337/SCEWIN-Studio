using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SCEWIN_Studio.Models;
using SCEWIN_Studio.Services;
using SCEWIN_Studio.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace SCEWIN_Studio.Tests;

public class HardwareAndDumpIdentityTests
{
    private readonly ITestOutputHelper _output;

    public HardwareAndDumpIdentityTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class StubHardwareService : ISystemHardwareService
    {
        private readonly SystemHardwareInfo _info;
        public StubHardwareService(SystemHardwareInfo info) => _info = info;
        public SystemHardwareInfo GetLocalHardwareInfo() => _info;
    }

    private sealed class InMemorySettingsService : ISettingsService
    {
        public AppSettings Settings { get; } = new() { AutoScanOnStartup = false };
        public void Load() { }
        public void Save() { }
    }

    private sealed class NoOpDetector : IScewinDetector
    {
        public System.Threading.Tasks.Task<DetectionResult> AutoDetectAsync() => System.Threading.Tasks.Task.FromResult(new DetectionResult { Found = false });
        public DetectionResult ValidatePath(string exePath) => new() { Found = false };
    }

    private sealed class NoOpRunner : IScewinRunner
    {
        public bool IsAdministrator() => false;
        public System.Threading.Tasks.Task<(bool success, string output, string error)> ExportNvramAsync(string scewinPath, string outputFilePath)
            => System.Threading.Tasks.Task.FromResult((false, string.Empty, string.Empty));
        public System.Threading.Tasks.Task<(bool success, string output, string error)> ImportNvramAsync(string scewinPath, string diffFilePath)
            => System.Threading.Tasks.Task.FromResult((false, string.Empty, string.Empty));
        public void KillOrphans() { }
    }

    private sealed class NoOpDownloader : IScewinDownloader
    {
        public System.Threading.Tasks.Task<(bool success, string exePath, string message)> DownloadOrProvisionScewinAsync(
            string targetDirectory,
            IProgress<(int percentage, string status)> progress,
            System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.FromResult((false, string.Empty, string.Empty));
    }

    private static byte[] BuildSyntheticRsmb(params (byte type, byte[] formattedAfterHeader, string[] strings)[] structs)
    {
        using var body = new MemoryStream();
        ushort handle = 1;
        foreach (var (type, formatted, strings) in structs)
        {
            byte len = (byte)(4 + formatted.Length);
            body.WriteByte(type);
            body.WriteByte(len);
            body.Write(BitConverter.GetBytes(handle++), 0, 2);
            body.Write(formatted, 0, formatted.Length);

            if (strings.Length == 0)
            {
                body.WriteByte(0);
                body.WriteByte(0);
            }
            else
            {
                foreach (var s in strings)
                {
                    var bytes = Encoding.UTF8.GetBytes(s);
                    body.Write(bytes, 0, bytes.Length);
                    body.WriteByte(0);
                }
                body.WriteByte(0); // terminating double-null
            }
        }

        // End-of-table Type 127
        body.WriteByte(127);
        body.WriteByte(4);
        body.Write(BitConverter.GetBytes(handle), 0, 2);
        body.WriteByte(0);
        body.WriteByte(0);

        var tableBytes = body.ToArray();
        using var full = new MemoryStream();
        full.WriteByte(0); // Used20CallingMethod
        full.WriteByte(3); // Major
        full.WriteByte(4); // Minor
        full.WriteByte(0); // DmiRevision
        full.Write(BitConverter.GetBytes((uint)tableBytes.Length), 0, 4);
        full.Write(tableBytes, 0, tableBytes.Length);
        return full.ToArray();
    }

    [Fact]
    public void LiveSystemHardwareService_ReadsRealMachineInfo()
    {
        var svc = new SystemHardwareService();
        var hw = svc.GetLocalHardwareInfo();

        _output.WriteLine($"Source: {hw.Source}");
        _output.WriteLine($"Board: {hw.DisplayBoardName} | Detailed: {hw.DetailedBoardName}");
        _output.WriteLine($"BIOS: {hw.DetailedBios} | Vendor: {hw.BiosVendor}");
        _output.WriteLine($"CPU: {hw.CpuName}");

        Assert.NotEqual("Unknown", hw.Source);
        Assert.False(string.IsNullOrWhiteSpace(hw.DisplayBoardName));
        Assert.False(string.IsNullOrWhiteSpace(hw.BiosVersion));
    }

    [Fact]
    public void ParseSmbiosTable_ExtractsMsiBoardCodeRevisionAndBiosDate()
    {
        // Type 0: offset 0x04=vendor(1), 0x05=ver(2), 0x08=date(3)
        var t0 = new byte[] { 1, 2, 0, 0, 3 };
        // Type 2: offset 0x04=mfr(1), 0x05=prod(2), 0x06=ver(3)
        var t2 = new byte[] { 1, 2, 3 };

        var raw = BuildSyntheticRsmb(
            (0, t0, new[] { "American Megatrends International, LLC.", "1.M2", "08/13/2026" }),
            (2, t2, new[] { "Micro-Star International Co., Ltd.", "MPG B550 GAMING PLUS (MS-7C56)", "1.0" }));

        var info = SystemHardwareService.ParseSmbiosTable(raw);
        Assert.NotNull(info);
        Assert.Equal("SMBIOS", info!.Source);
        Assert.Equal("MSI", info.Manufacturer);
        Assert.Equal("MPG B550 GAMING PLUS", info.ProductName);
        Assert.Equal("MS-7C56", info.ModelCode);
        Assert.Equal("1.0", info.BoardRevision);
        Assert.Equal("MSI MPG B550 GAMING PLUS", info.DisplayBoardName);
        Assert.Equal("MSI MPG B550 GAMING PLUS (MS-7C56 · Rev 1.0)", info.DetailedBoardName);
        Assert.Equal("1.M2", info.BiosVersion);
        Assert.Equal("2026-08-13", info.BiosReleaseDate);
    }

    [Fact]
    public void ParseSmbiosTable_FallsBackPastOemPlaceholdersToType1AndOemStrings()
    {
        // Type 2 has OEM placeholders, Type 1 has real ASUS board info
        var t1 = new byte[] { 1, 2, 3 };
        var t2 = new byte[] { 1, 2, 3 };

        var raw = BuildSyntheticRsmb(
            (1, t1, new[] { "ASUSTeK COMPUTER INC.", "ROG STRIX B650E-F GAMING WIFI", "Rev 1.xx" }),
            (2, t2, new[] { "Default string", "To be filled by O.E.M.", "Default string" }));

        var info = SystemHardwareService.ParseSmbiosTable(raw);
        Assert.NotNull(info);
        Assert.Equal("ASUS", info!.Manufacturer);
        Assert.Equal("ROG STRIX B650E-F GAMING WIFI", info.ProductName);
        Assert.Equal("ASUS ROG STRIX B650E-F GAMING WIFI", info.DisplayBoardName);
        Assert.Equal(string.Empty, info.BoardRevision); // "Rev 1.xx" placeholder filtered

        // Now both Type 1 and Type 2 are placeholders -> Type 11 OEM String fallback
        var rawOemOnly = BuildSyntheticRsmb(
            (1, t1, new[] { "To be filled by O.E.M.", "System Product Name", "Default string" }),
            (2, t2, new[] { "Default string", "Type2 - Board Product Name1", "None" }),
            (11, new byte[] { 2 }, new[] { "Default string", "MINISFORUM UM790 Pro" }));

        var oemInfo = SystemHardwareService.ParseSmbiosTable(rawOemOnly);
        Assert.NotNull(oemInfo);
        Assert.Equal("MINISFORUM UM790 Pro", oemInfo!.DisplayBoardName);
    }

    [Fact]
    public void ParseSmbiosTable_HandlesGigabyteSuffixAndCorruptBuffersSafely()
    {
        var t2 = new byte[] { 1, 2, 3 };
        var raw = BuildSyntheticRsmb(
            (2, t2, new[] { "Gigabyte Technology Co., Ltd.", "B650 AORUS ELITE AX-CF", "x.x" }));

        var info = SystemHardwareService.ParseSmbiosTable(raw);
        Assert.NotNull(info);
        Assert.Equal("GIGABYTE", info!.Manufacturer);
        Assert.Equal("B650 AORUS ELITE AX", info.ProductName);
        Assert.Equal(string.Empty, info.BoardRevision);

        Assert.Null(SystemHardwareService.ParseSmbiosTable(Array.Empty<byte>()));
        Assert.Null(SystemHardwareService.ParseSmbiosTable(new byte[20]));
    }

    [Fact]
    public void DumpBoardIdentifier_IdentifiesRealTestDataMsiAm4Ddr4()
    {
        var dumpPath = Path.Combine(AppContext.BaseDirectory, "TestData", "nvramBEFORE.txt");
        if (!File.Exists(dumpPath))
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SCEWIN_Studio.sln")))
                dir = dir.Parent;
            dumpPath = Path.Combine(dir!.FullName, "tests", "SCEWIN_Studio.Tests", "TestData", "nvramBEFORE.txt");
        }

        var parser = new ScewinParser();
        var dump = parser.Parse(File.ReadAllText(dumpPath), dumpPath);

        Assert.Equal(DumpIdentitySource.TokenFingerprint, dump.BoardIdentity.Source);
        Assert.Equal("MSI", dump.BoardIdentity.DetectedVendor);
        Assert.Equal("AMD AM4", dump.BoardIdentity.DetectedPlatform);
        Assert.Equal("DDR4", dump.BoardIdentity.DetectedMemoryType);
        Assert.Equal("MSI · AMD AM4 (DDR4)", dump.BoardIdentity.GetFingerprintLabel());
    }

    [Fact]
    public void DumpBoardIdentifier_IdentifiesAsrockIntelDdr4WithTokenBiosVersion_WithoutPcieMsiFalsePositive()
    {
        const string asrockIntelDump = """
            // Script File Name : nvram.txt
            // AMISCE Utility. Ver 5.05.01.0002
            HIICrc32= 5550EBDF

            Setup Question	= BIOS Major Version
            Help String	= BIOS Major Version
            Token	=09
            Offset	=02
            Width	=01
            Value	=<1>

            Setup Question	= BIOS Minor Version
            Help String	= BIOS Minor Version
            Token	=0A
            Offset	=03
            Width	=01
            Value	=<60>

            Setup Question	= ASRock Timing Optimization
            Help String	= Enable/Disable ASRock Timing Optimization.
            Token	=10
            Offset	=10
            Width	=01
            Options	=*[00]Disabled
                     [01]Enabled

            Setup Question	= {a1# All Core
            Help String	= Intel(R) Turbo Ratio
            Token	=11
            Offset	=11
            Width	=01
            Value	=<44>

            Setup Question	= PCH PCIe MSI Enable
            Help String	= Enable PCIe MSI on Intel PCH
            Token	=12
            Offset	=12
            Width	=01
            Options	=*[01]Enabled

            Setup Question	= Thermal Velocity Boost
            Help String	= Intel Thermal Velocity Boost and Ring Ratio
            Token	=13
            Offset	=13
            Width	=01
            Options	=*[01]Enabled

            Setup Question	= DRAM Frequency
            Help String	= Select DDR4 frequency
            Token	=14
            Offset	=14
            Width	=01
            Options	=*[00]DDR4-3200
                     [01]DDR4-3600
            """;

        var dump = new ScewinParser().Parse(asrockIntelDump, "nvram_asrock.txt");
        Assert.Equal("ASRock", dump.BoardIdentity.DetectedVendor);
        Assert.Equal("Intel", dump.BoardIdentity.DetectedPlatform);
        Assert.Equal("DDR4", dump.BoardIdentity.DetectedMemoryType);
        Assert.Equal("1.60", dump.BoardIdentity.TokenBiosVersion);
        Assert.Equal("ASRock · Intel (DDR4) (BIOS 1.60)", dump.BoardIdentity.GetComparisonTag());
    }

    [Fact]
    public void DumpBoardIdentifier_IdentifiesAm5Ddr5Prom21WithoutInventingVendor()
    {
        const string am5Dump = """
            // Script File Name : nvram.txt
            // AMISCE Utility. Ver 5.05.01.0002
            HIICrc32= 49917270

            Setup Question	= Curve Optimizer
            Help String	= Precision Boost Overdrive for Raphael AM5
            Token	=01
            Offset	=01
            Width	=01
            Options	=*[00]Disable

            Setup Question	= PROM21 PCIe Lanes
            Help String	= Configure PROM21 chipset lanes
            Token	=02
            Offset	=02
            Width	=01
            Options	=*[00]Auto

            Setup Question	= DRAM PDA Enumerate ID Programming Mode
            Help String	= DDR5 EXPO timing setup (replaces legacy DDR4 flow)
            Token	=03
            Offset	=03
            Width	=01
            Options	=*[00]Auto
            """;

        var dump = new ScewinParser().Parse(am5Dump, "nvram_am5.txt");
        Assert.Equal(string.Empty, dump.BoardIdentity.DetectedVendor);
        Assert.Equal("AMD AM5", dump.BoardIdentity.DetectedPlatform);
        Assert.Equal("DDR5", dump.BoardIdentity.DetectedMemoryType);
        Assert.Equal("PROM21", dump.BoardIdentity.DetectedChipsetHint);
        Assert.Equal("AMD AM5 (DDR5) · PROM21", dump.BoardIdentity.GetFingerprintLabel());
    }

    [Fact]
    public void MetadataComments_RoundTripThroughFilePrependParseAndFullBackup()
    {
        var hw = new SystemHardwareInfo
        {
            Manufacturer = "MSI",
            ProductName = "MPG B550 GAMING PLUS",
            ModelCode = "MS-7C56",
            BoardRevision = "1.0",
            BiosVersion = "1.M2",
            BiosReleaseDate = "2026-08-13",
            CpuName = "AMD Ryzen 7 5800X3D",
            Source = "SMBIOS"
        };

        var tmp = Path.Combine(Path.GetTempPath(), $"scewin_meta_test_{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(tmp, """
                // Script File Name : nvram.txt
                // AMISCE Utility. Ver 5.05.01.0002
                HIICrc32= 8F23D09B

                Setup Question	= Re-Size BAR Support
                Token	=10
                Offset	=10
                Width	=01
                Options	=*[01]Enabled
                """);

            Assert.True(DumpBoardIdentifier.TryPrependMetadataToFile(tmp, hw));
            // Calling twice must be idempotent
            Assert.True(DumpBoardIdentifier.TryPrependMetadataToFile(tmp, hw));

            var parser = new ScewinParser();
            var parsed = parser.Parse(File.ReadAllText(tmp), tmp);

            Assert.Equal(DumpIdentitySource.ExactMetadata, parsed.BoardIdentity.Source);
            Assert.Equal("MSI MPG B550 GAMING PLUS (MS-7C56 · Rev 1.0)", parsed.BoardIdentity.BoardName);
            Assert.Equal("1.0", parsed.BoardIdentity.BoardRevision);
            Assert.Equal("1.M2", parsed.BoardIdentity.BiosVersion);
            Assert.Equal("2026-08-13", parsed.BoardIdentity.BiosReleaseDate);
            Assert.Equal("AMD Ryzen 7 5800X3D", parsed.BoardIdentity.CpuName);

            // Full backup script preserves metadata too
            var backupScript = parser.GenerateFullScript(parsed);
            var reparsedBackup = parser.Parse(backupScript, "backup.txt");
            Assert.Equal(DumpIdentitySource.ExactMetadata, reparsedBackup.BoardIdentity.Source);
            Assert.Equal(parsed.BoardIdentity.BoardName, reparsedBackup.BoardIdentity.BoardName);
            Assert.Equal("1.M2", reparsedBackup.BoardIdentity.BiosVersion);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void MainViewModel_DistinguishesExternalDumpFromLocalBoard_AndMatchesKnownCrc32()
    {
        var localHw = new SystemHardwareInfo
        {
            Manufacturer = "MSI",
            ProductName = "MPG B550 GAMING PLUS",
            ModelCode = "MS-7C56",
            BoardRevision = "1.0",
            BiosVersion = "1.M2",
            BiosReleaseDate = "2026-08-13",
            CpuName = "AMD Ryzen 7 5800X3D",
            Source = "SMBIOS"
        };

        var settingsSvc = new InMemorySettingsService();
        settingsSvc.Settings.KnownBoardsByCrc32["8F23D09B"] = KnownBoardProfile.FromHardware(localHw);

        var parser = new ScewinParser();
        using var vm = new MainViewModel(
            parser,
            new NoOpDetector(),
            new NoOpRunner(),
            settingsSvc,
            new NoOpDownloader(),
            LocalizationService.Instance,
            new DumpComparer(),
            new StubHardwareService(localHw));

        vm.L10n.CurrentLanguage = "ru-RU";
        vm.UpdateMotherboardSummary();

        // 1. No dump loaded -> local board
        Assert.Contains("MSI MPG B550 GAMING PLUS", vm.MotherboardSummary);
        Assert.Contains("BIOS 1.M2", vm.MotherboardSummary);

        // 2. External dump loaded -> does NOT falsely claim local MSI B550!
        var externalDump = parser.Parse("""
            HIICrc32= 5550EBDF
            Setup Question	= BIOS Major Version
            Token	=09
            Offset	=02
            Width	=01
            Value	=<1>
            Setup Question	= BIOS Minor Version
            Token	=0A
            Offset	=03
            Width	=01
            Value	=<60>
            Setup Question	= ASRock Timing Optimization
            Token	=10
            Offset	=10
            Width	=01
            Options	=*[01]Enabled
            Setup Question	= PCH Thermal Velocity Boost
            Help String	= Intel DDR4
            Token	=11
            Offset	=11
            Width	=01
            Options	=*[01]Enabled
            """, "friend_asrock.txt");

        vm.SetCurrentDump(externalDump);
        Assert.DoesNotContain("MPG B550", vm.MotherboardSummary);
        Assert.Contains("ASRock", vm.MotherboardSummary);
        Assert.Contains("Intel (DDR4)", vm.MotherboardSummary);
        Assert.Contains("BIOS 1.60", vm.MotherboardSummary);
        Assert.Contains("5550EBDF", vm.MotherboardSummary);
        Assert.Contains("MSI MPG B550 GAMING PLUS", vm.MotherboardToolTip); // Local PC still shown in tooltip
        Assert.Contains("ASRock · Intel (DDR4)", vm.ComparisonDumpAInfo);

        // 3. Local CRC32 dump loaded -> resolves exact local board name!
        var localDump = parser.Parse("""
            HIICrc32= 8F23D09B
            Setup Question	= A-XMP
            Token	=10
            Offset	=10
            Width	=01
            Options	=*[01]Profile 1
            """, "local_nvram.txt");

        vm.SetCurrentDump(localDump);
        Assert.Equal(DumpIdentitySource.LocalCrcMatch, localDump.BoardIdentity.Source);
        Assert.Contains("MSI MPG B550 GAMING PLUS", vm.MotherboardSummary);
        Assert.Contains("BIOS 1.M2", vm.MotherboardSummary);
        Assert.Contains("8F23D09B", vm.MotherboardSummary);
    }

    [Fact]
    public void OptionalRealExternalDumps_IfPresentLocally_FingerprintAccurately()
    {
        var parser = new ScewinParser();
        var file5 = @"F:\Downloads\Telegram Desktop\nvram (5).txt";
        var file6 = @"F:\Downloads\Telegram Desktop\nvram (6).txt";

        if (File.Exists(file5))
        {
            var d5 = parser.Parse(File.ReadAllText(file5), file5);
            _output.WriteLine($"nvram (5).txt => {d5.BoardIdentity.GetComparisonTag()} | Source={d5.BoardIdentity.Source} | CRC={d5.HiiCrc32}");
            Assert.Equal("ASRock", d5.BoardIdentity.DetectedVendor);
            Assert.Equal("Intel", d5.BoardIdentity.DetectedPlatform);
            Assert.Equal("DDR4", d5.BoardIdentity.DetectedMemoryType);
            Assert.Equal("1.60", d5.BoardIdentity.TokenBiosVersion);
        }

        if (File.Exists(file6))
        {
            var d6 = parser.Parse(File.ReadAllText(file6), file6);
            _output.WriteLine($"nvram (6).txt => {d6.BoardIdentity.GetComparisonTag()} | Source={d6.BoardIdentity.Source} | CRC={d6.HiiCrc32}");
            Assert.Equal("AMD AM5", d6.BoardIdentity.DetectedPlatform);
            Assert.Equal("DDR5", d6.BoardIdentity.DetectedMemoryType);
            Assert.Equal("PROM21", d6.BoardIdentity.DetectedChipsetHint);
        }
    }
}
