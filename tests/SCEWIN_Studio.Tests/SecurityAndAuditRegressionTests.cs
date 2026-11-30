using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SCEWIN_Studio.Collections;
using SCEWIN_Studio.Models;
using SCEWIN_Studio.Services;
using SCEWIN_Studio.ViewModels;
using Xunit;

namespace SCEWIN_Studio.Tests;

public class SecurityAndAuditRegressionTests
{
    private readonly ScewinParser _parser = new();
    private readonly DumpComparer _comparer = new();

    [Fact]
    public void GenerateFullScript_WritesOriginalValues_NotPendingModifications()
    {
        const string dumpText = @"// AMISCE Utility. Ver 5.05.01.0002
HIICrc32= 11223344

Setup Question	= Global C-state Control
Token	=05
Offset	=13
Width	=01
Options	=[00]Disabled
         *[01]Enabled

Setup Question	= PPT Limit
Token	=A1
Offset	=20
Width	=04
Value	=<142>
";
        var dump = _parser.Parse(dumpText);

        // User modifies both tokens
        dump.Tokens[0].CurrentOption = dump.Tokens[0].Options.First(o => o.ValueHex == "00");
        dump.Tokens[1].CustomNumericValue = "200";

        // Full backup script MUST preserve ORIGINAL pre-modification values
        var backup = _parser.GenerateFullScript(dump);
        Assert.Contains("// AMISCE Utility. Ver 5.05.01.0002", backup);
        Assert.DoesNotContain("Ver Ver", backup);
        Assert.Contains("*[01]Enabled", backup);
        Assert.DoesNotContain("*[00]Disabled", backup);
        Assert.Contains("Value\t=<142>", backup);
        Assert.DoesNotContain("Value\t=<200>", backup);

        // Diff script MUST contain the NEW modified values
        var diff = _parser.GenerateDiffScript(dump, dump.Tokens);
        Assert.Contains("*[00]Disabled", diff);
        Assert.Contains("Value\t=<200>", diff);
    }

    [Fact]
    public void PendingDiffs_DuplicateTokenIds_TrackedIndependentlyByReference()
    {
        const string dumpText = @"HIICrc32= AABBCCDD

Setup Question	= Setting One
Token	=10
Offset	=20
Width	=01
Options	=*[00]Disabled
         [01]Enabled

Setup Question	= Setting Two
Token	=10
Offset	=99
Width	=01
Options	=*[00]Disabled
         [01]Enabled
";
        var dump = _parser.Parse(dumpText);
        var tempSettings = Path.Combine(Path.GetTempPath(), $"scewin_settings_{Guid.NewGuid():N}.json");
        try
        {
            using var vm = new MainViewModel(
                _parser,
                new ScewinDetector(),
                new ScewinRunner(),
                new SettingsService(tempSettings),
                new ScewinDownloader(),
                new LocalizationService());

            vm.SetCurrentDump(dump);

            // Modify both tokens that share TokenId = "10"
            dump.Tokens[0].CurrentOption = dump.Tokens[0].Options[1];
            dump.Tokens[1].CurrentOption = dump.Tokens[1].Options[1];

            Assert.Equal(2, vm.PendingDiffs.Count);
            Assert.Contains(vm.PendingDiffs, d => ReferenceEquals(d.TokenRef, dump.Tokens[0]));
            Assert.Contains(vm.PendingDiffs, d => ReferenceEquals(d.TokenRef, dump.Tokens[1]));

            // Reverting first token must keep second token in PendingDiffs
            dump.Tokens[0].Reset();
            Assert.Single(vm.PendingDiffs);
            Assert.Same(dump.Tokens[1], vm.PendingDiffs[0].TokenRef);
        }
        finally
        {
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
        }
    }

    [Fact]
    public void ScewinDiffItem_NotifiesPropertyChanged_WhenNewValueUpdated()
    {
        var dump = _parser.Parse(@"HIICrc32= 12345678
Setup Question	= PPT Limit
Token	=A1
Offset	=20
Width	=04
Value	=100
");
        var tempSettings = Path.Combine(Path.GetTempPath(), $"scewin_settings_{Guid.NewGuid():N}.json");
        try
        {
            using var vm = new MainViewModel(
                _parser,
                new ScewinDetector(),
                new ScewinRunner(),
                new SettingsService(tempSettings),
                new ScewinDownloader(),
                new LocalizationService());

            vm.SetCurrentDump(dump);
            dump.Tokens[0].CustomNumericValue = "120";
            Assert.Single(vm.PendingDiffs);

            var diffItem = vm.PendingDiffs[0];
            var changedProps = new List<string?>();
            diffItem.PropertyChanged += (s, e) => changedProps.Add(e.PropertyName);

            dump.Tokens[0].CustomNumericValue = "150";
            Assert.Equal("150", diffItem.NewValue);
            Assert.Contains(nameof(ScewinDiffItem.NewValue), changedProps);
        }
        finally
        {
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
        }
    }

    [Fact]
    public void ScewinToken_CommitChanges_ClearsIsModifiedAndNotifiesUi()
    {
        var dump = _parser.Parse(@"HIICrc32= 12345678
Setup Question	= LAN Power Enable
Token	=05
Offset	=13
Width	=01
Options	=*[00]Disabled
         [01]Enabled
");
        var token = dump.Tokens[0];
        token.CurrentOption = token.Options[1];
        Assert.True(token.IsModified);

        var changedProps = new List<string?>();
        token.PropertyChanged += (s, e) => changedProps.Add(e.PropertyName);

        token.CommitChanges();

        Assert.False(token.IsModified);
        Assert.Equal("Enabled", token.OriginalDisplayValue);
        Assert.Contains(nameof(ScewinToken.IsModified), changedProps);
        Assert.Contains(nameof(ScewinToken.OriginalDisplayValue), changedProps);
    }

    [Fact]
    public void ScewinToken_IsBinaryToggle_DoesNotFalseMatchSubstringOnOrOff()
    {
        var nonBinary = new ScewinToken
        {
            Question = "PCIe Slot Mode",
            Options = new List<ScewinOption>
            {
                new() { ValueHex = "00", DisplayText = "Disabled" },
                new() { ValueHex = "01", DisplayText = "Configuration" }
            }
        };
        nonBinary.OriginalOption = nonBinary.Options[0];
        nonBinary.CurrentOption = nonBinary.Options[0];

        Assert.False(nonBinary.IsBinaryToggle);

        var offsetOption = new ScewinToken
        {
            Question = "Voltage Mode",
            Options = new List<ScewinOption>
            {
                new() { ValueHex = "00", DisplayText = "Offset" },
                new() { ValueHex = "01", DisplayText = "Override" }
            }
        };
        offsetOption.OriginalOption = offsetOption.Options[0];
        offsetOption.CurrentOption = offsetOption.Options[0];

        Assert.False(offsetOption.IsBinaryToggle);

        var trueBinaryOnOff = new ScewinToken
        {
            Question = "LED Control",
            Options = new List<ScewinOption>
            {
                new() { ValueHex = "00", DisplayText = "Off" },
                new() { ValueHex = "01", DisplayText = "On" }
            }
        };
        trueBinaryOnOff.OriginalOption = trueBinaryOnOff.Options[0];
        trueBinaryOnOff.CurrentOption = trueBinaryOnOff.Options[0];

        Assert.True(trueBinaryOnOff.IsBinaryToggle);
        Assert.False(trueBinaryOnOff.IsChecked);
        trueBinaryOnOff.IsChecked = true;
        Assert.Equal("01", trueBinaryOnOff.CurrentOption!.ValueHex);
        Assert.True(trueBinaryOnOff.IsChecked);
    }

    [Fact]
    public void ScewinToken_IsNumericStepper_RemainsTrueWhileClearingInputAndGuardsOverflow()
    {
        var token = new ScewinToken
        {
            Question = "tCL",
            OriginalNumericValue = "16",
            CustomNumericValue = "16"
        };

        Assert.True(token.IsNumericStepper);

        // User clears TextBox mid-edit
        token.CustomNumericValue = "";
        Assert.True(token.IsNumericStepper);

        // Overflow guard at int.MaxValue
        token.CustomNumericValue = int.MaxValue.ToString();
        token.IncrementNumeric();
        Assert.Equal(int.MaxValue.ToString(), token.CustomNumericValue);
    }

    [Fact]
    public void DumpComparer_DistinguishesHexAndDecimalNumericValues()
    {
        var dumpA = _parser.Parse(@"Setup Question	= Test Hex vs Dec
Token	=01
Offset	=10
Width	=01
Value	=0x10

Setup Question	= Test Hex Equals Dec
Token	=02
Offset	=11
Width	=01
Value	=0x10

Setup Question	= Test Zero Equivalence
Token	=03
Offset	=12
Width	=01
Value	=0x0
");

        var dumpB = _parser.Parse(@"Setup Question	= Test Hex vs Dec
Token	=01
Offset	=10
Width	=01
Value	=10

Setup Question	= Test Hex Equals Dec
Token	=02
Offset	=11
Width	=01
Value	=16

Setup Question	= Test Zero Equivalence
Token	=03
Offset	=12
Width	=01
Value	=0
");

        var results = _comparer.Compare(dumpA, dumpB);

        var hexVsDec = results.Single(r => r.Question == "Test Hex vs Dec");
        Assert.Equal(ComparisonStatus.Different, hexVsDec.Status);

        var hexEqualsDec = results.Single(r => r.Question == "Test Hex Equals Dec");
        Assert.Equal(ComparisonStatus.Equal, hexEqualsDec.Status);

        var zeroEq = results.Single(r => r.Question == "Test Zero Equivalence");
        Assert.Equal(ComparisonStatus.Equal, zeroEq.Status);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("C:\\temp\\dump.txt\" /i \"evil.txt", false)]
    [InlineData("C:\\temp\\dump\r\n.txt", false)]
    [InlineData("C:\\temp\\dump\0.txt", false)]
    [InlineData("C:\\temp\\valid_dump.txt", true)]
    public void ScewinRunner_TryValidateScriptPath_BlocksInjectionAndInvalidPaths(string path, bool expectedValid)
    {
        bool ok = ScewinRunner.TryValidateScriptPath(path, out _, out _);
        Assert.Equal(expectedValid, ok);
    }

    [Fact]
    public async Task ScewinRunner_RejectsInjectedOutputPathBeforeProcessLaunch()
    {
        var runner = new ScewinRunner();
        var (success, _, error) = await runner.ExportNvramAsync(@"C:\fake\SCEWIN_64.exe", "dump.txt\" /i \"evil.txt");
        Assert.False(success);
        Assert.Contains("invalid", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("=cmd|' /C calc'!A0", "\"'=cmd|' /C calc'!A0\"")]
    [InlineData("+1+1", "\"'+1+1\"")]
    [InlineData("@SUM(1+1)", "\"'@SUM(1+1)\"")]
    [InlineData("-cmd|' /C calc'!A0", "\"'-cmd|' /C calc'!A0\"")]
    [InlineData("\t=1+1", "\"'\t=1+1\"")]
    [InlineData("-30", "\"-30\"")]
    [InlineData("Normal \"Quoted\" Text", "\"Normal \"\"Quoted\"\" Text\"")]
    [InlineData(null, "\"\"")]
    public void MainViewModel_EscapeCsvField_NeutralizesFormulaInjection(string? input, string expected)
    {
        Assert.Equal(expected, MainViewModel.EscapeCsvField(input));
    }

    [Fact]
    public void MainViewModel_Dispose_UnsubscribesFromLocalizationAndTokenEvents()
    {
        var l10n = new LocalizationService();
        var tempSettings = Path.Combine(Path.GetTempPath(), $"scewin_settings_{Guid.NewGuid():N}.json");
        try
        {
            var dump = _parser.Parse(@"HIICrc32= 12345678
Setup Question	= LAN Power Enable
Token	=05
Offset	=13
Width	=01
Options	=*[00]Disabled
         [01]Enabled
");
            var vm = new MainViewModel(
                _parser,
                new ScewinDetector(),
                new ScewinRunner(),
                new SettingsService(tempSettings),
                new ScewinDownloader(),
                l10n);

            vm.SetCurrentDump(dump);

            int vmPropChanges = 0;
            vm.PropertyChanged += (s, e) => vmPropChanges++;

            vm.Dispose();

            // Changing language on shared LocalizationService must NOT notify disposed ViewModel
            l10n.CurrentLanguage = "en-US";
            Assert.Equal(0, vmPropChanges);

            // Modifying token from old dump must NOT trigger OnTokenModified on disposed ViewModel
            dump.Tokens[0].CurrentOption = dump.Tokens[0].Options[1];
            Assert.Empty(vm.PendingDiffs);
        }
        finally
        {
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
        }
    }

    [Fact]
    public void MainViewModel_ManualInvalidScewinPath_ClearsReadyFlags()
    {
        var tempSettings = Path.Combine(Path.GetTempPath(), $"scewin_settings_{Guid.NewGuid():N}.json");
        try
        {
            using var vm = new MainViewModel(
                _parser,
                new ScewinDetector(),
                new ScewinRunner(),
                new SettingsService(tempSettings),
                new ScewinDownloader(),
                new LocalizationService());

            vm.IsScewinReady = true;
            vm.IsDriversReady = true;

            vm.ScewinPath = @"C:\nonexistent\invalid_file.txt";
            Assert.False(vm.IsScewinReady);
            Assert.False(vm.IsDriversReady);
        }
        finally
        {
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
        }
    }

    [Fact]
    public void ObservableRangeCollection_AddRange_SelfReference_DoesNotThrow()
    {
        var col = new ObservableRangeCollection<string>(new[] { "A", "B" });
        col.AddRange(col);
        Assert.Equal(new[] { "A", "B", "A", "B" }, col);
    }

    [Fact]
    public void SettingsService_AtomicSave_RoundtripsAndLeavesNoTempFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scewin_cfg_{Guid.NewGuid():N}");
        var cfgPath = Path.Combine(tempDir, "settings.json");
        try
        {
            var svc = new SettingsService(cfgPath);
            svc.Settings.Language = "en-US";
            svc.Settings.ScewinExePath = @"C:\Tools\SCEWIN_64.exe";
            svc.Save();

            var reloaded = new SettingsService(cfgPath);
            Assert.Equal("en-US", reloaded.Settings.Language);
            Assert.Equal(@"C:\Tools\SCEWIN_64.exe", reloaded.Settings.ScewinExePath);
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void LocalizationService_AndParser_HandleNullInputsSafely()
    {
        var l10n = new LocalizationService();
        Assert.Equal(string.Empty, l10n[null!]);

        var prevLang = l10n.CurrentLanguage;
        l10n.CurrentLanguage = null!;
        Assert.Equal(prevLang, l10n.CurrentLanguage);

        var dump = _parser.Parse(null!);
        Assert.NotNull(dump);
        Assert.Empty(dump.Tokens);
    }

    [Fact]
    public void ScewinDetector_ValidatePath_RejectsNonExeAndInvalidChars()
    {
        var detector = new ScewinDetector();
        Assert.False(detector.ValidatePath("C:\\bad|path\\file.exe").Found);

        var tempTxt = Path.Combine(Path.GetTempPath(), $"not_exe_{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(tempTxt, "not an exe");
            var res = detector.ValidatePath(tempTxt);
            Assert.False(res.Found);
        }
        finally
        {
            if (File.Exists(tempTxt)) File.Delete(tempTxt);
        }
    }

    [Fact]
    public void Parser_AssignsOccurrenceCounts_And_ApplyToAllOccurrencesSyncsCompatibleSiblings()
    {
        const string dumpText = @"HIICrc32= 12345678

Setup Question	= Re-Size BAR Support
Token	=2BE7
Offset	=188
Width	=01
Options	=*[00]Disabled
         [01]Enabled

Setup Question	= Global C-state Control
Token	=12
Offset	=24
Width	=01
Options	=[00]Disabled
         *[01]Enabled

Setup Question	= Global C-state Control
Token	=2A1B
Offset	=4D1
Width	=01
Options	=[00]Disabled
         *[01]Enabled

Setup Question	= Global C-state Control
Token	=2AD8
Offset	=617
Width	=01
Value	=1
";
        var dump = _parser.Parse(dumpText);
        var rebar = dump.Tokens[0];
        Assert.True(rebar.IsSingleOccurrence);
        Assert.Equal("1×", rebar.OccurrenceBadgeText);

        var c1 = dump.Tokens[1];
        var c2 = dump.Tokens[2];
        var c3Numeric = dump.Tokens[3];

        Assert.True(c1.HasMultipleOccurrences);
        Assert.Equal(3, c1.OccurrenceCount);
        Assert.Equal(1, c1.OccurrenceIndex);
        Assert.Equal("×3 (#1/3)", c1.OccurrenceBadgeText);
        Assert.Equal(2, c2.OccurrenceIndex);
        Assert.Equal(3, c3Numeric.OccurrenceIndex);

        var tempSettings = Path.Combine(Path.GetTempPath(), $"scewin_sync_{Guid.NewGuid():N}.json");
        try
        {
            using var vm = new MainViewModel(
                _parser,
                new ScewinDetector(),
                new ScewinRunner(),
                new SettingsService(tempSettings),
                new ScewinDownloader(),
                new LocalizationService());

            vm.SetCurrentDump(dump);

            // Modify first Global C-state Control to Disabled and sync to all compatible copies
            c1.CurrentOption = c1.Options[0];
            int updated = vm.ApplyToAllOccurrencesWithCount(c1);

            // c2 (compatible Options) is updated; c3Numeric (incompatible Value) is untouched
            Assert.Equal(1, updated);
            Assert.Equal("Disabled", c2.CurrentDisplayValue);
            Assert.Equal("1", c3Numeric.CurrentDisplayValue);
            Assert.Equal(2, vm.PendingDiffs.Count);

            // ShowAllOccurrences filters RawTokens to all 3 occurrences and requests navigation
            string? navigatedTo = null;
            vm.NavigateRequested += tab => navigatedTo = tab;
            vm.ShowAllOccurrencesCommand.Execute(c1);

            Assert.Equal("RawTokens", navigatedTo);
            Assert.Equal(3, vm.FilteredRawTokens.Count);
        }
        finally
        {
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
        }
    }
}
