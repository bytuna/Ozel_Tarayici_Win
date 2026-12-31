using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace OzelTarayici.Services;

public readonly record struct NoteSecretSpan(int Start, int Length, string SecretValue);

public static class StickyNoteSecretParser
{
    private static readonly Regex KeywordSecretRegex = new(
        @"(?<![\p{L}\p{N}_])(?:[şs][iİı]fre(?:m|s[iİı]|n[iİı]z)?|parola(?:m|s[ıiİ]|n[ıiİ]z)?|password|passwd|pwd|pass|p[iİı]n|secret|token|ap[iİı][\s_-]*key|access[\s_-]*key|pr[iİı]vate[\s_-]*key)\s*[:=]\s*(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex InlineSpoilerRegex = new(
        @"\|\|([^\r\n|]+?)\|\|",
        RegexOptions.Compiled);

    private static readonly Regex InlineBacktickRegex = new(
        @"`[^`\r\n]+`",
        RegexOptions.Compiled);

    public static IReadOnlyList<NoteSecretSpan> FindSecretSpans(
        string line,
        IReadOnlyList<(int Start, int Length)>? protectedRanges = null)
    {
        if (string.IsNullOrEmpty(line))
            return Array.Empty<NoteSecretSpan>();

        List<(int Start, int End)>? blocked = null;
        if (protectedRanges is { Count: > 0 })
        {
            blocked ??= new List<(int Start, int End)>(protectedRanges.Count);
            foreach (var (start, length) in protectedRanges)
            {
                if (length > 0)
                    blocked.Add((start, start + length));
            }
        }

        foreach (Match btMatch in InlineBacktickRegex.Matches(line))
        {
            blocked ??= new List<(int Start, int End)>();
            blocked.Add((btMatch.Index, btMatch.Index + btMatch.Length));
        }

        NoteSecretSpan? keywordSpan = null;
        var keywordMatch = KeywordSecretRegex.Match(line);
        if (keywordMatch.Success)
        {
            var valueGroup = keywordMatch.Groups[1];
            bool labelIsProtected = OverlapsAny(keywordMatch.Index, valueGroup.Index, blocked);
            if (!labelIsProtected)
            {
                var trimmed = valueGroup.Value.TrimEnd();
                if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    var secretValue = trimmed;
                    if (secretValue.Length > 4 &&
                        secretValue.StartsWith("||", StringComparison.Ordinal) &&
                        secretValue.EndsWith("||", StringComparison.Ordinal))
                    {
                        secretValue = secretValue[2..^2];
                    }

                    if (!string.IsNullOrWhiteSpace(secretValue))
                    {
                        keywordSpan = new NoteSecretSpan(valueGroup.Index, trimmed.Length, secretValue);
                    }
                }
            }
        }

        List<NoteSecretSpan>? spans = null;
        foreach (Match m in InlineSpoilerRegex.Matches(line))
        {
            var inner = m.Groups[1].Value;
            if (string.IsNullOrWhiteSpace(inner))
                continue;

            int s = m.Index;
            int e = m.Index + m.Length;
            if (OverlapsAny(s, e, blocked))
                continue;

            if (keywordSpan is { } ks && s < ks.Start + ks.Length && e > ks.Start)
                continue;

            spans ??= new List<NoteSecretSpan>();
            spans.Add(new NoteSecretSpan(s, m.Length, inner));
        }

        if (keywordSpan is { } foundKeyword)
        {
            if (spans is null)
                return [foundKeyword];

            spans.Add(foundKeyword);
            spans.Sort((a, b) => a.Start.CompareTo(b.Start));
            return spans;
        }

        return spans is not null ? spans : Array.Empty<NoteSecretSpan>();
    }

    public static string StripSecretsForSearch(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder(text.Length);

        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append('\n');
            var line = lines[i];
            var trimmed = line.Trim();

            // Mirror BuildNoteDocument's fenced-code rules so search redaction matches card masking.
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                if (trimmed.Length > 6 && trimmed.EndsWith("```", StringComparison.Ordinal))
                {
                    sb.Append(line);
                    continue;
                }

                int closeIdx = -1;
                for (int j = i + 1; j < lines.Length; j++)
                {
                    if (lines[j].Trim().StartsWith("```", StringComparison.Ordinal))
                    {
                        closeIdx = j;
                        break;
                    }
                }

                if (closeIdx >= 0)
                {
                    sb.Append(line);
                    for (int j = i + 1; j <= closeIdx; j++)
                    {
                        sb.Append('\n').Append(lines[j]);
                    }
                    i = closeIdx;
                    continue;
                }
            }

            var spans = FindSecretSpans(line);
            if (spans.Count == 0)
            {
                sb.Append(line);
                continue;
            }

            int pos = 0;
            foreach (var span in spans)
            {
                if (span.Start > pos)
                    sb.Append(line, pos, span.Start - pos);
                sb.Append(' ');
                pos = span.Start + span.Length;
            }
            if (pos < line.Length)
                sb.Append(line, pos, line.Length - pos);
        }

        return sb.ToString();
    }

    private static bool OverlapsAny(int start, int end, List<(int Start, int End)>? blocked)
    {
        if (blocked is null) return false;
        foreach (var (bStart, bEnd) in blocked)
        {
            if (start < bEnd && end > bStart)
                return true;
        }
        return false;
    }
}
