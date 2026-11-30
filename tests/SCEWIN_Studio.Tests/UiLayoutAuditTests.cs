using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ModernWpf;
using SCEWIN_Studio.Services;
using SCEWIN_Studio.ViewModels;
using Xunit;

namespace SCEWIN_Studio.Tests;

[Collection("WpfUi")]
public class UiLayoutAuditTests
{
    private static readonly object _lock = new();
    private static Thread? _staThread;
    private static System.Windows.Threading.Dispatcher? _dispatcher;

    private static string FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SCEWIN_Studio.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return AppDomain.CurrentDomain.BaseDirectory;
    }

    private static void RunOnWpfThread(Action action)
    {
        lock (_lock)
        {
            if (_dispatcher == null)
            {
                // Reuse existing WPF Application.Current dispatcher if another test class already initialized it
                if (Application.Current != null)
                {
                    _dispatcher = Application.Current.Dispatcher;
                }
                else
                {
                    var readyEvent = new ManualResetEventSlim(false);
                    _staThread = new Thread(() =>
                    {
                        if (Application.Current == null)
                        {
                            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                            app.InitializeComponent();
                        }
                        ThemeManager.Current.ApplicationTheme = ApplicationTheme.Dark;
                        _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                        readyEvent.Set();
                        System.Windows.Threading.Dispatcher.Run();
                    });
                    _staThread.SetApartmentState(ApartmentState.STA);
                    _staThread.IsBackground = true;
                    _staThread.Start();
                    readyEvent.Wait();
                    readyEvent.Dispose();
                }
            }
        }

        Exception? thrown = null;
        _dispatcher!.Invoke(() =>
        {
            try { action(); }
            catch (Exception ex) { thrown = ex; }
        });

        if (thrown != null)
        {
            throw new Exception("WPF audit thread failed: " + thrown.Message, thrown);
        }
    }

    [Fact]
    public void AuditAllTabs_Default1300x820_And_FullHd1920x1080()
    {
        var outDir = Environment.GetEnvironmentVariable("UI_AUDIT_OUT_DIR");
        var reportSb = new StringBuilder();
        var severeViolations = new List<string>();

        RunOnWpfThread(() =>
        {
            var window = new MainWindow();
            var solutionRoot = FindSolutionRoot();
            var dumpAPath = Path.Combine(solutionRoot, "tests", "SCEWIN_Studio.Tests", "TestData", "nvramBEFORE.txt");
            var dumpBPath = Path.Combine(solutionRoot, "tests", "SCEWIN_Studio.Tests", "TestData", "nvram_dump_20260905_204705.txt");

            var vm = (MainViewModel)window.DataContext;
            if (File.Exists(dumpAPath))
            {
                vm.LoadDumpFromFile(dumpAPath);
            }

            // Simulate user modifying a few tokens so PendingDiffs & Modified UI states are visible
            if (vm.QuickTweakTokens.Count >= 2)
            {
                foreach (var tok in vm.QuickTweakTokens.Take(3))
                {
                    if (tok.HasOptions && tok.Options.Count > 1)
                    {
                        var alt = tok.Options.FirstOrDefault(o => o != tok.OriginalOption);
                        if (alt != null) tok.CurrentOption = alt;
                    }
                }
            }

            // Expand first card details on QuickTweak to inspect expanded card layout too
            if (vm.QuickTweakTokens.Count > 0)
            {
                vm.QuickTweakTokens[0].IsDetailsExpanded = true;
            }

            // Run Dual Dump Comparison
            if (File.Exists(dumpBPath))
            {
                var parser = new ScewinParser();
                vm.ComparisonDumpA = vm.CurrentDump;
                vm.ComparisonDumpAPath = dumpAPath;
                vm.ComparisonDumpB = parser.Parse(File.ReadAllText(dumpBPath), dumpBPath);
                vm.ComparisonDumpBPath = dumpBPath;
                vm.RunComparisonCommand.Execute(null);
            }

            var pages = new[]
            {
                "Dashboard",
                "Overclocking",
                "Memory",
                "PciePower",
                "CpuPower",
                "CoolingPower",
                "SystemDevices",
                "RawTokens",
                "ProfilesDiff",
                "Settings"
            };

            var sizes = new (int W, int H, string Label)[]
            {
                (1300, 820, "1300x820"),
                (1920, 1080, "1920x1080")
            };

            var visual = (FrameworkElement)window.Content;

            foreach (var (w, h, label) in sizes)
            {
                reportSb.AppendLine($"================ RESOLUTION {label} ================");
                visual.Width = w;
                visual.Height = h;
                visual.Measure(new Size(w, h));
                visual.Arrange(new Rect(0, 0, w, h));

                foreach (var page in pages)
                {
                    window.NavigateTo(page);
                    visual.UpdateLayout();

                    var frame = new System.Windows.Threading.DispatcherFrame();
                    window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                    visual.UpdateLayout();

                    var issues = InspectVisualTree(visual, w, h, page);
                    issues.AddRange(CheckCardWidthConsistency(visual));
                    reportSb.AppendLine($"--- Page: {page} ({issues.Count} geometry findings) ---");
                    foreach (var iss in issues.Take(40))
                    {
                        reportSb.AppendLine("  " + iss);
                    }
                    foreach (var sev in issues.Where(i => i.StartsWith("[CLIP_RIGHT]") || i.StartsWith("[BTN_TEXT_CLIP]") || i.StartsWith("[SILENT_CLIP]")))
                    {
                        severeViolations.Add($"{label}/{page}: {sev}");
                    }

                    if (!string.IsNullOrWhiteSpace(outDir))
                    {
                        var subDir = Path.Combine(outDir, label);
                        Directory.CreateDirectory(subDir);
                        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(visual);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(rtb));
                        var outFile = Path.Combine(subDir, $"{page}.png");
                        using var fs = File.Create(outFile);
                        encoder.Save(fs);
                    }
                }
            }

            vm.Dispose();
        });

        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "layout_report.txt"), reportSb.ToString(), Encoding.UTF8);
        }

        Assert.Empty(severeViolations);
    }

    private static List<string> InspectVisualTree(FrameworkElement root, double rootW, double rootH, string page)
    {
        var findings = new List<string>();
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var obj = queue.Dequeue();
            if (obj is UIElement ui && ui.Visibility != Visibility.Visible)
                continue;

            if (obj is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                try
                {
                    var topLeft = fe.TransformToAncestor(root).Transform(new Point(0, 0));
                    var right = topLeft.X + fe.ActualWidth;
                    var bottom = topLeft.Y + fe.ActualHeight;

                    // Check buttons / textboxes / comboboxes clipped outside root right edge
                    if ((fe is Button || fe is TextBox || fe is ComboBox) && right > rootW + 2)
                    {
                        var desc = DescribeElement(fe);
                        findings.Add($"[CLIP_RIGHT] {desc} right={right:F0} > rootW={rootW:F0}");
                    }

                    // Check Button content clipped horizontally
                    if (fe is Button btn && btn.ActualWidth > 0)
                    {
                        var tb = FindFirstDescendant<TextBlock>(btn);
                        if (tb != null && tb.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(tb.Text))
                        {
                            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                            if (tb.DesiredSize.Width > btn.ActualWidth - 4)
                            {
                                findings.Add($"[BTN_TEXT_CLIP] Button '{tb.Text}' desiredW={tb.DesiredSize.Width:F0} > btnActualW={btn.ActualWidth:F0}");
                            }
                        }
                    }

                    // Check TextBlock truncation when TextTrimming is None (silent clip) or tight truncation
                    if (fe is TextBlock textBlock && !string.IsNullOrWhiteSpace(textBlock.Text) && textBlock.Text.Length > 3)
                    {
                        var ft = new FormattedText(
                            textBlock.Text,
                            System.Globalization.CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,
                            new Typeface(textBlock.FontFamily, textBlock.FontStyle, textBlock.FontWeight, textBlock.FontStretch),
                            textBlock.FontSize,
                            Brushes.White,
                            1.0);

                        if (textBlock.TextWrapping == TextWrapping.NoWrap && ft.Width > textBlock.ActualWidth + 6 && textBlock.ActualWidth > 20)
                        {
                            var trimKind = textBlock.TextTrimming == TextTrimming.None ? "SILENT_CLIP" : "ELLIPSIS_TRUNC";
                            var preview = textBlock.Text.Length > 45 ? textBlock.Text.Substring(0, 45) + "..." : textBlock.Text;
                            findings.Add($"[{trimKind}] Text='{preview}' textW={ft.Width:F0} > actualW={textBlock.ActualWidth:F0} at X={topLeft.X:F0},Y={topLeft.Y:F0}");
                        }
                    }
                }
                catch { }
            }

            int count = VisualTreeHelper.GetChildrenCount(obj);
            for (int i = 0; i < count; i++)
            {
                queue.Enqueue(VisualTreeHelper.GetChild(obj, i));
            }
        }

        return findings.Distinct().ToList();
    }

    private static List<string> CheckCardWidthConsistency(FrameworkElement root)
    {
        var list = new List<string>();
        var cards = new List<SCEWIN_Studio.Views.Controls.TokenCard>();
        var q = new Queue<DependencyObject>();
        q.Enqueue(root);
        while (q.Count > 0)
        {
            var obj = q.Dequeue();
            if (obj is UIElement ui && ui.Visibility != Visibility.Visible) continue;
            if (obj is SCEWIN_Studio.Views.Controls.TokenCard tc && tc.ActualWidth > 0)
            {
                cards.Add(tc);
                continue;
            }
            int c = VisualTreeHelper.GetChildrenCount(obj);
            for (int i = 0; i < c; i++) q.Enqueue(VisualTreeHelper.GetChild(obj, i));
        }

        if (cards.Count >= 2)
        {
            double maxW = cards.Max(c => c.ActualWidth);
            double minW = cards.Min(c => c.ActualWidth);
            if (maxW - minW > 2.0)
            {
                list.Add($"[CARD_WIDTH_MISMATCH] count={cards.Count} widths=[{string.Join(",", cards.Take(6).Select(c => $"{c.ActualWidth:F0}"))}]");
            }
        }
        return list;
    }

    private static T? FindFirstDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var found = FindFirstDescendant<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    private static string DescribeElement(FrameworkElement fe)
    {
        if (fe is Button b && b.Content is string s) return $"Button('{s}')";
        var id = System.Windows.Automation.AutomationProperties.GetAutomationId(fe);
        if (!string.IsNullOrEmpty(id)) return $"{fe.GetType().Name}#{id}";
        if (!string.IsNullOrEmpty(fe.Name)) return $"{fe.GetType().Name}#{fe.Name}";
        return fe.GetType().Name;
    }
}
