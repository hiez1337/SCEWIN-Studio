using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SCEWIN_Studio.Models;

public enum ComparisonStatus
{
    Equal,
    Different,
    OnlyInA,
    OnlyInB
}

public partial class DumpComparisonItem : ObservableObject
{
    public string Question { get; set; } = string.Empty;
    public string HelpString { get; set; } = string.Empty;
    public string Category { get; set; } = "Other";
    public string SubCategory { get; set; } = "General";

    public ScewinToken? TokenRefA { get; set; }
    public ScewinToken? TokenRefB { get; set; }

    [ObservableProperty]
    private string _valueA = "—";

    public string TokenA { get; set; } = "—";
    public string OffsetA { get; set; } = "—";

    [ObservableProperty]
    private string _valueB = "—";

    public string TokenB { get; set; } = "—";
    public string OffsetB { get; set; } = "—";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEqual))]
    [NotifyPropertyChangedFor(nameof(IsDifferent))]
    [NotifyPropertyChangedFor(nameof(IsOnlyInA))]
    [NotifyPropertyChangedFor(nameof(IsOnlyInB))]
    [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
    [NotifyPropertyChangedFor(nameof(StatusBadgeTextEn))]
    [NotifyPropertyChangedFor(nameof(StatusColor))]
    [NotifyPropertyChangedFor(nameof(StatusBackground))]
    [NotifyPropertyChangedFor(nameof(StatusBorderBrush))]
    [NotifyPropertyChangedFor(nameof(ComparisonSymbol))]
    [NotifyPropertyChangedFor(nameof(CanApplyFromB))]
    private ComparisonStatus _status;

    public bool IsEqual => Status == ComparisonStatus.Equal;
    public bool IsDifferent => Status == ComparisonStatus.Different;
    public bool IsOnlyInA => Status == ComparisonStatus.OnlyInA;
    public bool IsOnlyInB => Status == ComparisonStatus.OnlyInB;

    public bool CanApplyFromB => IsDifferent && TokenRefA != null && TokenRefB != null && CanTransferFromBToA(TokenRefA, TokenRefB);

    public static bool CanTransferFromBToA(ScewinToken targetA, ScewinToken sourceB)
    {
        if (targetA == null || sourceB == null) return false;

        if (targetA.HasOptions)
        {
            if (!sourceB.HasOptions || sourceB.CurrentOption == null) return false;
            return FindCompatibleOption(targetA, sourceB.CurrentOption) != null;
        }

        // Target is numeric/free-value: only allow numeric source
        return !sourceB.HasOptions && !string.IsNullOrWhiteSpace(sourceB.CurrentDisplayValue);
    }

    public static ScewinOption? FindCompatibleOption(ScewinToken targetToken, ScewinOption sourceOption)
    {
        if (targetToken == null || sourceOption == null || !targetToken.HasOptions) return null;

        var srcText = sourceOption.DisplayText?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(srcText))
        {
            var byText = targetToken.Options.FirstOrDefault(o =>
                string.Equals(o.DisplayText?.Trim(), srcText, StringComparison.OrdinalIgnoreCase));
            if (byText != null) return byText;
        }

        // Only match by ValueHex if source has no descriptive text (raw hex label)
        var srcHex = sourceOption.ValueHex?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(srcHex) &&
            (string.IsNullOrEmpty(srcText) || string.Equals(srcText, srcHex, StringComparison.OrdinalIgnoreCase)))
        {
            return targetToken.Options.FirstOrDefault(o =>
                string.Equals(o.ValueHex?.Trim(), srcHex, StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    public string StatusBadgeText => Status switch
    {
        ComparisonStatus.Equal => "Совпадает",
        ComparisonStatus.Different => "Различие",
        ComparisonStatus.OnlyInA => "Только в А",
        ComparisonStatus.OnlyInB => "Только в Б",
        _ => string.Empty
    };

    public string StatusBadgeTextEn => Status switch
    {
        ComparisonStatus.Equal => "Equal",
        ComparisonStatus.Different => "Different",
        ComparisonStatus.OnlyInA => "Only in A",
        ComparisonStatus.OnlyInB => "Only in B",
        _ => string.Empty
    };

    public string StatusColor => Status switch
    {
        ComparisonStatus.Different => "#FF5252",
        ComparisonStatus.Equal => "#4CAF50",
        ComparisonStatus.OnlyInA => "#40A9FF",
        ComparisonStatus.OnlyInB => "#B37FEB",
        _ => "#888888"
    };

    public string StatusBackground => Status switch
    {
        ComparisonStatus.Different => "#321619",
        ComparisonStatus.Equal => "#122B1B",
        ComparisonStatus.OnlyInA => "#11263C",
        ComparisonStatus.OnlyInB => "#241838",
        _ => "#242424"
    };

    public string StatusBorderBrush => Status switch
    {
        ComparisonStatus.Different => "#8A2A2B",
        ComparisonStatus.Equal => "#236B3B",
        ComparisonStatus.OnlyInA => "#1D5D9B",
        ComparisonStatus.OnlyInB => "#6C3A82",
        _ => "#3E3E3E"
    };

    public string ComparisonSymbol => Status switch
    {
        ComparisonStatus.Equal => "=",
        ComparisonStatus.Different => "≠",
        ComparisonStatus.OnlyInA => "←",
        ComparisonStatus.OnlyInB => "→",
        _ => "•"
    };

    public string TokensSummary
    {
        get
        {
            if (IsOnlyInA) return $"Token: 0x{TokenA} | Off: 0x{OffsetA}";
            if (IsOnlyInB) return $"Token: 0x{TokenB} | Off: 0x{OffsetB}";
            if (TokenA == TokenB && OffsetA == OffsetB) return $"Token: 0x{TokenA} | Off: 0x{OffsetA}";
            return $"A: [T:0x{TokenA}, O:0x{OffsetA}] vs B: [T:0x{TokenB}, O:0x{OffsetB}]";
        }
    }
}
