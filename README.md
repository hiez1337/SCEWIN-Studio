# ⚡ SCEWIN Studio (WPF · v2.1.1)

<div align="center">
  <img src="docs/screenshots/showcase_github.png" width="100%" alt="SCEWIN Studio v2.1 Showcase" />

  <br />

  [![Download](https://img.shields.io/badge/Скачать-Windows_x64_EXE-0078D4?logo=windows11&logoColor=white)](https://github.com/hiez1337/SCEWIN-Studio/releases/latest/download/SCEWIN_Studio.exe)
  [![Release](https://img.shields.io/github/v/release/hiez1337/SCEWIN-Studio?label=Release&color=1D6BFF)](https://github.com/hiez1337/SCEWIN-Studio/releases/latest)
  [![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
  [![WPF](https://img.shields.io/badge/WPF-ModernWpfUI_0.9.6-0078D4?logo=windows11&logoColor=white)](https://github.com/Kinnara/ModernWpf)
  [![UEFI](https://img.shields.io/badge/UEFI-AMI_Aptio_V-2EA043)](https://www.ami.com/)
  [![Build CI](https://github.com/hiez1337/SCEWIN-Studio/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/hiez1337/SCEWIN-Studio/actions/workflows/build.yml)

  <br />

  **🇷🇺 Русский** · [🇬🇧 English](README.en.md) · [📋 История изменений](CHANGELOG.md) · [🖼️ Галерея скриншотов](docs/screenshots/README.md)
</div>

---

## 📖 Обзор проекта

**SCEWIN Studio** — нативный графический конфигуратор и диагностическая утилита для Windows 10/11, предназначенная для инспекции, безопасной модификации и сравнительного анализа переменных **UEFI NVRAM** на материнских платах с прошивкой **AMI Aptio V** (AMD AM4/AM5 и современные платформы Intel). Приложение работает поверх официального стека **American Megatrends Setup Configuration Engine (AMISCE / SCEWIN)**, открывая прямой доступ к скрытым параметрам BIOS прямо из Windows — без перезагрузки и навигации по вложенным меню прошивки.

Версия **v2.1.0** построена на **C# / .NET 8**, **WPF** и **ModernWpfUI** с аппаратной виртуализацией списков на **3 000–4 000+ токенов**, **10 профильными разделами BIOS**, умной индикацией кратности **`1×` vs `×N`** с синхронизацией дубликатов в 1 клик, трёхуровневым разделением таймингов памяти (**AMD CBS / MSI OC Overlay / AMD PBS**) и 7-проходным движком двустороннего сравнения дампов.

---

## 🖥️ Сводка экранов и возможностей

| Экран | Скриншот | Ключевой функционал | Реализованные компоненты |
|:---|:---:|:---|:---|
| **1. Панель управления** | [Просмотр](docs/screenshots/01_dashboard.png) | Статус подключения к Aptio V, модель платы, версия BIOS, HII CRC32, быстрые твики, памятка `1×/×N` и живая боковая панель ожидающих изменений. | `DashboardView.xaml`, `DiffViewerControl.xaml`, `TokenCard.xaml` |
| **2. Разгон AMD и PBO** | [Просмотр](docs/screenshots/02_overclocking.png) | Режимы Precision Boost Overdrive, скаляр, лимиты мощности (`PPT`/`TDC`/`EDC`), напряжения CPU/GFX и поканальные оффсеты Curve Optimizer. | `OverclockingView.xaml`, чип-фильтры, степперы, синхронизация `×N` |
| **3. Память и тайминги** | [Просмотр](docs/screenshots/03_memory_tuning.png) | Первичные/вторичные/третичные тайминги, `FCLK`/`UCLK`, сопротивления `ProcODT`/`Rtt*`, разделение на **AMD CBS**, **MSI Click BIOS (`0=Auto`)** и **AMD PBS**. | `MemoryView.xaml`, детектор уровней памяти, свёртываемые `Expander` |
| **4. PCIe и линии (ASPM)** | [Просмотр](docs/screenshots/04_pcie_power.png) | Управление состояниями `ASPM L0s/L1/L1 Substates`, `Resizable BAR`, `Above 4G Decoding`, бифуркация слотов, `xGMI` и `D3Cold`. | `PciePowerView.xaml`, `ScewinParser` (классификатор PCIe) |
| **5. Процессор и C-States** | [Просмотр](docs/screenshots/05_cpu_power.png) | `Global C-State Control`, `DF C-States`, `CPB`, автономное управление частотами `CPPC`, `NUMA`, `Opcache` и профили сна. | `CpuPowerView.xaml`, `TokenCard.xaml`, бейджи `Optimal` |
| **6. Охлаждение и VRM** | [Просмотр](docs/screenshots/06_cooling_vrm.png) | Профили вентиляторов `Smart Fan`, температурные лимиты (`TjMax`, `Tskin`), питание VRM и `Loadline Calibration`. | `CoolingPowerView.xaml`, категоризация теплопакета и VRM |
| **7. Периферия и Загрузка** | [Просмотр](docs/screenshots/07_system_devices.png) | USB/XHCI/Thunderbolt, сеть (LAN/Wi-Fi/BT), звук/RGB, `Fast Boot`/`CSM`, безопасность (`fTPM`, `Secure Boot`, `IOMMU`, `DMA`) и `SATA`/`NVMe`/`RAID`. | `SystemDevicesView.xaml`, 6 тематических фильтров подсистем |
| **8. Все токены NVRAM** | [Просмотр](docs/screenshots/08_raw_tokens.png) | Полный виртуализированный каталог всех переменных прошивки с мгновенным асинхронным поиском по имени, `TokenId`, `Offset` и подсказкам. | `RawTokensView.xaml`, `ObservableRangeCollection`, дебаунс поиска |
| **9. Профили и Сравнение** | [Просмотр](docs/screenshots/09_dual_dump_comparison.png) | Двустороннее сравнение двух дампов AM4/AM5, статистика различий, кнопка **«← Взять из Б»**, обмен **«⇄ А ↔ Б»** и экспорт дельты / CSV. | `ProfilesDiffView.xaml`, `DumpComparer` (7-проходный матчер) |
| **10. Настройки и драйверы** | [Просмотр](docs/screenshots/10_settings.png) | Путь к `SCEWIN_64.exe`, диагностика драйверов ядра AMI, распаковка встроенного комплекта и переключение языка интерфейса (`RU` / `EN`). | `SettingsView.xaml`, `ScewinDetector`, `LocalizationService` |

<details>
<summary>🖼️ Развернуть полноразмерные скриншоты (1440×900)</summary>

<br />

**1. Панель управления и боковая панель Diff**
![Панель управления](docs/screenshots/01_dashboard.png)

**2. Разгон AMD, PBO и Curve Optimizer**
![Разгон и PBO](docs/screenshots/02_overclocking.png)

**3. Память и тайминги (AMD CBS / MSI OC / AMD PBS)**
![Память и тайминги](docs/screenshots/03_memory_tuning.png)

**4. Шина PCIe, ASPM и бифуркация**
![PCIe и ASPM](docs/screenshots/04_pcie_power.png)

**5. Процессор и C-States**
![Процессор и C-States](docs/screenshots/05_cpu_power.png)

**6. Охлаждение, Smart Fan и VRM**
![Охлаждение и VRM](docs/screenshots/06_cooling_vrm.png)

**7. Периферия, безопасность и загрузка**
![Периферия и Загрузка](docs/screenshots/07_system_devices.png)

**8. Полный каталог токенов NVRAM**
![Все токены NVRAM](docs/screenshots/08_raw_tokens.png)

**9. Двустороннее сравнение дампов BIOS**
![Сравнение дампов](docs/screenshots/09_dual_dump_comparison.png)

**10. Настройки и диагностика драйверов AMI**
![Настройки](docs/screenshots/10_settings.png)

</details>

---

## 🛠️ Технологический стек и архитектура

### Интеллектуальная классификация, `1×`/`×N` и уровни памяти
- **Кратность параметров (`1×` vs `×N`)**: каждая карточка помечена зелёным **`1×`** (уникальный параметр) или янтарным **`×N (#k/N)`** (повторяющийся параметр по портам PCIe или дублирующимся меню). Кнопки **«Показать все (×N)»** и **«Применить ко всем (×N)»** позволяют безопасно синхронизировать совместимые копии в 1 клик.
- **Трёхуровневая дедупликация памяти**: автоматическое разделение аппаратных регистров **AMD CBS (`AmdSetup`, hex-значения)**, оверлеев **MSI OC Engine / OEM (`0 = Auto`)** и служебных дубликатов **AMD PBS**, исключающее конфликт настроек между слоями прошивки.
- **7-проходный движок сравнения (`DumpComparer`)**: детерминированное сопоставление дампов по цепочке `TokenId + Offset` → `TokenId` → `HelpString` → `MemoryTier` → `SubCategory` → тип значения с переносом совместимых опций в буфер изменений.
- **Производительность на больших дампах**: виртуализация `VirtualizingPanel` + `ObservableRangeCollection` и парсинг таблиц на **3 500–4 000 токенов менее чем за 350 мс** без подвисаний UI.

### Модель безопасности и отказоустойчивости
- **Автобэкап исходного состояния**: перед каждой записью в NVRAM сохраняется полный дамп **исходных** значений BIOS с меткой времени.
- **Буфер ожидающих изменений (Staged Diffs)**: правки накапливаются в правой панели и применяются только после явной проверки оператором, с валидацией контрольной суммы **HII CRC32**.
- **Гигиена привилегированных процессов**: передача аргументов через `ProcessStartInfo.ArgumentList`, проверка целостности встроенного архива `SCEWIN.zip`, изоляция через Win32 Job Object, удаление временных diff-скриптов в `finally` и защита CSV-отчётов от Formula Injection (`CWE-1236`).

### Модульная архитектура (UI · Core · Firmware)
```text
┌──────────────────────────────┐     ┌──────────────────────────────┐     ┌──────────────────────────────┐
│    SCEWIN Studio (WPF UI)    │     │   Core Engine (.NET 8 / C#)  │     │   AMI Aptio V & Storage      │
│  10 Views · MVVM · Diff Dock │────▶│  Parser · Comparer · Runner  │────▶│  SCEWIN_64 · %LocalAppData%  │
├──────────────────────────────┤     ├──────────────────────────────┤     ├──────────────────────────────┤
│ • ModernWpfUI (Dark Fluent)  │     │ • Классификатор 10 доменов   │     │ • amifldrv64 / amigendrv64   │
│ • CommunityToolkit.Mvvm      │     │ • 3-уровневый детектор DRAM  │     │ • Автобэкапы NVRAM с CRC32   │
│ • Виртуализация 4000+ строк  │     │ • 7-проходный DumpComparer   │     │ • settings.json (атомарно)   │
│ • Локализация RU / EN        │     │ • Генератор минимальных diff │     │ • Временные diff в изоляции  │
└──────────────────────────────┘     └──────────────────────────────┘     └──────────────────────────────┘
```

---

## 🚀 Установка и запуск

### 1. Готовая сборка для Windows x64 (рекомендуется)
1. Скачайте автономный **[SCEWIN_Studio.exe](https://github.com/hiez1337/SCEWIN-Studio/releases/latest/download/SCEWIN_Studio.exe)** со страницы [GitHub Releases](https://github.com/hiez1337/SCEWIN-Studio/releases/latest) — установка `.NET` не требуется (также доступны архивы `SelfContained.zip` и компактный `FrameworkDependent.zip` для систем с `.NET 8 Desktop Runtime`).
2. Запустите `SCEWIN_Studio.exe` **от имени администратора** (для чтения и записи живого NVRAM через драйвер AMI; офлайн-анализ и сравнение дампов работают без прав администратора).
3. Нажмите **«Считать из BIOS»** или откройте существующий текстовый дамп через **«Открыть файл дампа...»**.
4. Внесите нужные правки по разделам, проверьте итоговый список в правой панели **«Ожидающие изменения (Diff)»**.
5. Нажмите **«Применить изменения в NVRAM»** (или экспортируйте минимальный diff-скрипт) и перезагрузите ПК.

### 2. Сборка из исходников и тестирование
**Требования**: Windows 10 (сборка 19041+) или Windows 11 (x64), [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Клонирование репозитория
git clone https://github.com/hiez1337/SCEWIN-Studio.git
cd SCEWIN-Studio

# Запуск набора автоматических тестов xUnit (189+ тестов, включая UI-аудит)
dotnet test SCEWIN_Studio.sln -c Release

# Сборка решения в конфигурации Release
dotnet build SCEWIN_Studio.sln -c Release

# Публикация автономного Single-File EXE
dotnet publish src/SCEWIN_Studio/SCEWIN_Studio.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./publish/self-contained
```

Тестовый набор покрывает реальные дампы платформ **AMD AM4 (B550)** и **AM5 (X670/B650)**, бенчмарк парсера (3 500–4 000 токенов < 350 мс), 7-проходное сравнение дампов, проверки безопасности, целостность локализации RU/EN и геометрический аудит вёрстки на `1300×820` и `1920×1080`.

---

## 🔐 Локальные данные, права и ответственность

- **Системные требования**: Windows 10 (19041+) / Windows 11 64-bit, прошивка **AMI Aptio V UEFI**.
- **Права доступа**: права администратора нужны только для взаимодействия с драйвером ядра AMI (`amifldrv64.sys` / `amigendrv64.sys`); просмотр, поиск и сравнение дампов доступны в обычном режиме пользователя.
- **Локальные данные**: конфигурация, резервные копии NVRAM и временные diff-файлы хранятся в `%LocalAppData%\SCEWIN_Studio` (временные файлы записи автоматически удаляются после завершения команды).
- **Предупреждение об ответственности**: SCEWIN Studio выполняет прямую запись в энергонезависимую память UEFI NVRAM. Некорректные тайминги памяти, напряжения или частоты шин могут привести к невозможности прохождения POST и потребовать аппаратного сброса **Clear CMOS**. Всегда сохраняйте проверенный резервный дамп NVRAM перед экспериментальными правками и применяйте изменения небольшими группами.
