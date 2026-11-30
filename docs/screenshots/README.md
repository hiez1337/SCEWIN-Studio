# Скриншоты SCEWIN Studio

Все экраны сняты напрямую из WPF-интерфейса **SCEWIN Studio v2.1.0** в разрешении **1440×900** на реальных дампах BIOS (AM4 B550 / AM5) с демонстрацией боковой панели `Diff` и индикаторов `1×`/`×N`.

![SCEWIN Studio v2.1 Showcase](showcase_github.png)

| Экран | Описание | Файл |
|:---|:---|:---|
| **Витрина GitHub (RU)** | Композитный постер 4 ключевых экранов для `README.md` | [showcase_github.png](showcase_github.png) |
| **Витрина GitHub (EN)** | Англоязычный композитный постер для `README.en.md` | [showcase_github_en.png](showcase_github_en.png) |
| **1. Панель управления** | Статус Aptio V, HII CRC32, быстрые твики, памятка `1×/×N` и живой Diff | [01_dashboard.png](01_dashboard.png) |
| **2. Разгон AMD и PBO** | Лимиты `PPT`/`TDC`/`EDC`, скаляр PBO, напряжения и Curve Optimizer | [02_overclocking.png](02_overclocking.png) |
| **3. Память и тайминги** | Уровни AMD CBS, MSI OC Overlay (`0=Auto`) и AMD PBS с чип-фильтрами | [03_memory_tuning.png](03_memory_tuning.png) |
| **4. PCIe и ASPM** | Состояния ASPM L1, Resizable BAR, Above 4G и бифуркация слотов | [04_pcie_power.png](04_pcie_power.png) |
| **5. Процессор и C-States** | Global C-State Control, DF C-States, CPPC и профили энергосбережения | [05_cpu_power.png](05_cpu_power.png) |
| **6. Охлаждение и VRM** | Профили Smart Fan, температурные лимиты (`TjMax`) и VRM Loadline | [06_cooling_vrm.png](06_cooling_vrm.png) |
| **7. Периферия и Загрузка** | USB/XHCI, LAN/Wi-Fi, звук/RGB, Fast Boot/CSM, fTPM/IOMMU и NVMe/SATA | [07_system_devices.png](07_system_devices.png) |
| **8. Все токены NVRAM** | Виртуализированный каталог переменных с поиском по имени и смещениям | [08_raw_tokens.png](08_raw_tokens.png) |
| **9. Профили и Сравнение** | Двустороннее сравнение дампов BIOS, статистика и кнопка «← Взять из Б» | [09_dual_dump_comparison.png](09_dual_dump_comparison.png) |
| **10. Настройки и драйверы** | Путь к `SCEWIN_64.exe`, диагностика драйверов AMI и выбор языка | [10_settings.png](10_settings.png) |

## Обновление скриншотов и витрины

```powershell
# 1. Перерендерить все 10 экранов из актуального WPF UI
dotnet test tests/SCEWIN_Studio.Tests/SCEWIN_Studio.Tests.csproj -c Release --filter "FullyQualifiedName~RenderAllPagesToImages"

# 2. Пересобрать композитные витрины showcase_github.png и showcase_github_en.png
python scripts/generate_showcase.py
```
