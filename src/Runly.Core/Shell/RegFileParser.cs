using System.Globalization;
using System.Text;

namespace Runly.Core.Shell;

/// <summary>
/// Parses <c>.reg</c> text into registry operations. Runly applies backups through this parser instead of
/// <c>regedit /s</c>, which fails silently and can raise a UAC prompt (SPEC 9, T4).
/// </summary>
public static class RegFileParser
{
    /// <summary>
    /// Parses a complete <c>.reg</c> document. Only <c>HKEY_CURRENT_USER</c> is accepted; any other hive is a
    /// hard error so that a tampered or hand-edited backup can never reach a system wide key.
    /// </summary>
    public static IReadOnlyList<RegKeyBlock> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = Unfold(text);
        var blocks = new List<RegKeyBlock>();
        var headerSeen = false;

        string? currentKey = null;
        var currentDelete = false;
        List<RegValueOperation>? currentValues = null;

        foreach (var (content, lineNumber) in lines)
        {
            var line = content.Trim();
            if (line.Length == 0 || line[0] == ';')
            {
                continue;
            }

            if (!headerSeen)
            {
                if (!line.StartsWith("Windows Registry Editor Version 5", StringComparison.OrdinalIgnoreCase))
                {
                    throw new RegFileFormatException(
                        UiLanguage.Pick("Dosya geçerli bir .reg başlığıyla başlamıyor.", "文件开头不是有效的 .reg 文件头。"), lineNumber);
                }

                headerSeen = true;
                continue;
            }

            if (line[0] == '[')
            {
                Flush(blocks, ref currentKey, ref currentDelete, ref currentValues);

                if (line[^1] != ']')
                {
                    throw new RegFileFormatException(UiLanguage.Pick("Anahtar satırı ']' ile kapanmıyor.", "注册表项所在行缺少结尾的 ']'。"), lineNumber);
                }

                var inner = line[1..^1].Trim();
                currentDelete = inner.Length != 0 && inner[0] == '-';
                if (currentDelete)
                {
                    inner = inner[1..].Trim();
                }

                currentKey = RequireHkcu(inner, lineNumber);
                currentValues = [];
                continue;
            }

            if (currentKey is null)
            {
                throw new RegFileFormatException(
                    UiLanguage.Pick("Değer satırı bir anahtar bloğunun dışında.", "值必须写在注册表项内。"), lineNumber);
            }

            if (currentDelete)
            {
                throw new RegFileFormatException(
                    UiLanguage.Pick("Silme bloğunun ([-HKEY…]) içinde değer satırı olamaz.", "删除注册表项的区块（[-HKEY…]）内不能包含值。"), lineNumber);
            }

            currentValues!.Add(ParseValueLine(line, lineNumber));
        }

        if (!headerSeen)
        {
            throw new RegFileFormatException(UiLanguage.Pick("Dosya boş ya da .reg başlığı yok.", "文件为空或缺少 .reg 文件头。"));
        }

        Flush(blocks, ref currentKey, ref currentDelete, ref currentValues);
        return blocks;
    }

    private static void Flush(
        List<RegKeyBlock> blocks,
        ref string? currentKey,
        ref bool currentDelete,
        ref List<RegValueOperation>? currentValues)
    {
        if (currentKey is null)
        {
            return;
        }

        blocks.Add(new RegKeyBlock
        {
            SubKey = currentKey,
            Delete = currentDelete,
            Values = currentDelete ? [] : (currentValues ?? []),
        });

        currentKey = null;
        currentDelete = false;
        currentValues = null;
    }

    /// <summary>
    /// Verifies that a bracketed path names <c>HKEY_CURRENT_USER</c> and returns the part below it.
    /// </summary>
    private static string RequireHkcu(string path, int lineNumber)
    {
        if (path.Length == 0)
        {
            throw new RegFileFormatException(UiLanguage.Pick("Anahtar yolu boş.", "注册表项路径为空。"), lineNumber);
        }

        var separator = path.IndexOf('\\', StringComparison.Ordinal);
        var root = separator < 0 ? path : path[..separator];
        var rest = separator < 0 ? string.Empty : path[(separator + 1)..];

        if (!root.Equals(RegFileWriter.HkcuPrefix, StringComparison.OrdinalIgnoreCase) &&
            !root.Equals("HKCU", StringComparison.OrdinalIgnoreCase))
        {
            throw new RegFileFormatException(
                UiLanguage.Pick($"Yalnızca HKEY_CURRENT_USER kabul edilir, '{root}' reddedildi.", $"只接受 HKEY_CURRENT_USER，已拒绝“{root}”。"), lineNumber);
        }

        return rest.Trim().Trim('\\');
    }

    private static RegValueOperation ParseValueLine(string line, int lineNumber)
    {
        string name;
        int equalsIndex;

        if (line[0] == '@')
        {
            name = RegistryValueEntry.DefaultValueName;
            equalsIndex = line.IndexOf('=', StringComparison.Ordinal);
            if (equalsIndex != 1)
            {
                throw new RegFileFormatException(UiLanguage.Pick("'@' işaretinden sonra '=' bekleniyordu.", "'@' 后缺少 '='。"), lineNumber);
            }
        }
        else if (line[0] == '"')
        {
            name = ReadQuoted(line, 0, out var afterName, lineNumber);
            equalsIndex = line.IndexOf('=', afterName);
            if (equalsIndex < 0 || line[afterName..equalsIndex].Trim().Length != 0)
            {
                throw new RegFileFormatException(UiLanguage.Pick("Değer adından sonra '=' bekleniyordu.", "值名称后缺少 '='。"), lineNumber);
            }
        }
        else
        {
            throw new RegFileFormatException(UiLanguage.Pick("Değer satırı '@' ya da tırnakla başlamalı.", "值所在行必须以 '@' 或引号开头。"), lineNumber);
        }

        var rhs = line[(equalsIndex + 1)..].Trim();
        if (rhs.Length == 0)
        {
            throw new RegFileFormatException(UiLanguage.Pick("Değer verisi eksik.", "缺少值数据。"), lineNumber);
        }

        if (rhs == "-")
        {
            return RegValueOperation.Remove(name);
        }

        if (rhs[0] == '"')
        {
            var text = ReadQuoted(rhs, 0, out _, lineNumber);
            return RegValueOperation.Set(RegistryValueEntry.FromString(name, text));
        }

        if (rhs.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
        {
            var digits = rhs["dword:".Length..].Trim();
            if (!uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number))
            {
                throw new RegFileFormatException(UiLanguage.Pick($"'{digits}' geçerli bir dword değeri değil.", $"“{digits}”不是有效的 dword 值。"), lineNumber);
            }

            return RegValueOperation.Set(RegistryValueEntry.FromDWord(name, number));
        }

        if (rhs.StartsWith("hex", StringComparison.OrdinalIgnoreCase))
        {
            return RegValueOperation.Set(ParseHex(name, rhs, lineNumber));
        }

        throw new RegFileFormatException(UiLanguage.Pick($"Tanınmayan değer biçimi: '{rhs}'.", $"无法识别的值格式：“{rhs}”。"), lineNumber);
    }

    private static RegistryValueEntry ParseHex(string name, string rhs, int lineNumber)
    {
        var colon = rhs.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            throw new RegFileFormatException(UiLanguage.Pick("hex değerinde ':' yok.", "hex 值中缺少 ':'。"), lineNumber);
        }

        var head = rhs[..colon];
        var kind = RegistryValueKind.Binary;

        if (head.Length > 3)
        {
            if (head[3] != '(' || head[^1] != ')')
            {
                throw new RegFileFormatException(UiLanguage.Pick($"Bozuk hex tip belirteci: '{head}'.", $"hex 类型标记无效：“{head}”。"), lineNumber);
            }

            var code = head[4..^1];
            if (!int.TryParse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var kindCode))
            {
                throw new RegFileFormatException(UiLanguage.Pick($"'{code}' geçerli bir kayıt defteri tipi değil.", $"“{code}”不是有效的注册表值类型。"), lineNumber);
            }

            kind = (RegistryValueKind)kindCode;
        }

        var body = rhs[(colon + 1)..].Replace(" ", string.Empty, StringComparison.Ordinal);
        var bytes = new List<byte>();

        foreach (var token in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                throw new RegFileFormatException(UiLanguage.Pick($"'{token}' geçerli bir onaltılık bayt değil.", $"“{token}”不是有效的十六进制字节。"), lineNumber);
            }

            bytes.Add(b);
        }

        return new RegistryValueEntry { Name = name, Kind = kind, Data = [.. bytes] };
    }

    private static string ReadQuoted(string line, int start, out int afterIndex, int lineNumber)
    {
        if (line[start] != '"')
        {
            throw new RegFileFormatException(UiLanguage.Pick("Tırnak bekleniyordu.", "缺少引号。"), lineNumber);
        }

        var sb = new StringBuilder();
        var i = start + 1;

        while (i < line.Length)
        {
            var ch = line[i];
            if (ch == '\\')
            {
                if (i + 1 >= line.Length)
                {
                    throw new RegFileFormatException(UiLanguage.Pick("Satır kaçış karakteriyle bitiyor.", "行尾有未完成的转义字符。"), lineNumber);
                }

                sb.Append(line[i + 1]);
                i += 2;
                continue;
            }

            if (ch == '"')
            {
                afterIndex = i + 1;
                return sb.ToString();
            }

            sb.Append(ch);
            i++;
        }

        throw new RegFileFormatException(UiLanguage.Pick("Kapanmayan tırnak.", "缺少右引号。"), lineNumber);
    }

    /// <summary>
    /// Splits the document into logical lines, joining regedit's backslash continuations and reporting the
    /// line number the logical line started on.
    /// </summary>
    private static List<(string Content, int LineNumber)> Unfold(string text)
    {
        var result = new List<(string, int)>();
        var raw = text.TrimStart('﻿').Split('\n');

        var pending = new StringBuilder();
        var pendingStart = 0;

        for (var i = 0; i < raw.Length; i++)
        {
            var line = raw[i].TrimEnd('\r');

            if (pending.Length == 0)
            {
                pendingStart = i + 1;
            }

            var trimmed = line.TrimEnd();
            if (trimmed.EndsWith('\\'))
            {
                pending.Append(pending.Length == 0 ? trimmed[..^1] : trimmed[..^1].TrimStart());
                continue;
            }

            if (pending.Length == 0)
            {
                result.Add((line, i + 1));
            }
            else
            {
                pending.Append(trimmed.TrimStart());
                result.Add((pending.ToString(), pendingStart));
                pending.Clear();
            }
        }

        if (pending.Length != 0)
        {
            result.Add((pending.ToString(), pendingStart));
        }

        return result;
    }
}
