using System;
using System.Collections.Generic;
using System.Text;
using Tables = RimworldPrefabProject.Core.Utils.PinyinTables;

namespace RimWiki;

internal static class PinyinSearch
{
    private static readonly Dictionary<string, string> indices = new(StringComparer.Ordinal);
    private static string lastQuery;
    private static string normalizedQuery;

    internal static bool Matches(string text, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        if (string.IsNullOrEmpty(text)) return false;
        if (text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        string normalized = NormalizedQuery(query);
        if (normalized.Length == 0) return false;
        if (!indices.TryGetValue(text, out string index))
        {
            index = BuildIndex(text);
            if (indices.Count >= 8192) indices.Clear();
            indices[text] = index;
        }
        return index.IndexOf(normalized, StringComparison.Ordinal) >= 0;
    }

    private static string NormalizedQuery(string value)
    {
        if (lastQuery != value)
        {
            lastQuery = value;
            normalizedQuery = Normalize(value);
        }
        return normalizedQuery ?? string.Empty;
    }

    internal static bool MatchesPrepared(string text, string preparedIndex, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        if (text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        string normalized = NormalizedQuery(query);
        return normalized.Length > 0 && preparedIndex.IndexOf(normalized, StringComparison.Ordinal) >= 0;
    }

    private static string Normalize(string value)
    {
        StringBuilder result = new();
        foreach (char c in value ?? string.Empty)
            if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    internal static string BuildIndex(string value)
    {
        StringBuilder full = new(), initials = new();
        foreach (char c in value)
        {
            if (!char.IsLetterOrDigit(c)) continue;
            string syllable = Syllable(c).ToLowerInvariant();
            full.Append(syllable);
            initials.Append(syllable[0]);
        }
        return full + "\n" + initials;
    }

    private static string Syllable(char c)
    {
        if (c == Tables.PinyinData.CHAR_12295) return Tables.PinyinData.PINYIN_12295;
        if (c < Tables.PinyinData.MIN_VALUE || c > Tables.PinyinData.MAX_VALUE) return c.ToString();
        int offset = c - Tables.PinyinData.MIN_VALUE;
        byte[] padding, codes;
        if (offset < Tables.PinyinData.PINYIN_CODE_1_OFFSET)
        {
            padding = Tables.PinyinCode1.PINYIN_CODE_PADDING;
            codes = Tables.PinyinCode1.PINYIN_CODE;
        }
        else if (offset < Tables.PinyinData.PINYIN_CODE_2_OFFSET)
        {
            offset -= Tables.PinyinData.PINYIN_CODE_1_OFFSET;
            padding = Tables.PinyinCode2.PINYIN_CODE_PADDING;
            codes = Tables.PinyinCode2.PINYIN_CODE;
        }
        else
        {
            offset -= Tables.PinyinData.PINYIN_CODE_2_OFFSET;
            padding = Tables.PinyinCode3.PINYIN_CODE_PADDING;
            codes = Tables.PinyinCode3.PINYIN_CODE;
        }
        int code = codes[offset];
        if ((padding[offset / 8] & Tables.PinyinData.BIT_MASKS[offset % 8]) != 0)
            code |= (ushort)Tables.PinyinData.PADDING_MASK;
        return code > 0 ? Tables.PinyinData.PINYIN_TABLE[code] : c.ToString();
    }
}
