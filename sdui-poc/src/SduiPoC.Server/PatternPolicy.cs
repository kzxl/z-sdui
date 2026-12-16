using System.Globalization;
using System.Text.RegularExpressions;

namespace SduiPoC.Server;

/// <summary>
/// Chính sách pattern dùng chung cho validator UI: chỉ chấp nhận tập cú pháp
/// tương thích .NET và JavaScript, biên độ lượng hóa/độ dài có giới hạn và
/// compile bằng RegexOptions.NonBacktracking để chặn ReDoS phía server/.NET.
/// Nhờ vậy pattern đã publish không thể lỗi cú pháp trên web renderer và
/// không treo UI thread do backtracking.
/// </summary>
public static class PatternPolicy
{
    public const int MaxPatternLength = 120;
    private const int MaxQuantifierMin = 100;
    private const int MaxQuantifierMax = 200;

    public static bool TryValidate(string? pattern, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrEmpty(pattern))
        {
            error = "Pattern rỗng.";
            return false;
        }
        if (pattern.Length > MaxPatternLength)
        {
            error = "Pattern vượt quá " + MaxPatternLength + " ký tự.";
            return false;
        }

        bool inClass = false;
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c == '\\')
            {
                if (i + 1 >= pattern.Length)
                {
                    error = "Pattern kết thúc bằng ký tự escape '\\'.";
                    return false;
                }
                char next = pattern[i + 1];
                if (next == 'u')
                {
                    if (i + 6 > pattern.Length || !IsHex4(pattern, i + 2))
                    {
                        error = "Escape \\u phải theo sau bởi đúng 4 chữ số hex.";
                        return false;
                    }
                    i += 6;
                    continue;
                }
                if ("dDwWsS.^$*+?()[]{}|/-\\".IndexOf(next) < 0)
                {
                    error = "Escape \\" + next + " không nằm trong tập cú pháp hỗ trợ chung .NET/JS.";
                    return false;
                }
                i += 2;
                continue;
            }

            if (inClass)
            {
                if (c == ']') inClass = false;
                i++;
                continue;
            }

            if (c == '[')
            {
                inClass = true;
                i++;
                continue;
            }
            if (c == ']')
            {
                error = "Character class đóng ']' không có '[' mở tương ứng.";
                return false;
            }
            if (c == '(')
            {
                if (i + 1 < pattern.Length && pattern[i + 1] == '?')
                {
                    if (i + 2 < pattern.Length && pattern[i + 2] == ':')
                    {
                        i += 3;
                        continue;
                    }
                    error = "Chỉ hỗ trợ nhóm non-capturing '(?:...)'; không hỗ trợ '(?...' của riêng .NET hoặc lookaround.";
                    return false;
                }
                i++;
                continue;
            }
            if (c == ')')
            {
                if (i + 1 < pattern.Length && IsQuantifierStart(pattern[i + 1]))
                {
                    error = "Không cho phép lượng hóa lên nhóm (nguy cơ ReDoS và khác nghĩa giữa các engine).";
                    return false;
                }
                i++;
                continue;
            }
            if (c == '{')
            {
                int close = pattern.IndexOf('}', i + 1);
                if (close < 0)
                {
                    error = "Quantifier '{' chưa đóng hoặc thiếu escape cho ký tự '{'.";
                    return false;
                }
                string body = pattern.Substring(i + 1, close - i - 1);
                if (!ValidateQuantifierBody(body, out error))
                {
                    return false;
                }
                i = close + 1;
                continue;
            }
            if (c == '}')
            {
                error = "Quantifier '}' không có '{' mở tương ứng.";
                return false;
            }
            if (c == '*' || c == '+' || c == '?')
            {
                // Lặp quantifier liên tiếp (ví dụ a**) do .NET compile bên dưới bắt.
                if (i + 1 < pattern.Length && IsQuantifierStart(pattern[i + 1]))
                {
                    error = "Quantifier không hợp lệ (lặp liên tiếp).";
                    return false;
                }
                i++;
                continue;
            }
            i++;
        }

        if (inClass)
        {
            error = "Character class '[' chưa đóng.";
            return false;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
        }
        catch (NotSupportedException)
        {
            error = "Pattern dùng cấu trúc không được NonBacktracking hỗ trợ (lookaround/backreference/...).";
            return false;
        }
        catch (ArgumentException)
        {
            error = "Pattern không phải regex hợp lệ.";
            return false;
        }
        return true;
    }

    private static bool IsQuantifierStart(char c)
    {
        return c == '*' || c == '+' || c == '?' || c == '{';
    }

    private static bool IsHex4(string text, int start)
    {
        if (start + 4 > text.Length) return false;
        for (int k = 0; k < 4; k++)
        {
            if (!Uri.IsHexDigit(text[start + k])) return false;
        }
        return true;
    }

    private static bool ValidateQuantifierBody(string body, out string error)
    {
        error = string.Empty;
        if (body.Length == 0)
        {
            error = "Quantifier rỗng '{}' không hợp lệ.";
            return false;
        }
        var parts = body.Split(',');
        if (parts.Length > 2)
        {
            error = "Quantifier phải có dạng {m}, {m,} hoặc {m,n}.";
            return false;
        }
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int min) ||
            min < 0 || min > MaxQuantifierMin)
        {
            error = "Quantifier min phải trong khoảng 0.." + MaxQuantifierMin + ".";
            return false;
        }
        if (parts.Length == 2 && parts[1].Length > 0)
        {
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int max) ||
                max < min || max > MaxQuantifierMax)
            {
                error = "Quantifier max phải >= min và <= " + MaxQuantifierMax + ".";
                return false;
            }
        }
        return true;
    }
}
