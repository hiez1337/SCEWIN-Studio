using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SCEWIN_Studio.Collections;
using SCEWIN_Studio.Models;
using SCEWIN_Studio.Services;

namespace SCEWIN_Studio.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IScewinParser _parser;
    private readonly IScewinDetector _detector;
    private readonly IScewinRunner _runner;
    private readonly ISettingsService _settingsService;
    private readonly IScewinDownloader _downloader;
    private readonly IDumpComparer _dumpComparer;
    private readonly ISystemHardwareService _hardwareService;
    private volatile bool _disposed;
    private int _loadingOperationsCount;
    private bool _isApplyingDetectionResult;

    public ILocalizationService L10n { get; }

    public event Action<string>? NavigateRequested;

    [ObservableProperty]
    private ScewinDump? _currentDump;

    [ObservableProperty]
    private string _scewinPath = string.Empty;

    [ObservableProperty]
    private bool _isScewinReady;

    [ObservableProperty]
    private bool _isDriversReady;

    [ObservableProperty]
    private string _scewinDetails = string.Empty;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _loadingMessage = string.Empty;

    [ObservableProperty]
    private string _currentNavView = "Dashboard";

    [ObservableProperty]
    private SystemHardwareInfo _localHardware = new();

    [ObservableProperty]
    private string _motherboardSummary = "Системная плата (UEFI BIOS)";

    [ObservableProperty]
    private string _motherboardToolTip = string.Empty;

    [ObservableProperty]
    private string _navSearchQuery = string.Empty;

    public bool IsDumpLoaded => CurrentDump != null;
    public bool IsAdmin => _runner.IsAdministrator();

    public ObservableCollection<ScewinDiffItem> PendingDiffs { get; } = new();

    public int ModifiedCount => PendingDiffs.Count;
    public bool HasModifiedItems => PendingDiffs.Count > 0;

    // Dual Dump Comparison properties
    [ObservableProperty]
    private ScewinDump? _comparisonDumpA;

    [ObservableProperty]
    private string _comparisonDumpAPath = string.Empty;

    [ObservableProperty]
    private string _comparisonDumpAInfo = "Дамп не выбран";

    [ObservableProperty]
    private ScewinDump? _comparisonDumpB;

    [ObservableProperty]
    private string _comparisonDumpBPath = string.Empty;

    [ObservableProperty]
    private string _comparisonDumpBInfo = "Дамп не выбран";

    [ObservableProperty]
    private string _comparisonFilter = "All"; // All, Different, Equal, OnlyA, OnlyB

    [ObservableProperty]
    private string _comparisonSearchQuery = string.Empty;

    [ObservableProperty]
    private int _totalComparedCount;

    [ObservableProperty]
    private int _differentCount;

    [ObservableProperty]
    private int _equalCount;

    [ObservableProperty]
    private int _onlyInACount;

    [ObservableProperty]
    private int _onlyInBCount;

    public bool HasComparisonResults => TotalComparedCount > 0;
    public bool CanRunComparison => ComparisonDumpA != null && ComparisonDumpB != null;

    public ObservableRangeCollection<DumpComparisonItem> AllComparisonItems { get; } = new();
    public ObservableRangeCollection<DumpComparisonItem> FilteredComparisonItems { get; } = new();

    partial void OnComparisonDumpAChanged(ScewinDump? value)
    {
        ClearComparisonResults();
        UpdateComparisonDumpAInfo();
        OnPropertyChanged(nameof(CanRunComparison));
    }

    partial void OnComparisonDumpAPathChanged(string value) => UpdateComparisonDumpAInfo();

    partial void OnComparisonDumpBChanged(ScewinDump? value)
    {
        ClearComparisonResults();
        UpdateComparisonDumpBInfo();
        OnPropertyChanged(nameof(CanRunComparison));
    }

    partial void OnComparisonDumpBPathChanged(string value) => UpdateComparisonDumpBInfo();

    private void ClearComparisonResults()
    {
        if (TotalComparedCount == 0 && AllComparisonItems.Count == 0 && FilteredComparisonItems.Count == 0)
            return;

        TotalComparedCount = 0;
        DifferentCount = 0;
        EqualCount = 0;
        OnlyInACount = 0;
        OnlyInBCount = 0;
        AllComparisonItems.ReplaceRange(Array.Empty<DumpComparisonItem>());
        FilteredComparisonItems.ReplaceRange(Array.Empty<DumpComparisonItem>());
        OnPropertyChanged(nameof(HasComparisonResults));
    }

    partial void OnComparisonFilterChanged(string value) => UpdateComparisonFilter(immediate: true);
    partial void OnComparisonSearchQueryChanged(string value) => TriggerComparisonFilterDebounced();

    partial void OnCurrentDumpChanged(ScewinDump? value)
    {
        OnPropertyChanged(nameof(IsDumpLoaded));
        OnPropertyChanged(nameof(StatusHeader));
        UpdateMotherboardSummary();
    }

    private DetectionResult? _lastDetectionResult;

    partial void OnScewinPathChanged(string value)
    {
        if (_isApplyingDetectionResult) return;

        if (string.IsNullOrWhiteSpace(value))
        {
            _lastDetectionResult = null;
            IsScewinReady = false;
            IsDriversReady = false;
            ScewinDetails = string.Empty;
            return;
        }

        var res = _detector.ValidatePath(value);
        _lastDetectionResult = res;
        IsScewinReady = res.Found;
        IsDriversReady = res.DriversReady;
        ScewinDetails = FormatScewinDetails(res);
        if (res.Found)
        {
            _settingsService.Settings.ScewinExePath = res.ExePath;
            _settingsService.Save();
        }
    }

    private string FormatScewinDetails(DetectionResult res)
    {
        if (!res.Found)
        {
            return L10n.IsRussian ? "Файл SCEWIN_64.exe не найден или недопустим" : res.Details;
        }

        var statusText = res.DriversReady
            ? L10n["Status_DriversReady"]
            : L10n["Status_DriversMissing"];

        if (!string.IsNullOrWhiteSpace(res.Version) &&
            !string.Equals(res.Version, "Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return $"{statusText} (v{res.Version})";
        }

        return statusText;
    }

    partial void OnNavSearchQueryChanged(string value)
    {
        RawSearchQuery = value;
    }

    // High-performance collections for sections using ObservableRangeCollection
    public ObservableRangeCollection<ScewinToken> AspmTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> OverclockingTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> MemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> PrimaryCbsMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> MsiOverlayMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> PbsDuplicateMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> GeneralMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> CpuTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> CoolingPowerTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> SystemDevicesTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> AllTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> QuickTweakTokens { get; } = new();

    public bool HasPrimaryCbsTokens => PrimaryCbsMemoryTokens.Count > 0;
    public bool HasMsiOverlayTokens => MsiOverlayMemoryTokens.Count > 0;
    public bool HasPbsDuplicateTokens => PbsDuplicateMemoryTokens.Count > 0;
    public bool HasGeneralMemoryTokens => GeneralMemoryTokens.Count > 0;

    // SubCategory filters and filtered collections for views
    [ObservableProperty]
    private string _overclockingSubCategory = "All";

    [ObservableProperty]
    private string _cpuPowerSubCategory = "All";

    [ObservableProperty]
    private string _pcieSubCategory = "All";

    [ObservableProperty]
    private string _memorySubCategory = "All";

    [ObservableProperty]
    private string _memoryTierFilter = "All"; // All, Tier1Cbs, Tier2Msi, Tier3Pbs, General

    [ObservableProperty]
    private string _coolingPowerSubCategory = "All";

    [ObservableProperty]
    private string _systemDevicesSubCategory = "All";

    public ObservableRangeCollection<ScewinToken> FilteredOverclockingTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredCpuTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredAspmTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredCoolingPowerTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredSystemDevicesTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredPrimaryCbsMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredMsiOverlayMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredPbsDuplicateMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredGeneralMemoryTokens { get; } = new();
    public ObservableRangeCollection<ScewinToken> FilteredMemoryTokens { get; } = new();

    public bool HasFilteredPrimaryCbsTokens => FilteredPrimaryCbsMemoryTokens.Count > 0;
    public bool HasFilteredMsiOverlayTokens => FilteredMsiOverlayMemoryTokens.Count > 0;
    public bool HasFilteredPbsDuplicateTokens => FilteredPbsDuplicateMemoryTokens.Count > 0;
    public bool HasFilteredGeneralMemoryTokens => FilteredGeneralMemoryTokens.Count > 0;
    public bool HasFilteredMemoryTokens => FilteredMemoryTokens.Count > 0;

    [RelayCommand]
    public void SetOverclockingSubCategory(string subCategory) => OverclockingSubCategory = subCategory;

    [RelayCommand]
    public void SetCpuPowerSubCategory(string subCategory) => CpuPowerSubCategory = subCategory;

    [RelayCommand]
    public void SetPcieSubCategory(string subCategory) => PcieSubCategory = subCategory;

    [RelayCommand]
    public void SetMemorySubCategory(string subCategory) => MemorySubCategory = subCategory;

    [RelayCommand]
    public void SetMemoryTierFilter(string tier) => MemoryTierFilter = tier;

    [RelayCommand]
    public void SetCoolingPowerSubCategory(string subCategory) => CoolingPowerSubCategory = subCategory;

    [RelayCommand]
    public void SetSystemDevicesSubCategory(string subCategory) => SystemDevicesSubCategory = subCategory;

    partial void OnOverclockingSubCategoryChanged(string value) => UpdateOverclockingFilter();
    partial void OnCpuPowerSubCategoryChanged(string value) => UpdateCpuPowerFilter();
    partial void OnPcieSubCategoryChanged(string value) => UpdatePcieFilter();
    partial void OnMemorySubCategoryChanged(string value) => UpdateMemoryFilter();
    partial void OnMemoryTierFilterChanged(string value) => UpdateMemoryFilter();
    partial void OnCoolingPowerSubCategoryChanged(string value) => UpdateCoolingPowerFilter();
    partial void OnSystemDevicesSubCategoryChanged(string value) => UpdateSystemDevicesFilter();

    // Raw tab filtering
    [ObservableProperty]
    private string _rawSearchQuery = string.Empty;

    [ObservableProperty]
    private string _rawCategoryFilter = "All";

    [ObservableProperty]
    private bool _rawOnlyModified;

    private CancellationTokenSource? _searchCts;

    public int SearchDebounceDelayMs { get; set; } = 160;

    public Task? CurrentSearchTask { get; private set; }

    partial void OnRawSearchQueryChanged(string value) => TriggerRawFilterDebounced();
    partial void OnRawCategoryFilterChanged(string value) => TriggerRawFilterDebounced();
    partial void OnRawOnlyModifiedChanged(bool value) => TriggerRawFilterDebounced();

    public ObservableRangeCollection<ScewinToken> FilteredRawTokens { get; } = new();

    public MainViewModel() : this(
        new ScewinParser(),
        new ScewinDetector(),
        new ScewinRunner(),
        new SettingsService(),
        new ScewinDownloader(),
        LocalizationService.Instance,
        new DumpComparer(),
        new SystemHardwareService())
    {
    }

    public MainViewModel(
        IScewinParser parser,
        IScewinDetector detector,
        IScewinRunner runner,
        ISettingsService settingsService,
        IScewinDownloader downloader,
        ILocalizationService l10n,
        IDumpComparer? dumpComparer = null,
        ISystemHardwareService? hardwareService = null)
    {
        _parser = parser;
        _detector = detector;
        _runner = runner;
        _settingsService = settingsService;
        _downloader = downloader;
        _dumpComparer = dumpComparer ?? new DumpComparer();
        _hardwareService = hardwareService ?? new SystemHardwareService();
        L10n = l10n;

        L10n.LanguageChanged += OnLanguageChanged;
        PendingDiffs.CollectionChanged += OnPendingDiffsCollectionChanged;

        InitializeAsync();
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(L10n));
        OnPropertyChanged(nameof(StatusHeader));
        UpdateMotherboardSummary();
        UpdateComparisonDumpAInfo();
        UpdateComparisonDumpBInfo();
        if (_lastDetectionResult != null)
        {
            ScewinDetails = FormatScewinDetails(_lastDetectionResult);
        }
    }

    private void OnPendingDiffsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModifiedItems));
    }

    private void BeginLoading(string message)
    {
        LoadingMessage = message;
        if (Interlocked.Increment(ref _loadingOperationsCount) > 0)
        {
            IsLoading = true;
        }
    }

    private void EndLoading()
    {
        if (Interlocked.Decrement(ref _loadingOperationsCount) <= 0)
        {
            Interlocked.Exchange(ref _loadingOperationsCount, 0);
            IsLoading = false;
        }
    }

    public string StatusHeader => CurrentDump != null
        ? L10n["Status_Connected"]
        : L10n["Status_NotConnected"];

    private async void InitializeAsync()
    {
        try
        {
            if (_disposed) return;

            // Load saved settings
            if (!string.IsNullOrEmpty(_settingsService.Settings.Language))
            {
                L10n.CurrentLanguage = _settingsService.Settings.Language;
            }

            if (!string.IsNullOrEmpty(_settingsService.Settings.ScewinExePath))
            {
                var res = _detector.ValidatePath(_settingsService.Settings.ScewinExePath);
                if (res.Found)
                {
                    ApplyDetectionResult(res);
                }
            }

            if (!_disposed && !IsScewinReady && _settingsService.Settings.AutoScanOnStartup)
            {
                await RunAutoDetectAsync(silent: true);
            }

            if (_disposed) return;

            UpdateMotherboardSummary();

            // Try auto-loading default or sample dump if none has been loaded yet
            await TryLoadDefaultDumpAsync();
        }
        catch (Exception ex)
        {
            App.LogCrash("MainViewModel.InitializeAsync", ex);
        }
    }

    private async Task TryLoadDefaultDumpAsync()
    {
        try
        {
            if (_disposed || CurrentDump != null) return;

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var dumpFiles = Directory.GetFiles(baseDir, "nvram_dump_*.txt")
                .OrderByDescending(f => File.GetLastWriteTime(f))
                .ToList();
            if (dumpFiles.Count > 0 && !_disposed && CurrentDump == null)
            {
                await LoadDumpFromFileAsync(dumpFiles[0]);
            }
        }
        catch { }
    }

    [RelayCommand]
    public async Task RunAutoDetectAsync(bool silent = false)
    {
        if (_disposed) return;
        BeginLoading(L10n["Btn_AutoDetect"] + "...");

        try
        {
            var result = await _detector.AutoDetectAsync();
            if (_disposed) return;

            if (result.Found)
            {
                ApplyDetectionResult(result);
                _settingsService.Settings.ScewinExePath = result.ExePath;
                _settingsService.Save();

                if (!silent)
                {
                    MessageBox.Show(
                        $"{result.Details}\n{result.ExePath}",
                        L10n["Btn_AutoDetect"],
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            else if (!silent)
            {
                MessageBox.Show(
                    result.Details,
                    L10n["Btn_AutoDetect"],
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        finally
        {
            EndLoading();
        }
    }

    private void ApplyDetectionResult(DetectionResult res)
    {
        _lastDetectionResult = res;
        _isApplyingDetectionResult = true;
        try
        {
            ScewinPath = res.ExePath;
            IsScewinReady = res.Found;
            IsDriversReady = res.DriversReady;
            ScewinDetails = FormatScewinDetails(res);
        }
        finally
        {
            _isApplyingDetectionResult = false;
        }
    }

    [RelayCommand]
    public void BrowseScewinPath()
    {
        var ofd = new OpenFileDialog
        {
            Title = L10n["Btn_BrowseScewin"],
            Filter = "SCEWIN Executable (SCEWIN_64.exe)|SCEWIN*.exe|Executables (*.exe)|*.exe|All Files (*.*)|*.*"
        };

        if (ofd.ShowDialog() == true)
        {
            var res = _detector.ValidatePath(ofd.FileName);
            ApplyDetectionResult(res);
            _settingsService.Settings.ScewinExePath = ofd.FileName;
            _settingsService.Save();
        }
    }

    [RelayCommand]
    public async Task OpenDumpFileDialogAsync()
    {
        var ofd = new OpenFileDialog
        {
            Title = L10n["Btn_LoadDump"],
            Filter = "NVRAM Script Dump (*.txt)|*.txt|All Files (*.*)|*.*"
        };

        if (ofd.ShowDialog() == true)
        {
            await LoadDumpFromFileAsync(ofd.FileName);
        }
    }

    public async Task LoadDumpFromFileAsync(string filePath)
    {
        if (_disposed) return;

        BeginLoading("Загрузка и анализ дампа BIOS NVRAM...");
        try
        {
            var dump = await Task.Run(() =>
            {
                var content = File.ReadAllText(filePath);
                return _parser.Parse(content, filePath);
            });
            if (!_disposed)
            {
                SetCurrentDump(dump);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error loading dump: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            EndLoading();
        }
    }

    public void LoadDumpFromFile(string filePath)
    {
        try
        {
            var content = File.ReadAllText(filePath);
            var dump = _parser.Parse(content, filePath);
            SetCurrentDump(dump);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error loading dump: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void SetCurrentDump(ScewinDump dump)
    {
        if (CurrentDump != null)
        {
            foreach (var oldToken in CurrentDump.Tokens)
            {
                oldToken.PropertyChanged -= OnTokenPropertyChanged;
            }
        }

        CurrentDump = dump;
        OnPropertyChanged(nameof(StatusHeader));

        if (ComparisonDumpA == null)
        {
            ComparisonDumpA = dump;
            ComparisonDumpAPath = !string.IsNullOrEmpty(dump.FilePath) ? dump.FilePath : "Текущий профиль BIOS";
            UpdateComparisonDumpAInfo();
        }

        var allList = new List<ScewinToken>(dump.Tokens.Count);
        var aspmList = new List<ScewinToken>();
        var ovcList = new List<ScewinToken>();
        var memList = new List<ScewinToken>();
        var cbsList = new List<ScewinToken>();
        var msiList = new List<ScewinToken>();
        var pbsList = new List<ScewinToken>();
        var genList = new List<ScewinToken>();
        var cpuList = new List<ScewinToken>();
        var coolingList = new List<ScewinToken>();
        var systemList = new List<ScewinToken>();

        foreach (var token in dump.Tokens)
        {
            token.PropertyChanged -= OnTokenPropertyChanged;
            token.PropertyChanged += OnTokenPropertyChanged;

            allList.Add(token);

            switch (token.Category)
            {
                case "ASPM":
                    aspmList.Add(token);
                    break;
                case "Overclocking":
                    ovcList.Add(token);
                    break;
                case "Memory":
                    memList.Add(token);
                    if (token.MemoryTier == MemoryTier.Tier1Cbs)
                    {
                        cbsList.Add(token);
                    }
                    else if (token.MemoryTier == MemoryTier.Tier2Msi)
                    {
                        msiList.Add(token);
                    }
                    else if (token.MemoryTier == MemoryTier.Tier3Pbs)
                    {
                        pbsList.Add(token);
                    }
                    else
                    {
                        genList.Add(token);
                    }
                    break;
                case "CpuPower":
                    cpuList.Add(token);
                    break;
                case "CoolingPower":
                    coolingList.Add(token);
                    break;
                case "Peripherals":
                case "BootSecurity":
                    systemList.Add(token);
                    break;
            }
        }

        // Curate PrimaryCbsMemoryTokens so primary 5 timings appear at top:
        // Tcl (2C), Trcdrd (2D), Trcdwr (2E), Trp (2F), Tras (30)
        var priorityCbs = new List<ScewinToken>();
        var cbsTimingMap = new (string Id, string Name)[]
        {
            ("2C", "Tcl"),
            ("2D", "Trcdrd"),
            ("2E", "Trcdwr"),
            ("2F", "Trp"),
            ("30", "Tras")
        };
        foreach (var (id, name) in cbsTimingMap)
        {
            var t = cbsList.FirstOrDefault(x =>
                string.Equals(x.TokenId, id, StringComparison.OrdinalIgnoreCase) &&
                (x.Question.Equals(name, StringComparison.OrdinalIgnoreCase) || x.Question.StartsWith(name, StringComparison.OrdinalIgnoreCase)));
            if (t == null)
            {
                t = cbsList.FirstOrDefault(x => string.Equals(x.TokenId, id, StringComparison.OrdinalIgnoreCase));
            }
            if (t != null && !priorityCbs.Contains(t)) priorityCbs.Add(t);
        }
        if (priorityCbs.Count > 0)
        {
            var remainingCbs = cbsList.Where(x => !priorityCbs.Contains(x)).ToList();
            cbsList.Clear();
            cbsList.AddRange(priorityCbs);
            cbsList.AddRange(remainingCbs);
        }

        // Curate MsiOverlayMemoryTokens so primary 5 MSI timings appear at top:
        // tCL (2A28), tRCDRD (2A29), tRCDWR (2A2A), tRP (2A2B), tRAS (2A2C)
        var priorityMsi = new List<ScewinToken>();
        var msiTimingMap = new (string Id, string Name)[]
        {
            ("2A28", "tCL"),
            ("2A29", "tRCDRD"),
            ("2A2A", "tRCDWR"),
            ("2A2B", "tRP"),
            ("2A2C", "tRAS")
        };
        foreach (var (id, name) in msiTimingMap)
        {
            var t = msiList.FirstOrDefault(x =>
                string.Equals(x.TokenId, id, StringComparison.OrdinalIgnoreCase) &&
                x.Question.TrimStart().StartsWith(name, StringComparison.OrdinalIgnoreCase));
            if (t == null)
            {
                t = msiList.FirstOrDefault(x => string.Equals(x.TokenId, id, StringComparison.OrdinalIgnoreCase));
            }
            if (t != null && !priorityMsi.Contains(t)) priorityMsi.Add(t);
        }
        if (priorityMsi.Count > 0)
        {
            var remainingMsi = msiList.Where(x => !priorityMsi.Contains(x)).ToList();
            msiList.Clear();
            msiList.AddRange(priorityMsi);
            msiList.AddRange(remainingMsi);
        }

        // Curate PbsDuplicateMemoryTokens so primary 5 PBS timings appear at top:
        // Tcl (64), Trcdrd (65), Trcdwr (66), Trp (67), Tras (68)
        var priorityPbs = new List<ScewinToken>();
        var pbsTimingMap = new (string Id, string Name)[]
        {
            ("64", "Tcl"),
            ("65", "Trcdrd"),
            ("66", "Trcdwr"),
            ("67", "Trp"),
            ("68", "Tras")
        };
        foreach (var (id, name) in pbsTimingMap)
        {
            var t = pbsList.FirstOrDefault(x =>
                string.Equals(x.TokenId, id, StringComparison.OrdinalIgnoreCase) &&
                (x.Question.Equals(name, StringComparison.OrdinalIgnoreCase) || x.Question.StartsWith(name, StringComparison.OrdinalIgnoreCase)));
            if (t == null)
            {
                t = pbsList.FirstOrDefault(x => string.Equals(x.TokenId, id, StringComparison.OrdinalIgnoreCase));
            }
            if (t != null && !priorityPbs.Contains(t)) priorityPbs.Add(t);
        }
        if (priorityPbs.Count > 0)
        {
            var remainingPbs = pbsList.Where(x => !priorityPbs.Contains(x)).ToList();
            pbsList.Clear();
            pbsList.AddRange(priorityPbs);
            pbsList.AddRange(remainingPbs);
        }

        // Curate AspmTokens so the primary PCIe latency optimization settings appear at the top:
        // 1. ASPM / Active State Power Management
        // 2. PCIe Slot Bifurcation / Lanes Configuration / Link Speed
        // 3. Re-Size BAR Support / Above 4G Decoding
        var priorityAspm = new List<ScewinToken>();

        var aspm = aspmList.FirstOrDefault(t =>
            t.Question.Equals("Active State Power Management (ASPM)", StringComparison.OrdinalIgnoreCase) ||
            t.Question.Equals("ASPM Mode Control", StringComparison.OrdinalIgnoreCase) ||
            t.Question.Equals("ASPM Support", StringComparison.OrdinalIgnoreCase) ||
            t.Question.Equals("PM L1 SS", StringComparison.OrdinalIgnoreCase)) ??
            dump.Tokens.FirstOrDefault(t => t.Category == "ASPM" && (
                t.Question.Equals("Active State Power Management (ASPM)", StringComparison.OrdinalIgnoreCase) ||
                t.Question.Equals("ASPM Mode Control", StringComparison.OrdinalIgnoreCase) ||
                t.Question.Equals("ASPM Support", StringComparison.OrdinalIgnoreCase) ||
                t.Question.Equals("PM L1 SS", StringComparison.OrdinalIgnoreCase)));
        if (aspm != null) priorityAspm.Add(aspm);

        var bifurc = aspmList.FirstOrDefault(t =>
            t.Question.Contains("Bifurcation", StringComparison.OrdinalIgnoreCase) ||
            t.Question.Equals("PCIe/GFX Lanes Configuration", StringComparison.OrdinalIgnoreCase)) ??
            dump.Tokens.FirstOrDefault(t => t.Category == "ASPM" && (
                t.Question.Contains("Bifurcation", StringComparison.OrdinalIgnoreCase) ||
                t.Question.Equals("PCIe/GFX Lanes Configuration", StringComparison.OrdinalIgnoreCase)));
        if (bifurc != null && !priorityAspm.Contains(bifurc)) priorityAspm.Add(bifurc);

        var resizeBar = aspmList.FirstOrDefault(t =>
            t.Question.Equals("Re-Size BAR Support", StringComparison.OrdinalIgnoreCase) ||
            t.Question.Equals("Above 4G Decoding", StringComparison.OrdinalIgnoreCase)) ??
            dump.Tokens.FirstOrDefault(t => t.Category == "ASPM" && (
                t.Question.Equals("Re-Size BAR Support", StringComparison.OrdinalIgnoreCase) ||
                t.Question.Equals("Above 4G Decoding", StringComparison.OrdinalIgnoreCase)));
        if (resizeBar != null && !priorityAspm.Contains(resizeBar)) priorityAspm.Add(resizeBar);

        if (priorityAspm.Count > 0)
        {
            var remaining = aspmList.Where(t => !priorityAspm.Contains(t)).ToList();
            aspmList.Clear();
            aspmList.AddRange(priorityAspm);
            aspmList.AddRange(remaining);
        }

        // Build curated QuickTweakTokens for DashboardView (top 6-8 popular system tweaks)
        var quickTweaks = new List<ScewinToken>();
        foreach (var p in priorityAspm)
        {
            if (!quickTweaks.Contains(p)) quickTweaks.Add(p);
        }
        var keyCpu = dump.Tokens.FirstOrDefault(t => t.Question.Contains("C-state", StringComparison.OrdinalIgnoreCase));
        if (keyCpu != null && !quickTweaks.Contains(keyCpu)) quickTweaks.Add(keyCpu);

        var keyCurve = dump.Tokens.FirstOrDefault(t => t.Question.Contains("Curve Optimizer", StringComparison.OrdinalIgnoreCase));
        if (keyCurve != null && !quickTweaks.Contains(keyCurve)) quickTweaks.Add(keyCurve);

        var keyPbo = dump.Tokens.FirstOrDefault(t => t.Question.Equals("Precision Boost Overdrive", StringComparison.OrdinalIgnoreCase));
        if (keyPbo != null && !quickTweaks.Contains(keyPbo)) quickTweaks.Add(keyPbo);

        var keyMcr = dump.Tokens.FirstOrDefault(t => t.Question.Contains("Memory Context Restore", StringComparison.OrdinalIgnoreCase));
        if (keyMcr != null && !quickTweaks.Contains(keyMcr)) quickTweaks.Add(keyMcr);

        for (int i = 0; i < aspmList.Count && quickTweaks.Count < 6; i++)
        {
            if (!quickTweaks.Contains(aspmList[i])) quickTweaks.Add(aspmList[i]);
        }

        // Combine memory tokens in curated order: CBS first, then MSI, then PBS, then General
        List<ScewinToken> combinedMemoryTokens;
        if (cbsList.Count > 0 || msiList.Count > 0 || pbsList.Count > 0)
        {
            combinedMemoryTokens = new List<ScewinToken>(cbsList.Count + msiList.Count + pbsList.Count + genList.Count);
            combinedMemoryTokens.AddRange(cbsList);
            combinedMemoryTokens.AddRange(msiList);
            combinedMemoryTokens.AddRange(pbsList);
            combinedMemoryTokens.AddRange(genList);
        }
        else
        {
            combinedMemoryTokens = memList;
        }

        // Perform batch updates via ReplaceRange (suppressing per-item layout invalidations)
        AllTokens.ReplaceRange(allList);
        AspmTokens.ReplaceRange(aspmList);
        OverclockingTokens.ReplaceRange(ovcList);
        PrimaryCbsMemoryTokens.ReplaceRange(cbsList);
        MsiOverlayMemoryTokens.ReplaceRange(msiList);
        PbsDuplicateMemoryTokens.ReplaceRange(pbsList);
        GeneralMemoryTokens.ReplaceRange(genList);
        MemoryTokens.ReplaceRange(combinedMemoryTokens);
        CpuTokens.ReplaceRange(cpuList);
        CoolingPowerTokens.ReplaceRange(coolingList);
        SystemDevicesTokens.ReplaceRange(systemList);
        QuickTweakTokens.ReplaceRange(quickTweaks);
        PendingDiffs.Clear();

        OnPropertyChanged(nameof(HasPrimaryCbsTokens));
        OnPropertyChanged(nameof(HasMsiOverlayTokens));
        OnPropertyChanged(nameof(HasPbsDuplicateTokens));
        OnPropertyChanged(nameof(HasGeneralMemoryTokens));

        UpdateOverclockingFilter();
        UpdateCpuPowerFilter();
        UpdatePcieFilter();
        UpdateMemoryFilter();
        UpdateCoolingPowerFilter();
        UpdateSystemDevicesFilter();
        UpdateRawFilter(immediate: true);
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModifiedItems));
    }

    private void OnTokenPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScewinToken.IsModified) && sender is ScewinToken token)
        {
            OnTokenModified(token);
        }
    }

    private void OnTokenModified(ScewinToken token)
    {
        // Match by object reference rather than TokenId, because distinct VarStore tokens
        // in AMI BIOS dumps can share identical TokenId values at different offsets.
        var existing = PendingDiffs.FirstOrDefault(d => ReferenceEquals(d.TokenRef, token));
        if (token.IsModified)
        {
            if (existing != null)
            {
                existing.NewValue = token.CurrentDisplayValue;
            }
            else
            {
                PendingDiffs.Add(new ScewinDiffItem
                {
                    TokenId = token.TokenId,
                    Question = token.DisplayTitle,
                    OldValue = token.OriginalDisplayValue,
                    NewValue = token.CurrentDisplayValue,
                    Offset = token.Offset,
                    TokenRef = token
                });
            }
        }
        else
        {
            if (existing != null)
            {
                PendingDiffs.Remove(existing);
            }
        }

        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModifiedItems));
    }

    [RelayCommand]
    public void ResetAllChanges()
    {
        if (CurrentDump == null) return;
        foreach (var t in CurrentDump.Tokens)
        {
            t.Reset();
        }
        PendingDiffs.Clear();
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModifiedItems));
    }

    [RelayCommand]
    public void ShowAllOccurrences(ScewinToken? sourceToken)
    {
        if (sourceToken == null) return;

        var normalizedQuestion = NormalizeQuestionKey(sourceToken.Question);
        if (string.IsNullOrEmpty(normalizedQuestion)) return;

        RawCategoryFilter = "All";
        RawOnlyModified = false;
        RawSearchQuery = normalizedQuestion;
        UpdateRawFilter(immediate: true);
        NavigateRequested?.Invoke("RawTokens");
    }

    [RelayCommand]
    public void ApplyToAllOccurrences(ScewinToken? sourceToken)
    {
        ApplyToAllOccurrencesWithCount(sourceToken);
    }

    internal int ApplyToAllOccurrencesWithCount(ScewinToken? sourceToken)
    {
        if (sourceToken == null || CurrentDump == null || !sourceToken.HasMultipleOccurrences) return 0;

        var targetKey = NormalizeQuestionKey(sourceToken.Question);
        if (string.IsNullOrEmpty(targetKey)) return 0;

        int updatedCount = 0;
        foreach (var sibling in CurrentDump.Tokens)
        {
            if (ReferenceEquals(sibling, sourceToken)) continue;
            if (!string.Equals(NormalizeQuestionKey(sibling.Question), targetKey, StringComparison.OrdinalIgnoreCase))
                continue;

            // Only transfer to compatible value representations (never overwrite numeric MSI overlay with CBS enum)
            if (sourceToken.HasOptions)
            {
                if (!sibling.HasOptions || sourceToken.CurrentOption == null) continue;
                var matched = DumpComparisonItem.FindCompatibleOption(sibling, sourceToken.CurrentOption);
                if (matched != null && !ReferenceEquals(sibling.CurrentOption, matched))
                {
                    sibling.CurrentOption = matched;
                    updatedCount++;
                }
            }
            else if (!sibling.HasOptions)
            {
                var newVal = sourceToken.CustomNumericValue ?? sourceToken.OriginalNumericValue ?? string.Empty;
                if (!string.Equals(sibling.CustomNumericValue, newVal, StringComparison.OrdinalIgnoreCase))
                {
                    sibling.CustomNumericValue = newVal;
                    updatedCount++;
                }
            }
        }

        return updatedCount;
    }

    private static string NormalizeQuestionKey(string? question)
    {
        if (string.IsNullOrWhiteSpace(question)) return string.Empty;
        return System.Text.RegularExpressions.Regex.Replace(question.Trim(), @"\s+", " ");
    }

    [RelayCommand]
    public async Task ExportFromBiosAsync()
    {
        if (!IsAdmin)
        {
            var answer = MessageBox.Show(
                "Для прямого считывания NVRAM из BIOS через низкоуровневые драйверы AMI требуются права Администратора.\n\nПерезапустить SCEWIN Studio от имени Администратора?",
                "Требуются права Администратора",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (answer == MessageBoxResult.Yes)
            {
                RestartAsAdmin();
            }
            return;
        }

        if (!IsScewinReady || string.IsNullOrEmpty(ScewinPath))
        {
            MessageBox.Show(L10n["Settings_ScewinPathDesc"], "SCEWIN Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var saveDialog = new SaveFileDialog
        {
            Title = L10n["Btn_ExportNvram"],
            Filter = "NVRAM Script Dump (*.txt)|*.txt",
            FileName = $"nvram_dump_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };

        if (saveDialog.ShowDialog() == true)
        {
            BeginLoading("Считывание NVRAM из BIOS через SCEWIN /o...");

            try
            {
                var result = await _runner.ExportNvramAsync(ScewinPath, saveDialog.FileName);
                if (result.success && File.Exists(saveDialog.FileName))
                {
                    var localHw = _hardwareService.GetLocalHardwareInfo();
                    DumpBoardIdentifier.TryPrependMetadataToFile(saveDialog.FileName, localHw);
                    await LoadDumpFromFileAsync(saveDialog.FileName);
                    RegisterLocalBoardCrc(CurrentDump, localHw);
                    MessageBox.Show(L10n["Dialog_ExportSuccess"], "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(L10n.Get("Dialog_ExportError", result.error + "\n" + result.output), "Export Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            finally
            {
                EndLoading();
            }
        }
    }

    private async Task<(bool success, string backupPath)> ExecuteApplyCoreAsync()
    {
        if (CurrentDump == null || PendingDiffs.Count == 0)
        {
            MessageBox.Show(L10n["Diff_Empty"], "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return (false, string.Empty);
        }

        if (!IsAdmin)
        {
            var answer = MessageBox.Show(
                "Для записи изменений в NVRAM BIOS через низкоуровневые драйверы AMI требуются права Администратора.\n\nПерезапустить SCEWIN Studio от имени Администратора?",
                "Требуются права Администратора",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (answer == MessageBoxResult.Yes)
            {
                RestartAsAdmin();
            }
            return (false, string.Empty);
        }

        if (!IsScewinReady || string.IsNullOrEmpty(ScewinPath))
        {
            MessageBox.Show(L10n["Settings_ScewinPathDesc"], "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return (false, string.Empty);
        }

        var diffSummary = string.Join("\n", PendingDiffs.Select(d => $"• {d.Question}: {d.OldValue} → {d.NewValue}"));
        var confirmMsg = L10n.Get("Dialog_ApplyConfirmText", diffSummary);

        var confirm = MessageBox.Show(confirmMsg, L10n["Dialog_ApplyConfirmTitle"], MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return (false, string.Empty);

        BeginLoading("Применение изменений в NVRAM...");
        string? diffPath = null;

        try
        {
            // 1. Generate timestamped backup of ORIGINAL (pre-change) NVRAM values
            var dumpDir = Path.GetDirectoryName(CurrentDump.FilePath);
            if (string.IsNullOrEmpty(dumpDir) || !Directory.Exists(dumpDir))
            {
                dumpDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups");
                Directory.CreateDirectory(dumpDir);
            }

            var backupPath = Path.Combine(dumpDir, $"nvram_backup_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            var backupScript = _parser.GenerateFullScript(CurrentDump);
            File.WriteAllText(backupPath, backupScript, new UTF8Encoding(false));

            // 2. Generate diff script in an isolated per-user LocalAppData temp folder
            var modifiedTokens = PendingDiffs.Select(d => d.TokenRef).ToList();
            var diffScript = _parser.GenerateDiffScript(CurrentDump, modifiedTokens);
            var tempDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SCEWIN_Studio",
                "Temp");
            Directory.CreateDirectory(tempDir);
            diffPath = Path.Combine(tempDir, $"nvram_diff_{Guid.NewGuid():N}.txt");
            File.WriteAllText(diffPath, diffScript, new UTF8Encoding(false));

            // 3. Execute SCEWIN /i
            var runRes = await _runner.ImportNvramAsync(ScewinPath, diffPath);
            if (runRes.success)
            {
                // Commit original values to current and notify UI cards to clear MODIFIED badges
                foreach (var diff in PendingDiffs.ToList())
                {
                    diff.TokenRef.CommitChanges();
                }
                PendingDiffs.Clear();
                return (true, backupPath);
            }
            else
            {
                MessageBox.Show(
                    L10n.Get("Dialog_ApplyError", runRes.error + "\n" + runRes.output),
                    "SCEWIN Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return (false, string.Empty);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                L10n.Get("Dialog_ApplyError", ex.Message),
                "SCEWIN Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return (false, string.Empty);
        }
        finally
        {
            if (diffPath != null && File.Exists(diffPath))
            {
                try { File.Delete(diffPath); } catch { }
            }
            EndLoading();
        }
    }

    [RelayCommand]
    public async Task ApplyChangesAsync()
    {
        var (success, backupPath) = await ExecuteApplyCoreAsync();
        if (success)
        {
            MessageBox.Show(
                $"{L10n["Dialog_ApplySuccess"]}\n\n{L10n.Get("Dialog_BackupSuccess", backupPath)}",
                "SCEWIN Success",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    [RelayCommand]
    public async Task ApplyAndRebootAsync()
    {
        var (success, backupPath) = await ExecuteApplyCoreAsync();
        if (success)
        {
            var prompt = $"{L10n["Dialog_ApplySuccess"]}\n\n{L10n.Get("Dialog_BackupSuccess", backupPath)}\n\nХотите перезагрузить компьютер прямо сейчас, чтобы применить изменения в BIOS?";
            var res = MessageBox.Show(prompt, "Перезагрузка ПК", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                try
                {
                    var shutdownExe = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
                    var psi = new ProcessStartInfo
                    {
                        FileName = shutdownExe,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    psi.ArgumentList.Add("/r");
                    psi.ArgumentList.Add("/t");
                    psi.ArgumentList.Add("5");
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add("SCEWIN Studio: Перезагрузка для применения настроек UEFI NVRAM");

                    using var proc = Process.Start(psi);
                    Application.Current?.Shutdown();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Не удалось выполнить команду перезагрузки: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
    }

    [RelayCommand]
    public void ExportDiffScript()
    {
        if (CurrentDump == null || PendingDiffs.Count == 0) return;

        var sfd = new SaveFileDialog
        {
            Title = L10n["Btn_ExportDiffScript"],
            Filter = "NVRAM Script (*.txt)|*.txt",
            FileName = "nvram_diff.txt"
        };

        if (sfd.ShowDialog() == true)
        {
            try
            {
                var script = _parser.GenerateDiffScript(CurrentDump, PendingDiffs.Select(d => d.TokenRef));
                File.WriteAllText(sfd.FileName, script, new UTF8Encoding(false));
                MessageBox.Show($"Diff script exported to:\n{sfd.FileName}", "Exported", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error exporting diff script: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    public async Task ImportDiffAsync()
    {
        await OpenDumpFileDialogAsync();
    }

    [RelayCommand]
    public void CreateBackup()
    {
        if (CurrentDump == null)
        {
            MessageBox.Show(L10n["Status_NotConnected"], "Backup", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var dumpDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups");
            Directory.CreateDirectory(dumpDir);
            var backupPath = Path.Combine(dumpDir, $"nvram_backup_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            var backupScript = _parser.GenerateFullScript(CurrentDump);
            File.WriteAllText(backupPath, backupScript);
            MessageBox.Show(L10n.Get("Dialog_BackupSuccess", backupPath), "Backup Created", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error creating backup: {ex.Message}", "Backup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void UpdateMotherboardSummary()
    {
        var hw = _hardwareService.GetLocalHardwareInfo();
        LocalHardware = hw;

        var localBoard = !string.IsNullOrWhiteSpace(hw.DisplayBoardName)
            ? hw.DisplayBoardName
            : (L10n.IsRussian ? "Системная плата" : "System Motherboard");
        var localBios = hw.DisplayBios;

        ResolveDumpBoardIdentity(CurrentDump);

        if (CurrentDump == null)
        {
            var noDumpText = L10n.IsRussian ? "Дамп не загружен" : "No dump loaded";
            MotherboardSummary = $"{localBoard} ({localBios} | {noDumpText})";
            MotherboardToolTip = BuildMotherboardToolTip(hw, null);
            return;
        }

        var crcText = !string.IsNullOrWhiteSpace(CurrentDump.HiiCrc32)
            ? $"CRC32: {CurrentDump.HiiCrc32}"
            : (L10n.IsRussian ? "CRC32 неизвестен" : "CRC32 unknown");

        var id = CurrentDump.BoardIdentity;
        if (id.HasExactBoardName)
        {
            var biosPart = !string.IsNullOrWhiteSpace(id.EffectiveBiosVersion)
                ? $"BIOS {id.EffectiveBiosVersion}"
                : localBios;
            MotherboardSummary = $"{id.BoardName} ({biosPart} | {crcText})";
        }
        else
        {
            var fp = id.GetFingerprintLabel();
            var dumpPrefix = L10n.IsRussian ? "Дамп" : "Dump";
            var biosPart = !string.IsNullOrWhiteSpace(id.EffectiveBiosVersion)
                ? $"BIOS {id.EffectiveBiosVersion} | "
                : string.Empty;

            MotherboardSummary = !string.IsNullOrWhiteSpace(fp)
                ? $"{dumpPrefix}: {fp} ({biosPart}{crcText})"
                : $"{localBoard} ({biosPart}{crcText})";
        }

        MotherboardToolTip = BuildMotherboardToolTip(hw, CurrentDump);
    }

    private void RegisterLocalBoardCrc(ScewinDump? dump, SystemHardwareInfo hw)
    {
        if (dump == null || string.IsNullOrWhiteSpace(dump.HiiCrc32) || string.IsNullOrWhiteSpace(hw.DisplayBoardName))
        {
            return;
        }

        var crcKey = dump.HiiCrc32.Trim().ToUpperInvariant();
        _settingsService.Settings.KnownBoardsByCrc32 ??= new Dictionary<string, KnownBoardProfile>();
        _settingsService.Settings.KnownBoardsByCrc32[crcKey] = KnownBoardProfile.FromHardware(hw);
        _settingsService.Save();
        ResolveDumpBoardIdentity(dump);
        UpdateMotherboardSummary();
    }

    private void ResolveDumpBoardIdentity(ScewinDump? dump)
    {
        if (dump == null)
        {
            return;
        }

        var id = dump.BoardIdentity;
        if (id.HasExactBoardName || string.IsNullOrWhiteSpace(dump.HiiCrc32))
        {
            return;
        }

        var known = _settingsService.Settings.KnownBoardsByCrc32;
        if (known == null || known.Count == 0)
        {
            return;
        }

        var crcKey = dump.HiiCrc32.Trim();
        KnownBoardProfile? matched = null;
        if (!known.TryGetValue(crcKey, out matched))
        {
            var kv = known.FirstOrDefault(p => p.Key.Equals(crcKey, StringComparison.OrdinalIgnoreCase));
            matched = kv.Value;
        }

        if (matched != null && !string.IsNullOrWhiteSpace(matched.BoardName))
        {
            id.BoardName = matched.BoardName;
            id.BoardRevision = matched.BoardRevision;
            id.BiosVersion = matched.BiosVersion;
            id.BiosReleaseDate = matched.BiosReleaseDate;
            id.CpuName = matched.CpuName;
            id.Source = DumpIdentitySource.LocalCrcMatch;
        }
    }

    private string BuildMotherboardToolTip(SystemHardwareInfo hw, ScewinDump? dump)
    {
        var lines = new List<string>();
        var localTitle = L10n.IsRussian ? "Текущий ПК" : "Current PC";
        var boardDetail = !string.IsNullOrWhiteSpace(hw.DetailedBoardName)
            ? hw.DetailedBoardName
            : (L10n.IsRussian ? "Системная плата" : "System Motherboard");

        lines.Add($"{localTitle} ({hw.Source}): {boardDetail}");
        lines.Add($"BIOS: {hw.DetailedBios}");

        if (!string.IsNullOrWhiteSpace(hw.CpuName))
        {
            lines.Add($"CPU: {hw.CpuName}");
        }

        if (dump != null)
        {
            lines.Add(string.Empty);
            var id = dump.BoardIdentity;
            var dumpTitle = L10n.IsRussian ? "Загруженный NVRAM-дамп" : "Loaded NVRAM Dump";
            var sourceNote = id.Source switch
            {
                DumpIdentitySource.ExactMetadata => L10n.IsRussian ? "метаданные SCEWIN Studio" : "SCEWIN Studio metadata",
                DumpIdentitySource.LocalCrcMatch => L10n.IsRussian ? "совпадение по HII CRC32" : "matched via HII CRC32",
                DumpIdentitySource.TokenFingerprint => L10n.IsRussian ? "определено по токенам NVRAM" : "inferred from NVRAM tokens",
                _ => L10n.IsRussian ? "без сигнатуры платы" : "no board signature"
            };

            lines.Add($"{dumpTitle} ({sourceNote}):");
            lines.Add($"  {id.GetShortDisplayLabel(L10n.IsRussian)}");

            var fp = id.GetFingerprintLabel();
            if (id.HasExactBoardName && !string.IsNullOrWhiteSpace(fp))
            {
                lines.Add($"  {(L10n.IsRussian ? "Платформа" : "Platform")}: {fp}");
            }

            if (!string.IsNullOrWhiteSpace(id.EffectiveBiosVersion))
            {
                var biosLine = !string.IsNullOrWhiteSpace(id.BiosReleaseDate)
                    ? $"{id.EffectiveBiosVersion} ({id.BiosReleaseDate})"
                    : id.EffectiveBiosVersion;
                lines.Add($"  BIOS: {biosLine}");
            }

            if (!string.IsNullOrWhiteSpace(dump.HiiCrc32))
            {
                lines.Add($"  HII CRC32: {dump.HiiCrc32}");
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    [RelayCommand]
    public void ToggleLanguage()
    {
        L10n.CurrentLanguage = L10n.IsRussian ? "en-US" : "ru-RU";
        _settingsService.Settings.Language = L10n.CurrentLanguage;
        _settingsService.Save();
    }

    public void SetLanguage(string lang)
    {
        L10n.CurrentLanguage = lang;
        _settingsService.Settings.Language = lang;
        _settingsService.Save();
    }

    [RelayCommand]
    public void RestartAsAdmin()
    {
        if (IsAdmin)
        {
            MessageBox.Show(
                L10n.IsRussian
                    ? "SCEWIN Studio уже запущен с правами Администратора."
                    : "SCEWIN Studio is already running with Administrator privileges.",
                "SCEWIN Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
            {
                using var currentProcess = Process.GetCurrentProcess();
                exePath = currentProcess.MainModule?.FileName;
            }

            if (!string.IsNullOrEmpty(exePath))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                using var started = Process.Start(psi);
                Application.Current?.Shutdown();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось перезапустить от имени Администратора: {ex.Message}", "Ошибка UAC", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    public async Task DownloadLatestScewinAsync()
    {
        var targetDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "SCEWIN");
        var progress = new Progress<(int percentage, string status)>(update =>
        {
            LoadingMessage = $"{update.status} ({update.percentage}%)";
        });

        BeginLoading("Подготовка компонентов SCEWIN...");
        try
        {
            var res = await _downloader.DownloadOrProvisionScewinAsync(targetDir, progress);
            if (res.success)
            {
                var detectRes = _detector.ValidatePath(res.exePath);
                ApplyDetectionResult(detectRes);
                _settingsService.Settings.ScewinExePath = res.exePath;
                _settingsService.Save();

                MessageBox.Show(
                    $"{L10n["Dialog_DownloadSuccess"]}\n{res.message}",
                    "Download Complete",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(
                    L10n.Get("Dialog_DownloadError", res.message),
                    "Download Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        finally
        {
            EndLoading();
        }
    }

    private void UpdateOverclockingFilter()
    {
        if (CurrentDump == null)
        {
            FilteredOverclockingTokens.ReplaceRange(Array.Empty<ScewinToken>());
            return;
        }

        var filter = OverclockingSubCategory ?? "All";
        if (filter == "All")
        {
            FilteredOverclockingTokens.ReplaceRange(OverclockingTokens);
        }
        else
        {
            var matches = new List<ScewinToken>();
            var seen = new HashSet<ScewinToken>();
            foreach (var t in OverclockingTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase) && seen.Add(t))
                {
                    matches.Add(t);
                }
            }
            foreach (var t in CpuTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase) && seen.Add(t))
                {
                    matches.Add(t);
                }
            }
            FilteredOverclockingTokens.ReplaceRange(matches);
        }
    }

    private void UpdateCpuPowerFilter()
    {
        if (CurrentDump == null)
        {
            FilteredCpuTokens.ReplaceRange(Array.Empty<ScewinToken>());
            return;
        }

        var filter = CpuPowerSubCategory ?? "All";
        if (filter == "All")
        {
            FilteredCpuTokens.ReplaceRange(CpuTokens);
        }
        else
        {
            var matches = new List<ScewinToken>();
            var seen = new HashSet<ScewinToken>();
            foreach (var t in CpuTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase) && seen.Add(t))
                {
                    matches.Add(t);
                }
            }
            foreach (var t in OverclockingTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase) && seen.Add(t))
                {
                    matches.Add(t);
                }
            }
            FilteredCpuTokens.ReplaceRange(matches);
        }
    }

    private void UpdatePcieFilter()
    {
        if (CurrentDump == null)
        {
            FilteredAspmTokens.ReplaceRange(Array.Empty<ScewinToken>());
            return;
        }

        var filter = PcieSubCategory ?? "All";
        if (filter == "All")
        {
            FilteredAspmTokens.ReplaceRange(AspmTokens);
        }
        else
        {
            var matches = new List<ScewinToken>();
            foreach (var t in AspmTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(t);
                }
            }
            FilteredAspmTokens.ReplaceRange(matches);
        }
    }

    private void UpdateCoolingPowerFilter()
    {
        if (CurrentDump == null)
        {
            FilteredCoolingPowerTokens.ReplaceRange(Array.Empty<ScewinToken>());
            return;
        }

        var filter = CoolingPowerSubCategory ?? "All";
        if (filter == "All")
        {
            FilteredCoolingPowerTokens.ReplaceRange(CoolingPowerTokens);
        }
        else
        {
            var matches = new List<ScewinToken>();
            foreach (var t in CoolingPowerTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(t);
                }
            }
            FilteredCoolingPowerTokens.ReplaceRange(matches);
        }
    }

    private void UpdateSystemDevicesFilter()
    {
        if (CurrentDump == null)
        {
            FilteredSystemDevicesTokens.ReplaceRange(Array.Empty<ScewinToken>());
            return;
        }

        var filter = SystemDevicesSubCategory ?? "All";
        if (filter == "All")
        {
            FilteredSystemDevicesTokens.ReplaceRange(SystemDevicesTokens);
        }
        else
        {
            var matches = new List<ScewinToken>();
            foreach (var t in SystemDevicesTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.Category, filter, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(t);
                }
            }
            FilteredSystemDevicesTokens.ReplaceRange(matches);
        }
    }

    private void UpdateMemoryFilter()
    {
        if (CurrentDump == null)
        {
            FilteredPrimaryCbsMemoryTokens.ReplaceRange(Array.Empty<ScewinToken>());
            FilteredMsiOverlayMemoryTokens.ReplaceRange(Array.Empty<ScewinToken>());
            FilteredPbsDuplicateMemoryTokens.ReplaceRange(Array.Empty<ScewinToken>());
            FilteredGeneralMemoryTokens.ReplaceRange(Array.Empty<ScewinToken>());
            FilteredMemoryTokens.ReplaceRange(Array.Empty<ScewinToken>());
            OnPropertyChanged(nameof(HasFilteredPrimaryCbsTokens));
            OnPropertyChanged(nameof(HasFilteredMsiOverlayTokens));
            OnPropertyChanged(nameof(HasFilteredPbsDuplicateTokens));
            OnPropertyChanged(nameof(HasFilteredGeneralMemoryTokens));
            OnPropertyChanged(nameof(HasFilteredMemoryTokens));
            return;
        }

        var filter = MemorySubCategory ?? "All";
        var tier = MemoryTierFilter ?? "All";

        if (filter == "All")
        {
            FilteredPrimaryCbsMemoryTokens.ReplaceRange(PrimaryCbsMemoryTokens);
            FilteredMsiOverlayMemoryTokens.ReplaceRange(MsiOverlayMemoryTokens);
            FilteredPbsDuplicateMemoryTokens.ReplaceRange(PbsDuplicateMemoryTokens);
            FilteredGeneralMemoryTokens.ReplaceRange(GeneralMemoryTokens);

            switch (tier)
            {
                case "Tier1Cbs":
                    FilteredMemoryTokens.ReplaceRange(PrimaryCbsMemoryTokens);
                    break;
                case "Tier2Msi":
                    FilteredMemoryTokens.ReplaceRange(MsiOverlayMemoryTokens);
                    break;
                case "Tier3Pbs":
                    FilteredMemoryTokens.ReplaceRange(PbsDuplicateMemoryTokens);
                    break;
                case "General":
                    FilteredMemoryTokens.ReplaceRange(GeneralMemoryTokens);
                    break;
                default:
                    FilteredMemoryTokens.ReplaceRange(MemoryTokens);
                    break;
            }
        }
        else
        {
            var cbs = new List<ScewinToken>();
            foreach (var t in PrimaryCbsMemoryTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase))
                    cbs.Add(t);
            }
            FilteredPrimaryCbsMemoryTokens.ReplaceRange(cbs);

            var msi = new List<ScewinToken>();
            foreach (var t in MsiOverlayMemoryTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase))
                    msi.Add(t);
            }
            FilteredMsiOverlayMemoryTokens.ReplaceRange(msi);

            var pbs = new List<ScewinToken>();
            foreach (var t in PbsDuplicateMemoryTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase))
                    pbs.Add(t);
            }
            FilteredPbsDuplicateMemoryTokens.ReplaceRange(pbs);

            var gen = new List<ScewinToken>();
            foreach (var t in GeneralMemoryTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase))
                    gen.Add(t);
            }
            FilteredGeneralMemoryTokens.ReplaceRange(gen);

            var mem = new List<ScewinToken>();
            foreach (var t in MemoryTokens)
            {
                if (string.Equals(t.SubCategory, filter, StringComparison.OrdinalIgnoreCase))
                    mem.Add(t);
            }

            switch (tier)
            {
                case "Tier1Cbs":
                    FilteredMemoryTokens.ReplaceRange(cbs);
                    break;
                case "Tier2Msi":
                    FilteredMemoryTokens.ReplaceRange(msi);
                    break;
                case "Tier3Pbs":
                    FilteredMemoryTokens.ReplaceRange(pbs);
                    break;
                case "General":
                    FilteredMemoryTokens.ReplaceRange(gen);
                    break;
                default:
                    FilteredMemoryTokens.ReplaceRange(mem);
                    break;
            }
        }

        OnPropertyChanged(nameof(HasFilteredPrimaryCbsTokens));
        OnPropertyChanged(nameof(HasFilteredMsiOverlayTokens));
        OnPropertyChanged(nameof(HasFilteredPbsDuplicateTokens));
        OnPropertyChanged(nameof(HasFilteredGeneralMemoryTokens));
        OnPropertyChanged(nameof(HasFilteredMemoryTokens));
    }

    public void TriggerRawFilterDebounced(int? overrideDelayMs = null)
    {
        if (_disposed) return;

        var cts = new CancellationTokenSource();
        var previousCts = Interlocked.Exchange(ref _searchCts, cts);
        if (previousCts != null)
        {
            try { previousCts.Cancel(); } catch { }
            try { previousCts.Dispose(); } catch { }
        }

        var token = cts.Token;
        int delay = overrideDelayMs ?? SearchDebounceDelayMs;

        CurrentSearchTask = ExecuteSearchFilterAsync(delay, token);
    }

    private async Task ExecuteSearchFilterAsync(int delayMs, CancellationToken cancellationToken)
    {
        try
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
            }

            if (_disposed || cancellationToken.IsCancellationRequested) return;

            var tokens = CurrentDump?.Tokens;
            if (tokens == null || tokens.Count == 0)
            {
                FilteredRawTokens.ReplaceRange(Array.Empty<ScewinToken>());
                return;
            }

            var query = (RawSearchQuery ?? string.Empty).Trim();
            var category = RawCategoryFilter ?? "All";
            var onlyModified = RawOnlyModified;

            if (string.IsNullOrEmpty(query) && category == "All" && !onlyModified)
            {
                var uiDispatcher = Application.Current?.Dispatcher;
                if (uiDispatcher != null && !uiDispatcher.CheckAccess())
                {
                    if (uiDispatcher.HasShutdownStarted || uiDispatcher.HasShutdownFinished) return;
                    await uiDispatcher.InvokeAsync(() =>
                    {
                        if (!_disposed && !cancellationToken.IsCancellationRequested)
                        {
                            FilteredRawTokens.ReplaceRange(tokens);
                        }
                    });
                }
                else
                {
                    FilteredRawTokens.ReplaceRange(tokens);
                }
                return;
            }

            // Perform 4000-token search matching on background thread Task.Run
            var matches = await Task.Run(() =>
            {
                var result = new List<ScewinToken>();
                foreach (var t in tokens)
                {
                    if (_disposed || cancellationToken.IsCancellationRequested) return result;

                    if (onlyModified && !t.IsModified) continue;

                    if (category != "All" &&
                        !string.Equals(t.Category, category, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(t.SubCategory, category, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(query))
                    {
                        bool match = (t.Question?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (t.TokenId?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (t.Offset?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (t.HelpString?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (t.CurrentDisplayValue?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (t.SubCategory?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

                        if (!match) continue;
                    }

                    result.Add(t);
                }
                return result;
            }, cancellationToken);

            if (_disposed || cancellationToken.IsCancellationRequested) return;

            // Call FilteredRawTokens.ReplaceRange(matches) on the UI Dispatcher
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
                await dispatcher.InvokeAsync(() =>
                {
                    if (!_disposed && !cancellationToken.IsCancellationRequested)
                    {
                        FilteredRawTokens.ReplaceRange(matches);
                    }
                });
            }
            else
            {
                FilteredRawTokens.ReplaceRange(matches);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected cancellation on debouncing
        }
        catch (ObjectDisposedException)
        {
            // Expected if disposed during rapid cancellation
        }
    }

    public void UpdateRawFilter(bool immediate = true)
    {
        if (immediate)
        {
            var previousCts = Interlocked.Exchange(ref _searchCts, null);
            if (previousCts != null)
            {
                try { previousCts.Cancel(); } catch { }
                try { previousCts.Dispose(); } catch { }
            }

            var tokens = CurrentDump?.Tokens;
            if (tokens == null || tokens.Count == 0)
            {
                FilteredRawTokens.ReplaceRange(Array.Empty<ScewinToken>());
                return;
            }

            var query = (RawSearchQuery ?? string.Empty).Trim();
            var category = RawCategoryFilter ?? "All";
            var onlyModified = RawOnlyModified;

            if (string.IsNullOrEmpty(query) && category == "All" && !onlyModified)
            {
                FilteredRawTokens.ReplaceRange(tokens);
                return;
            }

            var matches = new List<ScewinToken>();
            foreach (var t in tokens)
            {
                if (onlyModified && !t.IsModified) continue;

                if (category != "All" &&
                    !string.Equals(t.Category, category, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(t.SubCategory, category, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(query))
                {
                    bool match = (t.Question?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (t.TokenId?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (t.Offset?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (t.HelpString?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (t.CurrentDisplayValue?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (t.SubCategory?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

                    if (!match) continue;
                }

                matches.Add(t);
            }

            FilteredRawTokens.ReplaceRange(matches);
        }
        else
        {
            TriggerRawFilterDebounced();
        }
    }

    // ==========================================
    // Dual Dump Comparison Commands & Logic
    // ==========================================

    private CancellationTokenSource? _comparisonSearchCts;

    [RelayCommand]
    public async Task LoadComparisonDumpA()
    {
        var ofd = new OpenFileDialog
        {
            Title = "Выберите дамп BIOS для Профиля А",
            Filter = "BIOS NVRAM Dumps (*.txt)|*.txt|All Files (*.*)|*.*"
        };

        if (ofd.ShowDialog() == true)
        {
            try
            {
                var filePath = ofd.FileName;
                var dump = await Task.Run(() =>
                {
                    var content = File.ReadAllText(filePath);
                    return _parser.Parse(content, filePath);
                });
                ComparisonDumpAPath = filePath;
                ComparisonDumpA = dump;
                if (CanRunComparison)
                {
                    RunComparison();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка при загрузке дампа: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    public void UseCurrentDumpAsA()
    {
        if (CurrentDump == null)
        {
            MessageBox.Show("Текущий дамп BIOS не загружен. Загрузите дамп или считайте его из BIOS.", "Сравнение дампов", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ComparisonDumpAPath = !string.IsNullOrEmpty(CurrentDump.FilePath) ? CurrentDump.FilePath : L10n["Diff_ProfileA_Short"];
        ComparisonDumpA = CurrentDump;
        if (CanRunComparison)
        {
            RunComparison();
        }
    }

    [RelayCommand]
    public async Task LoadComparisonDumpB()
    {
        var ofd = new OpenFileDialog
        {
            Title = "Выберите дамп BIOS для Профиля Б (например, профиль друга)",
            Filter = "BIOS NVRAM Dumps (*.txt)|*.txt|All Files (*.*)|*.*"
        };

        if (ofd.ShowDialog() == true)
        {
            try
            {
                var filePath = ofd.FileName;
                var dump = await Task.Run(() =>
                {
                    var content = File.ReadAllText(filePath);
                    return _parser.Parse(content, filePath);
                });
                ComparisonDumpBPath = filePath;
                ComparisonDumpB = dump;
                if (CanRunComparison)
                {
                    RunComparison();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка при загрузке дампа: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    public void SwapComparisonDumps()
    {
        if (ComparisonDumpA == null && ComparisonDumpB == null) return;

        var oldA = ComparisonDumpA;
        var oldAPath = ComparisonDumpAPath;
        var oldB = ComparisonDumpB;
        var oldBPath = ComparisonDumpBPath;

        ComparisonDumpAPath = oldBPath;
        ComparisonDumpA = oldB;
        ComparisonDumpBPath = oldAPath;
        ComparisonDumpB = oldA;

        if (CanRunComparison)
        {
            RunComparison();
        }
    }

    [RelayCommand]
    public void ApplyComparisonValueFromB(DumpComparisonItem? item)
    {
        if (item == null || item.TokenRefB == null) return;

        if (CurrentDump == null)
        {
            MessageBox.Show(L10n["Diff_ApplyNeedCurrentDump"], L10n["Diff_CompareTitle"], MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Resolve target token inside CurrentDump
        ScewinToken? targetToken = null;
        if (item.TokenRefA != null && ReferenceEquals(ComparisonDumpA, CurrentDump))
        {
            targetToken = item.TokenRefA;
        }
        else if (item.TokenRefA != null)
        {
            targetToken = CurrentDump.Tokens.FirstOrDefault(t =>
                !string.IsNullOrWhiteSpace(item.TokenA) &&
                string.Equals(t.TokenId, item.TokenA, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(t.Offset, item.OffsetA, StringComparison.OrdinalIgnoreCase))
                ?? CurrentDump.Tokens.FirstOrDefault(t =>
                    string.Equals(t.DisplayTitle, item.Question, StringComparison.OrdinalIgnoreCase) &&
                    t.HasOptions == item.TokenRefA.HasOptions);
        }

        if (targetToken == null)
        {
            MessageBox.Show(L10n["Diff_ApplyNeedCurrentDump"], L10n["Diff_CompareTitle"], MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var sourceB = item.TokenRefB;
        if (targetToken.HasOptions)
        {
            var matchedOption = sourceB.HasOptions && sourceB.CurrentOption != null
                ? DumpComparisonItem.FindCompatibleOption(targetToken, sourceB.CurrentOption)
                : null;

            if (matchedOption == null)
            {
                MessageBox.Show(
                    L10n.Get("Diff_ApplyIncompatible", item.ValueB),
                    L10n["Diff_CompareTitle"],
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            targetToken.CurrentOption = matchedOption;
            item.ValueA = matchedOption.FormattedDisplayText;
        }
        else if (!sourceB.HasOptions)
        {
            var newVal = sourceB.CustomNumericValue ?? sourceB.OriginalNumericValue ?? string.Empty;
            targetToken.CustomNumericValue = newVal;
            item.ValueA = targetToken.CurrentDisplayValue;
        }
        else
        {
            MessageBox.Show(
                L10n.Get("Diff_ApplyIncompatible", item.ValueB),
                L10n["Diff_CompareTitle"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        // Update item status and comparison summary counters live
        item.Status = ComparisonStatus.Equal;
        RecalculateComparisonCounts();
        if (ComparisonFilter == "Different")
        {
            UpdateComparisonFilter(immediate: true);
        }
    }

    private void RecalculateComparisonCounts()
    {
        TotalComparedCount = AllComparisonItems.Count;
        DifferentCount = AllComparisonItems.Count(i => i.IsDifferent);
        EqualCount = AllComparisonItems.Count(i => i.IsEqual);
        OnlyInACount = AllComparisonItems.Count(i => i.IsOnlyInA);
        OnlyInBCount = AllComparisonItems.Count(i => i.IsOnlyInB);
        OnPropertyChanged(nameof(HasComparisonResults));
    }

    [RelayCommand]
    public void RunComparison()
    {
        if (ComparisonDumpA == null || ComparisonDumpB == null)
        {
            MessageBox.Show("Пожалуйста, загрузите оба дампа (Профиль А и Профиль Б) перед запуском сравнения.", "Сравнение дампов", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var items = _dumpComparer.Compare(ComparisonDumpA, ComparisonDumpB);
        TotalComparedCount = items.Count;
        DifferentCount = items.Count(i => i.IsDifferent);
        EqualCount = items.Count(i => i.IsEqual);
        OnlyInACount = items.Count(i => i.IsOnlyInA);
        OnlyInBCount = items.Count(i => i.IsOnlyInB);

        OnPropertyChanged(nameof(HasComparisonResults));

        AllComparisonItems.ReplaceRange(items);
        UpdateComparisonFilter(immediate: true);
    }

    [RelayCommand]
    public void SetComparisonFilter(string filter)
    {
        ComparisonFilter = filter;
    }

    public void TriggerComparisonFilterDebounced(int delayMs = 120)
    {
        if (_disposed) return;

        var cts = new CancellationTokenSource();
        var previousCts = Interlocked.Exchange(ref _comparisonSearchCts, cts);
        if (previousCts != null)
        {
            try { previousCts.Cancel(); } catch { }
            try { previousCts.Dispose(); } catch { }
        }

        var token = cts.Token;

        _ = ExecuteComparisonFilterAsync(delayMs, token);
    }

    private async Task ExecuteComparisonFilterAsync(int delayMs, CancellationToken cancellationToken)
    {
        try
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
            }

            if (_disposed || cancellationToken.IsCancellationRequested) return;

            var all = AllComparisonItems.ToList();
            var filter = ComparisonFilter ?? "All";
            var query = (ComparisonSearchQuery ?? string.Empty).Trim();

            var matches = await Task.Run(() =>
            {
                var list = new List<DumpComparisonItem>();
                foreach (var item in all)
                {
                    if (_disposed || cancellationToken.IsCancellationRequested) return list;

                    // Status filter
                    if (filter == "Different" && !item.IsDifferent) continue;
                    if (filter == "Equal" && !item.IsEqual) continue;
                    if (filter == "OnlyA" && !item.IsOnlyInA) continue;
                    if (filter == "OnlyB" && !item.IsOnlyInB) continue;

                    // Search query filter
                    if (!string.IsNullOrEmpty(query))
                    {
                        bool match = (item.Question?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.ValueA?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.ValueB?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.TokenA?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.TokenB?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.OffsetA?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.OffsetB?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.Category?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.SubCategory?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (item.HelpString?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

                        if (!match) continue;
                    }

                    list.Add(item);
                }
                return list;
            }, cancellationToken);

            if (_disposed || cancellationToken.IsCancellationRequested) return;

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
                await dispatcher.InvokeAsync(() =>
                {
                    if (!_disposed && !cancellationToken.IsCancellationRequested)
                    {
                        FilteredComparisonItems.ReplaceRange(matches);
                    }
                });
            }
            else
            {
                FilteredComparisonItems.ReplaceRange(matches);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    public void UpdateComparisonFilter(bool immediate = true)
    {
        if (immediate)
        {
            var previousCts = Interlocked.Exchange(ref _comparisonSearchCts, null);
            if (previousCts != null)
            {
                try { previousCts.Cancel(); } catch { }
                try { previousCts.Dispose(); } catch { }
            }

            var filter = ComparisonFilter ?? "All";
            var query = (ComparisonSearchQuery ?? string.Empty).Trim();

            var matches = new List<DumpComparisonItem>();
            foreach (var item in AllComparisonItems)
            {
                if (filter == "Different" && !item.IsDifferent) continue;
                if (filter == "Equal" && !item.IsEqual) continue;
                if (filter == "OnlyA" && !item.IsOnlyInA) continue;
                if (filter == "OnlyB" && !item.IsOnlyInB) continue;

                if (!string.IsNullOrEmpty(query))
                {
                    bool match = (item.Question?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.ValueA?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.ValueB?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.TokenA?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.TokenB?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.OffsetA?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.OffsetB?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.Category?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.SubCategory?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (item.HelpString?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

                    if (!match) continue;
                }

                matches.Add(item);
            }

            FilteredComparisonItems.ReplaceRange(matches);
        }
        else
        {
            TriggerComparisonFilterDebounced();
        }
    }

    internal static string EscapeCsvField(string? value)
    {
        var s = value ?? string.Empty;
        if (s.Length > 0)
        {
            char first = s[0];
            bool isFormulaTrigger = first == '=' || first == '+' || first == '@' || first == '\t' || first == '\r' ||
                                    (first == '-' && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
            if (isFormulaTrigger)
            {
                s = "'" + s;
            }
        }
        return $"\"{s.Replace("\"", "\"\"")}\"";
    }

    [RelayCommand]
    public void ExportComparisonReport()
    {
        if (AllComparisonItems.Count == 0)
        {
            MessageBox.Show("Нет данных для экспорта. Выполните сравнение двух дампов.", "Экспорт отчета", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var sfd = new SaveFileDialog
        {
            Title = "Сохранить отчет сравнения дампов BIOS",
            Filter = "Текстовый отчет (*.txt)|*.txt|Таблица CSV (*.csv)|*.csv|Все файлы (*.*)|*.*",
            FileName = $"BIOS_Comparison_Report_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };

        if (sfd.ShowDialog() == true)
        {
            try
            {
                var isCsv = sfd.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
                var sb = new System.Text.StringBuilder();

                if (isCsv)
                {
                    sb.AppendLine("Статус,Категория,Параметр,Значение_в_Дамп_А,Токен_А,Смещение_А,Значение_в_Дамп_Б,Токен_Б,Смещение_Б,Описание");
                    foreach (var item in AllComparisonItems)
                    {
                        sb.AppendLine($"{EscapeCsvField(item.StatusBadgeText)},{EscapeCsvField(item.Category)},{EscapeCsvField(item.Question)},{EscapeCsvField(item.ValueA)},{EscapeCsvField(item.TokenA)},{EscapeCsvField(item.OffsetA)},{EscapeCsvField(item.ValueB)},{EscapeCsvField(item.TokenB)},{EscapeCsvField(item.OffsetB)},{EscapeCsvField(item.HelpString)}");
                    }
                }
                else
                {
                    sb.AppendLine("================================================================================");
                    sb.AppendLine("SCEWIN Studio — Отчет сравнения двух дампов BIOS NVRAM");
                    sb.AppendLine("================================================================================");
                    sb.AppendLine($"Дата формирования : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    sb.AppendLine($"Профиль А         : {ComparisonDumpAPath}");
                    sb.AppendLine($"                    {ComparisonDumpAInfo}");
                    sb.AppendLine($"Профиль Б         : {ComparisonDumpBPath}");
                    sb.AppendLine($"                    {ComparisonDumpBInfo}");
                    sb.AppendLine("--------------------------------------------------------------------------------");
                    sb.AppendLine("СВОДНАЯ СТАТИСТИКА:");
                    sb.AppendLine($"• Всего параметров : {TotalComparedCount}");
                    sb.AppendLine($"• Различаются      : {DifferentCount}");
                    sb.AppendLine($"• Совпадают        : {EqualCount}");
                    sb.AppendLine($"• Только в А       : {OnlyInACount}");
                    sb.AppendLine($"• Только в Б       : {OnlyInBCount}");
                    sb.AppendLine("================================================================================");
                    sb.AppendLine();

                    var diffs = AllComparisonItems.Where(i => i.IsDifferent).ToList();
                    sb.AppendLine($"=== 1. РАЗЛИЧИЯ ({diffs.Count}) ===");
                    foreach (var d in diffs)
                    {
                        sb.AppendLine($"• [{d.Category}] {d.Question}");
                        sb.AppendLine($"    Дамп А : {d.ValueA}  (Token: 0x{d.TokenA}, Offset: 0x{d.OffsetA})");
                        sb.AppendLine($"    Дамп Б : {d.ValueB}  (Token: 0x{d.TokenB}, Offset: 0x{d.OffsetB})");
                    }
                    sb.AppendLine();

                    var onlyA = AllComparisonItems.Where(i => i.IsOnlyInA).ToList();
                    sb.AppendLine($"=== 2. ТОЛЬКО В ПРОФИЛЕ А ({onlyA.Count}) ===");
                    foreach (var a in onlyA)
                    {
                        sb.AppendLine($"• [{a.Category}] {a.Question} = {a.ValueA} (Token: 0x{a.TokenA}, Offset: 0x{a.OffsetA})");
                    }
                    sb.AppendLine();

                    var onlyB = AllComparisonItems.Where(i => i.IsOnlyInB).ToList();
                    sb.AppendLine($"=== 3. ТОЛЬКО В ПРОФИЛЕ Б ({onlyB.Count}) ===");
                    foreach (var b in onlyB)
                    {
                        sb.AppendLine($"• [{b.Category}] {b.Question} = {b.ValueB} (Token: 0x{b.TokenB}, Offset: 0x{b.OffsetB})");
                    }
                    sb.AppendLine();

                    var equals = AllComparisonItems.Where(i => i.IsEqual).ToList();
                    sb.AppendLine($"=== 4. СОВПАДАЮЩИЕ ПАРАМЕТРЫ ({equals.Count}) ===");
                    foreach (var eq in equals)
                    {
                        sb.AppendLine($"• [{eq.Category}] {eq.Question} = {eq.ValueA}");
                    }
                }

                File.WriteAllText(sfd.FileName, sb.ToString(), System.Text.Encoding.UTF8);
                MessageBox.Show($"Отчет успешно сохранен:\n{sfd.FileName}", "Отчет сохранен", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка при сохранении отчета: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void UpdateComparisonDumpAInfo()
    {
        ComparisonDumpAInfo = FormatDumpSummary(ComparisonDumpA, ComparisonDumpAPath);
    }

    private void UpdateComparisonDumpBInfo()
    {
        ComparisonDumpBInfo = FormatDumpSummary(ComparisonDumpB, ComparisonDumpBPath);
    }

    private string FormatDumpSummary(ScewinDump? dump, string path)
    {
        if (dump == null) return L10n["Diff_DumpNotLoaded"];
        ResolveDumpBoardIdentity(dump);

        var effectivePath = !string.IsNullOrWhiteSpace(path) ? path : dump.FilePath;
        var fileName = !string.IsNullOrWhiteSpace(effectivePath)
            ? Path.GetFileName(effectivePath)
            : (L10n.IsRussian ? "Дамп NVRAM" : "NVRAM Dump");
        var boardTag = dump.BoardIdentity.GetComparisonTag();
        var tokenCount = L10n.IsRussian
            ? $"{dump.Tokens.Count} параметров"
            : $"{dump.Tokens.Count} settings";
        var crc = !string.IsNullOrEmpty(dump.HiiCrc32) ? $"CRC32: {dump.HiiCrc32}" : string.Empty;
        var ver = !string.IsNullOrEmpty(dump.UtilityVersion) ? $"AMI v{dump.UtilityVersion}" : string.Empty;

        var parts = new List<string> { fileName };
        if (!string.IsNullOrEmpty(boardTag)) parts.Add(boardTag);
        parts.Add(tokenCount);
        if (!string.IsNullOrEmpty(crc)) parts.Add(crc);
        if (!string.IsNullOrEmpty(ver)) parts.Add(ver);
        return string.Join(" • ", parts);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        L10n.LanguageChanged -= OnLanguageChanged;
        PendingDiffs.CollectionChanged -= OnPendingDiffsCollectionChanged;

        if (CurrentDump != null)
        {
            foreach (var token in CurrentDump.Tokens)
            {
                token.PropertyChanged -= OnTokenPropertyChanged;
            }
        }

        var searchCts = Interlocked.Exchange(ref _searchCts, null);
        if (searchCts != null)
        {
            try { searchCts.Cancel(); } catch { }
            try { searchCts.Dispose(); } catch { }
        }

        var comparisonCts = Interlocked.Exchange(ref _comparisonSearchCts, null);
        if (comparisonCts != null)
        {
            try { comparisonCts.Cancel(); } catch { }
            try { comparisonCts.Dispose(); } catch { }
        }

        GC.SuppressFinalize(this);
    }
}
