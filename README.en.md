# ⚡ SCEWIN Studio (WPF · v2.1.0)

<div align="center">
  <img src="docs/screenshots/showcase_github_en.png" width="100%" alt="SCEWIN Studio v2.1 Showcase" />

  <br />

  [![Download](https://img.shields.io/badge/Download-Windows_x64_EXE-0078D4?logo=windows11&logoColor=white)](https://github.com/hiez1337/SCEWIN-Studio/releases/latest/download/SCEWIN_Studio.exe)
  [![Release](https://img.shields.io/github/v/release/hiez1337/SCEWIN-Studio?label=Release&color=1D6BFF)](https://github.com/hiez1337/SCEWIN-Studio/releases/latest)
  [![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
  [![WPF](https://img.shields.io/badge/WPF-ModernWpfUI_0.9.6-0078D4?logo=windows11&logoColor=white)](https://github.com/Kinnara/ModernWpf)
  [![UEFI](https://img.shields.io/badge/UEFI-AMI_Aptio_V-2EA043)](https://www.ami.com/)
  [![Build CI](https://github.com/hiez1337/SCEWIN-Studio/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/hiez1337/SCEWIN-Studio/actions/workflows/build.yml)

  <br />

  [🇷🇺 Русский](README.md) · **🇬🇧 English** · [📋 Changelog](CHANGELOG.md) · [🖼️ Screenshot Gallery](docs/screenshots/README.md)
</div>

---

## 📖 Project Overview

**SCEWIN Studio** is a native desktop configurator and diagnostic utility for Windows 10/11 designed to inspect, safely modify, and compare **UEFI NVRAM** setup variables on **AMI Aptio V** motherboards (AMD AM4/AM5 and modern Intel platforms). Built on top of the official **American Megatrends Setup Configuration Engine (AMISCE / SCEWIN)** driver stack, it provides direct access to hidden BIOS tuning controls right from Windows without rebooting into interactive UEFI Setup menus.

Version **v2.1.0** is built with **C# / .NET 8**, **WPF**, and **ModernWpfUI**, delivering hardware-virtualized browsing for **3,000–4,000+ NVRAM tokens**, **10 specialized BIOS tabs**, clear **`1×` vs `×N`** multiplicity badges with 1-click duplicate synchronization, 3-tier memory disambiguation (**AMD CBS / MSI OC Overlay / AMD PBS**), and a deterministic 7-pass dual dump comparison engine.

---

## 🖥️ Screens & Capabilities Summary

| Screen | Screenshot | Key Functionality | Implemented Components |
|:---|:---:|:---|:---|
| **1. Dashboard** | [Preview](docs/screenshots/01_dashboard.png) | Aptio V connection status, motherboard identity, BIOS version, HII CRC32, quick-tweak cards, collapsible `1×/×N` guide, and live Staged Changes drawer. | `DashboardView.xaml`, `DiffViewerControl.xaml`, `TokenCard.xaml` |
| **2. Overclocking & PBO** | [Preview](docs/screenshots/02_overclocking.png) | Precision Boost Overdrive modes, scalar multipliers, `PPT`/`TDC`/`EDC` power limits, CPU/GFX voltages, and per-core Curve Optimizer offsets. | `OverclockingView.xaml`, chip filters, numeric steppers, `×N` sync |
| **3. Memory & Timings** | [Preview](docs/screenshots/03_memory_tuning.png) | Primary/secondary/tertiary timings, `FCLK`/`UCLK`, `ProcODT`/`Rtt*` terminations, split across **AMD CBS**, **MSI Click BIOS (`0=Auto`)**, and **AMD PBS**. | `MemoryView.xaml`, 3-tier detector, collapsible `Expander` panels |
| **4. PCIe & ASPM** | [Preview](docs/screenshots/04_pcie_power.png) | `ASPM L0s/L1/L1 Substates`, `Resizable BAR`, `Above 4G Decoding`, slot bifurcation, `xGMI`, and `D3Cold` power states. | `PciePowerView.xaml`, `ScewinParser` (PCIe domain classifier) |
| **5. CPU & C-States** | [Preview](docs/screenshots/05_cpu_power.png) | `Global C-State Control`, `DF C-States`, `CPB`, autonomous `CPPC` frequency control, `NUMA`, `Opcache`, and platform sleep profiles. | `CpuPowerView.xaml`, `TokenCard.xaml`, `Optimal` badges |
| **6. Cooling & VRM** | [Preview](docs/screenshots/06_cooling_vrm.png) | `Smart Fan` thermal profiles, temperature ceilings (`TjMax`, `Tskin`), VRM power control, and `Loadline Calibration`. | `CoolingPowerView.xaml`, thermal & VRM domain rules |
| **7. Peripherals & Boot** | [Preview](docs/screenshots/07_system_devices.png) | USB/XHCI/Thunderbolt, networking (LAN/Wi-Fi/BT), audio/RGB, `Fast Boot`/`CSM`, security (`fTPM`, `Secure Boot`, `IOMMU`, `DMA`), and `SATA`/`NVMe`/`RAID`. | `SystemDevicesView.xaml`, 6 subsystem filter chips |
| **8. All NVRAM Tokens** | [Preview](docs/screenshots/08_raw_tokens.png) | Full virtualized catalog of every firmware token with debounced async search across names, `TokenId`, hex offsets, and help strings. | `RawTokensView.xaml`, `ObservableRangeCollection`, debounced filter |
| **9. Profiles & Comparison** | [Preview](docs/screenshots/09_dual_dump_comparison.png) | Side-by-side AM4/AM5 dump comparison, difference breakdown, 1-click **“← Apply from B”**, **“⇄ Swap A ↔ B”**, and delta/CSV report export. | `ProfilesDiffView.xaml`, `DumpComparer` (7-pass matcher) |
| **10. Settings & Drivers** | [Preview](docs/screenshots/10_settings.png) | `SCEWIN_64.exe` path configuration, AMI kernel driver diagnostics, bundled package extraction, and instant UI language toggle (`RU` / `EN`). | `SettingsView.xaml`, `ScewinDetector`, `LocalizationService` |

<details>
<summary>🖼️ Expand full-size screenshots (1440×900)</summary>

<br />

**1. Dashboard & Live Diff Sidebar**
![Dashboard](docs/screenshots/01_dashboard.png)

**2. AMD Overclocking, PBO & Curve Optimizer**
![Overclocking](docs/screenshots/02_overclocking.png)

**3. Memory & Timings (AMD CBS / MSI OC / AMD PBS)**
![Memory Tuning](docs/screenshots/03_memory_tuning.png)

**4. PCIe Bus, ASPM & Bifurcation**
![PCIe and ASPM](docs/screenshots/04_pcie_power.png)

**5. CPU Power & C-States**
![CPU Power](docs/screenshots/05_cpu_power.png)

**6. Cooling, Smart Fan & VRM**
![Cooling and VRM](docs/screenshots/06_cooling_vrm.png)

**7. Peripherals, Security & Boot**
![Peripherals and Boot](docs/screenshots/07_system_devices.png)

**8. Raw NVRAM Tokens Catalog**
![Raw Tokens](docs/screenshots/08_raw_tokens.png)

**9. Dual BIOS Dump Comparison**
![Dual Dump Comparison](docs/screenshots/09_dual_dump_comparison.png)

**10. Settings & AMI Driver Diagnostics**
![Settings](docs/screenshots/10_settings.png)

</details>

---

## 🛠️ Tech Stack & Architecture

### Smart Classification, `1×`/`×N` Sync & Memory Tiers
- **Multiplicity Badges (`1×` vs `×N`)**: Every setting card displays a green **`1×`** badge (unique firmware token) or an amber **`×N (#k/N)`** badge (duplicated across PCIe ports or overlapping BIOS menus), paired with **“Show all (×N)”** and **“Apply to all (×N)”** actions for safe 1-click sync.
- **3-Tier Memory Disambiguation**: Automatically separates hardware-level **AMD CBS (`AmdSetup`, hex timings)**, vendor **MSI OC Engine / OEM overlays (`0 = Auto`)**, and **AMD PBS** duplicates to prevent conflicting writes across firmware layers.
- **7-Pass Dual Comparison Engine (`DumpComparer`)**: Deterministic matching pipeline (`TokenId + Offset` → `TokenId` → `HelpString` → `MemoryTier` → `SubCategory` → value type) with 1-click staging from Profile B.
- **High-Scale UI Performance**: Virtualized `VirtualizingPanel` + `ObservableRangeCollection` parsing **3,500–4,000 NVRAM tokens in under 350 ms** with responsive search and instant tab switching.

### Safety & Resilience Model
- **Pre-Write Original Backup**: Automatically writes a full timestamped backup of the **original** BIOS values before any NVRAM flash operation.
- **Staged Diff Review**: All edits accumulate in the right-hand review drawer with explicit confirmation and **HII CRC32** checksum validation.
- **Hardened Process Hygiene**: Uses `ProcessStartInfo.ArgumentList`, strict embedded `SCEWIN.zip` allowlist validation, Win32 Job Object isolation, `finally`-guaranteed temp diff cleanup, and CSV Formula Injection protection (`CWE-1236`).

### Modular Architecture (UI · Core · Firmware)
```text
┌──────────────────────────────┐     ┌──────────────────────────────┐     ┌──────────────────────────────┐
│    SCEWIN Studio (WPF UI)    │     │   Core Engine (.NET 8 / C#)  │     │   AMI Aptio V & Storage      │
│  10 Views · MVVM · Diff Dock │────▶│  Parser · Comparer · Runner  │────▶│  SCEWIN_64 · %LocalAppData%  │
├──────────────────────────────┤     ├──────────────────────────────┤     ├──────────────────────────────┤
│ • ModernWpfUI (Dark Fluent)  │     │ • 10-domain token classifier │     │ • amifldrv64 / amigendrv64   │
│ • CommunityToolkit.Mvvm      │     │ • 3-tier DRAM disambiguator  │     │ • Timestamped CRC32 backups  │
│ • Virtualized 4,000+ tokens  │     │ • 7-pass DumpComparer engine │     │ • Atomic settings.json       │
│ • Live RU / EN localization  │     │ • Minimal diff script writer │     │ • Isolated temp diff scripts │
└──────────────────────────────┘     └──────────────────────────────┘     └──────────────────────────────┘
```

---

## 🚀 Installation & Usage

### 1. Pre-built Windows x64 Binary (Recommended)
1. Download the standalone **[SCEWIN_Studio.exe](https://github.com/hiez1337/SCEWIN-Studio/releases/latest/download/SCEWIN_Studio.exe)** from [GitHub Releases](https://github.com/hiez1337/SCEWIN-Studio/releases/latest) — no `.NET` installation required (`SelfContained.zip` and compact `FrameworkDependent.zip` archives are also published).
2. Run `SCEWIN_Studio.exe` **as Administrator** for live NVRAM reads/writes via the AMI kernel driver (offline dump inspection and comparison run without elevation).
3. Click **“Read from BIOS”** to dump current NVRAM variables, or click **“Open Dump File...”** to inspect an existing export.
4. Adjust settings across domain tabs and review all queued edits in the right-hand **Staged Changes (Diff)** panel.
5. Click **“Apply Changes to NVRAM”** (or export a minimal delta script) and reboot for firmware changes to take effect.

### 2. Building from Source & Running Tests
**Prerequisites**: Windows 10 (build 19041+) or Windows 11 (x64), [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Clone repository
git clone https://github.com/hiez1337/SCEWIN-Studio.git
cd SCEWIN-Studio

# Run the xUnit test suite (189+ tests including UI layout audit)
dotnet test SCEWIN_Studio.sln -c Release

# Build solution in Release configuration
dotnet build SCEWIN_Studio.sln -c Release

# Publish self-contained single-file executable
dotnet publish src/SCEWIN_Studio/SCEWIN_Studio.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./publish/self-contained
```

The automated test suite validates real **AMD AM4 (B550)** and **AM5 (X670/B650)** firmware exports, parser throughput (3,500–4,000 tokens under 350 ms), 7-pass diff matching, security regressions, RU/EN localization integrity, and geometric UI layout audits at `1300×820` and `1920×1080`.

---

## 🔐 Local Data, Privileges & Disclaimer

- **System Requirements**: Windows 10 (19041+) or Windows 11 64-bit, **AMI Aptio V UEFI** motherboard firmware.
- **Administrative Privileges**: Required only when invoking the AMI kernel driver (`amifldrv64.sys` / `amigendrv64.sys`) for live NVRAM operations; offline inspection and comparison work as a standard user.
- **Local Storage**: Settings, automatic pre-write NVRAM backups, and temporary diff scripts are stored under `%LocalAppData%\SCEWIN_Studio` (temporary write scripts are cleaned up automatically in `finally`).
- **Disclaimer**: SCEWIN Studio writes directly to UEFI NVRAM registers. Applying incompatible timings, voltages, or bus dividers may prevent POST and require a physical **Clear CMOS** reset. Always keep a verified backup dump and apply experimental tweaks in small batches.
