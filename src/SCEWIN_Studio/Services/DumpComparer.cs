using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SCEWIN_Studio.Models;

namespace SCEWIN_Studio.Services;

public class DumpComparer : IDumpComparer
{
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    public List<DumpComparisonItem> Compare(ScewinDump dumpA, ScewinDump dumpB)
    {
        var results = new List<DumpComparisonItem>();

        var tokensA = dumpA?.Tokens ?? new List<ScewinToken>();
        var tokensB = dumpB?.Tokens ?? new List<ScewinToken>();

        // Group tokens by normalized question name (case-insensitive)
        var groupsA = tokensA
            .GroupBy(t => NormalizeQuestion(t.Question), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var groupsB = tokensB
            .GroupBy(t => NormalizeQuestion(t.Question), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // All distinct normalized question keys preserving order of appearance in Dump A then Dump B
        var allKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tokensA)
        {
            var key = NormalizeQuestion(t.Question);
            if (!string.IsNullOrEmpty(key)) allKeys.Add(key);
        }
        foreach (var t in tokensB)
        {
            var key = NormalizeQuestion(t.Question);
            if (!string.IsNullOrEmpty(key)) allKeys.Add(key);
        }

        foreach (var key in allKeys)
        {
            groupsA.TryGetValue(key, out var listA);
            groupsB.TryGetValue(key, out var listB);

            listA ??= new List<ScewinToken>();
            listB ??= new List<ScewinToken>();

            var pairs = MatchTokenPairs(listA, listB);

            foreach (var (a, b) in pairs)
            {
                var item = CreateComparisonItem(a, b);
                results.Add(item);
            }
        }

        // Sort results: Different first, then OnlyInA / OnlyInB, then Equal.
        // Secondary sort by Category, then Question name.
        return results
            .OrderBy(GetStatusSortOrder)
            .ThenBy(i => i.Category ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Question ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int GetStatusSortOrder(DumpComparisonItem item) => item.Status switch
    {
        ComparisonStatus.Different => 0,
        ComparisonStatus.OnlyInA => 1,
        ComparisonStatus.OnlyInB => 2,
        ComparisonStatus.Equal => 3,
        _ => 4
    };

    private static List<(ScewinToken? A, ScewinToken? B)> MatchTokenPairs(List<ScewinToken> listA, List<ScewinToken> listB)
    {
        // Fast path for single-token groups (most BIOS settings)
        if (listA.Count == 1 && listB.Count == 1)
        {
            return new List<(ScewinToken? A, ScewinToken? B)> { (listA[0], listB[0]) };
        }

        // Global multi-pass matcher (strongest identity first) so an earlier unmatched duplicate
        // can never steal a later token's exact TokenId+Offset or HelpString match.
        var matchedBForA = new ScewinToken?[listA.Count];
        var usedB = new bool[listB.Count];

        void RunPass(Func<ScewinToken, ScewinToken, bool> predicate)
        {
            for (int i = 0; i < listA.Count; i++)
            {
                if (matchedBForA[i] != null) continue;
                var a = listA[i];
                for (int j = 0; j < listB.Count; j++)
                {
                    if (usedB[j]) continue;
                    if (predicate(a, listB[j]))
                    {
                        matchedBForA[i] = listB[j];
                        usedB[j] = true;
                        break;
                    }
                }
            }
        }

        // Pass 1: Exact hardware identity (TokenId + Offset) — exact match for same board / before-after / minor BIOS updates
        RunPass((a, b) =>
            !string.IsNullOrWhiteSpace(a.TokenId) &&
            !string.IsNullOrWhiteSpace(a.Offset) &&
            string.Equals(a.TokenId.Trim(), b.TokenId?.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Offset.Trim(), b.Offset?.Trim(), StringComparison.OrdinalIgnoreCase));

        // Pass 2: Same TokenId + same value kind + same MemoryTier (handles slight Offset shift across BIOS revisions)
        RunPass((a, b) =>
            !string.IsNullOrWhiteSpace(a.TokenId) &&
            string.Equals(a.TokenId.Trim(), b.TokenId?.Trim(), StringComparison.OrdinalIgnoreCase) &&
            a.HasOptions == b.HasOptions &&
            a.MemoryTier == b.MemoryTier);

        // Pass 3: Same HelpString + same value kind + same MemoryTier (cross-motherboard AM4 <-> AM5 matching)
        RunPass((a, b) =>
            !string.IsNullOrWhiteSpace(a.HelpString) &&
            string.Equals(NormalizeWhitespace(a.HelpString), NormalizeWhitespace(b.HelpString), StringComparison.OrdinalIgnoreCase) &&
            a.HasOptions == b.HasOptions &&
            a.MemoryTier == b.MemoryTier);

        // Pass 4: Same MemoryTier (CBS vs MSI vs PBS) + same value kind (never cross-match CBS enum vs MSI numeric!)
        RunPass((a, b) =>
            a.MemoryTier != MemoryTier.None &&
            a.MemoryTier == b.MemoryTier &&
            a.HasOptions == b.HasOptions);

        // Pass 5: Same SubCategory (non-General) + same value kind
        RunPass((a, b) =>
            !string.IsNullOrEmpty(a.SubCategory) &&
            !string.Equals(a.SubCategory, "General", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.SubCategory, b.SubCategory, StringComparison.OrdinalIgnoreCase) &&
            a.HasOptions == b.HasOptions);

        // Pass 6: Same value kind (Option enum vs Option enum, Numeric vs Numeric) sequentially
        RunPass((a, b) => a.HasOptions == b.HasOptions);

        // Pass 7: Final positional fallback only if a setting genuinely changed representation across platforms
        RunPass((a, b) => true);

        var pairs = new List<(ScewinToken? A, ScewinToken? B)>(listA.Count + listB.Count);
        for (int i = 0; i < listA.Count; i++)
        {
            pairs.Add((listA[i], matchedBForA[i]));
        }

        for (int j = 0; j < listB.Count; j++)
        {
            if (!usedB[j])
            {
                pairs.Add((null, listB[j]));
            }
        }

        return pairs;
    }

    private static DumpComparisonItem CreateComparisonItem(ScewinToken? a, ScewinToken? b)
    {
        var item = new DumpComparisonItem
        {
            TokenRefA = a,
            TokenRefB = b
        };

        if (a != null && b == null)
        {
            item.Status = ComparisonStatus.OnlyInA;
            item.Question = a.DisplayTitle;
            item.HelpString = a.HelpString;
            item.Category = a.Category;
            item.SubCategory = a.SubCategory;
            item.ValueA = FormatDisplayValue(a);
            item.TokenA = a.TokenId;
            item.OffsetA = a.Offset;
            item.ValueB = "—";
            item.TokenB = "—";
            item.OffsetB = "—";
            return item;
        }

        if (a == null && b != null)
        {
            item.Status = ComparisonStatus.OnlyInB;
            item.Question = b.DisplayTitle;
            item.HelpString = b.HelpString;
            item.Category = b.Category;
            item.SubCategory = b.SubCategory;
            item.ValueA = "—";
            item.TokenA = "—";
            item.OffsetA = "—";
            item.ValueB = FormatDisplayValue(b);
            item.TokenB = b.TokenId;
            item.OffsetB = b.Offset;
            return item;
        }

        if (a != null && b != null)
        {
            item.Question = !string.IsNullOrEmpty(a.DisplayTitle) ? a.DisplayTitle : b.DisplayTitle;
            item.HelpString = !string.IsNullOrEmpty(a.HelpString) ? a.HelpString : b.HelpString;
            item.Category = !string.IsNullOrEmpty(a.Category) && a.Category != "Other" ? a.Category : b.Category;
            item.SubCategory = !string.IsNullOrEmpty(a.SubCategory) && a.SubCategory != "General" ? a.SubCategory : b.SubCategory;

            item.ValueA = FormatDisplayValue(a);
            item.TokenA = a.TokenId;
            item.OffsetA = a.Offset;

            item.ValueB = FormatDisplayValue(b);
            item.TokenB = b.TokenId;
            item.OffsetB = b.Offset;

            bool isEqual = AreTokensEqual(a, b);
            item.Status = isEqual ? ComparisonStatus.Equal : ComparisonStatus.Different;
        }

        return item;
    }

    private static string FormatDisplayValue(ScewinToken token)
    {
        if (token.HasOptions && token.CurrentOption != null)
        {
            return token.CurrentOption.FormattedDisplayText;
        }
        return token.CurrentDisplayValue;
    }

    private static bool AreTokensEqual(ScewinToken a, ScewinToken b)
    {
        var valA = NormalizeWhitespace(a.CurrentDisplayValue);
        var valB = NormalizeWhitespace(b.CurrentDisplayValue);

        // Exact display string match (case-insensitive, normalized whitespace)
        if (string.Equals(valA, valB, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Selected option comparison: compare by human-readable DisplayText.
        // NEVER treat two options with DIFFERENT labels (e.g. "[00]Auto" vs "[00]Disabled")
        // as equal merely because they share the same hex enum index!
        if (a.HasOptions && b.HasOptions && a.CurrentOption != null && b.CurrentOption != null)
        {
            var optA = NormalizeWhitespace(a.CurrentOption.DisplayText);
            var optB = NormalizeWhitespace(b.CurrentOption.DisplayText);
            if (string.Equals(optA, optB, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var hexA = a.CurrentOption.ValueHex?.Trim() ?? string.Empty;
            var hexB = b.CurrentOption.ValueHex?.Trim() ?? string.Empty;
            bool aIsRawHexOnly = string.IsNullOrEmpty(optA) || string.Equals(optA, hexA, StringComparison.OrdinalIgnoreCase);
            bool bIsRawHexOnly = string.IsNullOrEmpty(optB) || string.Equals(optB, hexB, StringComparison.OrdinalIgnoreCase);

            if (aIsRawHexOnly && bIsRawHexOnly &&
                !string.IsNullOrEmpty(hexA) &&
                string.Equals(hexA, hexB, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        // Numeric equivalence (e.g. "0x0" vs "0", "0x10" vs "16", "01" vs "1", while "0x10" != "10")
        if (!a.HasOptions && !b.HasOptions)
        {
            if (TryParseNumericValue(valA, out var numA) && TryParseNumericValue(valB, out var numB))
            {
                if (numA == numB) return true;
            }
        }

        return false;
    }

    private static string NormalizeWhitespace(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return WhitespaceRegex.Replace(text.Trim(), " ");
    }

    private static bool TryParseNumericValue(string raw, out long value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var trimmed = raw.Trim().Trim('<', '>').Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(trimmed.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        if (trimmed.EndsWith("h", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 1)
        {
            return long.TryParse(trimmed.Substring(0, trimmed.Length - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        return long.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    private static string NormalizeQuestion(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return string.Empty;
        return WhitespaceRegex.Replace(question.Trim(), " ");
    }
}
