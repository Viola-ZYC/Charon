using System.Text;

namespace Charon.Core.Services;

public static class TextUtility
{
    public static string ToPlainText(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var normalized = input.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);

        foreach (var ch in normalized)
        {
            if (ch == '\u00A0' || ch == '\u2007' || ch == '\u202F')
            {
                sb.Append(' ');
                continue;
            }

            // Strip zero-width & non-printable control chars (keep newline and tab)
            if (ch == '\u200B' || ch == '\u200C' || ch == '\u200D' || ch == '\uFEFF')
                continue;

            if (char.IsControl(ch) && ch != '\n' && ch != '\t')
                continue;

            sb.Append(ch);
        }

        return sb.ToString();
    }

    public static string RemoveExtraBlankLinesAndTrim(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var plain = ToPlainText(input);
        var lines = plain.Split('\n');
        var cleaned = new List<string>(lines.Length);

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                cleaned.Add(trimmed);
            }
        }

        return string.Join(Environment.NewLine, cleaned);
    }

    public static string DeriveTitle(string? text, int maxLength = 38)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "新建文本";

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var rawLine in normalized.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            return line.Length <= maxLength ? line : string.Concat(line.AsSpan(0, maxLength), "…");
        }

        return "新建文本";
    }

    public static string FormatByteSize(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";

        double value = bytes;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        return unitIndex == 1
            ? $"{value:0.#} {units[unitIndex]}"
            : $"{value:0.##} {units[unitIndex]}";
    }
}
