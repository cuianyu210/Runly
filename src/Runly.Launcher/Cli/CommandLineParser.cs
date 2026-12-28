using Runly.Core;
using Runly.Core.Models;

namespace Runly.Launcher.Cli;

/// <summary>Parses the <c>Runly.exe</c> command line described in SPEC 7.</summary>
internal static class CommandLineParser
{
    /// <summary>The localized usage text shown on a malformed command line (SPEC 7).</summary>
    internal static string UsageText => UiLanguage.Pick("""
        Runly — script dosyalarını çift tıkla çalıştırır.

        Kullanım:
          Runly.exe [--verb <run|runas|edit|prompt-args>] [--no-wait] <script-yolu> [script argümanları...]

        Seçenekler:
          --verb run           Script'i normal çalıştırır (varsayılan).
          --verb runas         Yükseltilmiş (yönetici) çalıştırır.
          --verb edit          Editörde açar, çalıştırmaz.
          --verb prompt-args   Önce argüman sorar, sonra çalıştırır.
          --no-wait            Bu çalıştırma için pencereyi açık tutma.

        Çıkış kodları:
          0 başarılı · 1 script hata verdi · 2 kullanım hatası
          3 yorumlayıcı bulunamadı · 4 güvenlik kapısında iptal edildi
        """, """
        Runly — 双击即可运行脚本文件。

        用法：
          Runly.exe [--verb <run|runas|edit|prompt-args>] [--no-wait] <脚本路径> [脚本参数...]

        选项：
          --verb run           正常运行脚本（默认）。
          --verb runas         以管理员身份运行。
          --verb edit          在编辑器中打开，不运行脚本。
          --verb prompt-args   先输入参数，再运行脚本。
          --no-wait            本次运行结束后不保留窗口。

        退出代码：
          0 成功 · 1 脚本出错 · 2 用法错误
          3 找不到解释器 · 4 在安全确认时取消
        """);

    /// <summary>
    /// Parses the raw arguments. Options are only recognised before the script path; everything after it
    /// belongs to the script, so a script may legitimately receive its own <c>--verb</c> flag.
    /// </summary>
    internal static bool TryParse(string[] args, out LaunchRequest request, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);

        request = new LaunchRequest();
        error = null;

        var verb = LaunchVerb.Run;
        var noWait = false;
        string? scriptPath = null;
        var scriptArgs = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            var current = args[i];

            if (scriptPath is not null)
            {
                scriptArgs.Add(current);
                continue;
            }

            switch (current)
            {
                case "--verb":
                    if (i + 1 >= args.Length)
                    {
                        error = UiLanguage.Pick("--verb seçeneği bir değer bekliyor.", "--verb 选项需要指定一个值。");
                        return false;
                    }

                    if (!TryParseVerb(args[++i], out verb))
                    {
                        error = UiLanguage.Pick($"Bilinmeyen fiil: {args[i]}", $"未知操作：{args[i]}");
                        return false;
                    }

                    break;

                case "--no-wait":
                    noWait = true;
                    break;

                case "--help" or "-h" or "-?" or "/?":
                    error = null;
                    return false;

                default:
                    if (current.StartsWith("--", StringComparison.Ordinal))
                    {
                        error = UiLanguage.Pick($"Bilinmeyen seçenek: {current}", $"未知选项：{current}");
                        return false;
                    }

                    scriptPath = current;
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(scriptPath))
        {
            error = null;
            return false;
        }

        request = new LaunchRequest
        {
            ScriptPath = ToFullPath(scriptPath),
            Verb = verb,
            ScriptArgs = [.. scriptArgs],
            NoWait = noWait,
        };

        return true;
    }

    private static bool TryParseVerb(string value, out LaunchVerb verb)
    {
        // These four spellings are what T4's registry layout writes into shell\...\command (T3.md).
        switch (value)
        {
            case "run":
                verb = LaunchVerb.Run;
                return true;
            case "runas":
                verb = LaunchVerb.RunAs;
                return true;
            case "edit":
                verb = LaunchVerb.Edit;
                return true;
            case "prompt-args":
                verb = LaunchVerb.PromptArgs;
                return true;
            default:
                verb = LaunchVerb.Run;
                return false;
        }
    }

    private static string ToFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
