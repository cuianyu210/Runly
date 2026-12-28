using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Runly.Core;
using Runly.Core.Abstractions;
using Runly.Core.Models;
using Runly.Core.Services;

namespace Runly.Launcher.Ui;

/// <summary>
/// <see cref="IDialogService"/> on top of <c>comctl32</c>'s <c>TaskDialogIndirect</c> (SPEC 6).
/// Native, AOT-safe and free of WinForms; the comctl32 v6 dependency lives in <c>app.manifest</c>.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class TaskDialogInterop : IDialogService
{
    /// <summary>How long the run button stays disabled on a mark-of-the-web dialog (T3.md).</summary>
    private const int MotwDelayMilliseconds = 3000;

    private const int RunButtonId = 1001;
    private const int RadioOnlyOnceId = 2001;
    private const int RadioTrustFileId = 2002;
    private const int RadioTrustFolderId = 2003;

    private const int DialogWidthDialogUnits = 380;
    private const int MaxExpandedLineLength = 200;

    // The launcher shows one dialog at a time on one thread, so the countdown state the unmanaged
    // callback needs can live in statics; there is nowhere else to put it without pinning a delegate.
    private static int s_delayedButtonId;
    private static bool s_delayPending;

    private readonly ILogger _logger;

    /// <summary>Creates the dialog service; failures to show a dialog are reported through the logger.</summary>
    internal TaskDialogInterop(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    public SecurityDecision? AskSecurity(ScriptInfo script, string commandLine, SecurityVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(script);

        var isMotw = verdict == SecurityVerdict.MotwBlocked;
        var offersTrust = verdict is SecurityVerdict.NeedsPrompt or SecurityVerdict.Changed;

        var mainInstruction = verdict switch
        {
            SecurityVerdict.MotwBlocked => UiLanguage.Pick($"\"{script.FileName}\" internetten indirilmiş", $"“{script.FileName}”是从互联网下载的"),
            SecurityVerdict.Changed => UiLanguage.Pick($"\"{script.FileName}\" son onaydan sonra değişti", $"“{script.FileName}”在上次确认后已被修改"),
            _ => UiLanguage.Pick($"\"{script.FileName}\" çalıştırılsın mı?", $"要运行“{script.FileName}”吗？"),
        };

        var icon = verdict switch
        {
            SecurityVerdict.MotwBlocked => NativeMethods.TdErrorIcon,
            SecurityVerdict.Changed => NativeMethods.TdWarningIcon,
            _ => NativeMethods.TdShieldIcon,
        };

        var runButtonText = isMotw ? UiLanguage.Pick("Yine de çalıştır", "仍要运行") : UiLanguage.Pick("Çalıştır", "运行");

        var allocations = new List<nint>();
        try
        {
            var config = new NativeMethods.TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<NativeMethods.TaskDialogConfig>(),
                Parent = NativeMethods.GetConsoleWindow(),
                Flags = NativeMethods.TdfAllowDialogCancellation | (isMotw ? NativeMethods.TdfCallbackTimer : 0),
                CommonButtons = NativeMethods.TdcbfCancelButton,
                WindowTitle = Alloc(allocations, Runly.Core.Shell.RunlyRegistryLayout.ApplicationName + UiLanguage.Pick(" — Script çalıştırılacak", " — 运行脚本")),
                MainIcon = icon,
                MainInstruction = Alloc(allocations, mainInstruction),
                Content = Alloc(allocations, BuildContent(script, commandLine, verdict)),
                // The run button is deliberately not the default: Cancel is, and Esc cancels (SPEC 6).
                DefaultButton = NativeMethods.IdCancel,
                Width = DialogWidthDialogUnits,
            };

            SetLocalizedButtons(ref config, allocations, [(RunButtonId, runButtonText)]);

            if (offersTrust)
            {
                SetRadioButtons(ref config, allocations,
                [
                    (RadioOnlyOnceId, UiLanguage.Pick("Sadece bu sefer", "仅运行这一次")),
                    (RadioTrustFileId, UiLanguage.Pick("Bu dosyaya her zaman güven", "始终信任此文件")),
                    (RadioTrustFolderId, UiLanguage.Pick("Bu klasördeki her şeye güven", "信任此文件夹中的所有文件")),
                ]);
                config.DefaultRadioButton = RadioOnlyOnceId;
            }

            if (isMotw)
            {
                config.VerificationText = Alloc(allocations, UiLanguage.Pick("İnternet işaretini kaldır", "移除互联网来源标记"));
            }

            var code = BuildCodePreview(script);
            if (code.Length != 0)
            {
                config.ExpandedInformation = Alloc(allocations, code);
                config.ExpandedControlText = Alloc(allocations, UiLanguage.Pick("Kodu gizle", "隐藏代码"));
                config.CollapsedControlText = Alloc(allocations, UiLanguage.Pick("Önce kodu göster", "先查看代码"));
            }

            s_delayPending = isMotw;
            s_delayedButtonId = isMotw ? RunButtonId : 0;
            config.Callback = isMotw
                ? (nint)(delegate* unmanaged<nint, uint, nint, nint, nint, int>)&SecurityDialogCallback
                : 0;

            var hresult = NativeMethods.TaskDialogIndirect(in config, out var pressedButton, out var radio, out var verificationChecked);
            if (hresult != 0)
            {
                _logger.Error($"Güvenlik diyaloğu gösterilemedi (HRESULT 0x{hresult:X8}).");
                return null;
            }

            if (pressedButton != RunButtonId)
            {
                return SecurityDecision.Cancelled;
            }

            return new SecurityDecision
            {
                Allow = true,
                Reason = SecurityDecisionReason.UserApproved,
                RememberFile = offersTrust && radio == RadioTrustFileId,
                RememberFolder = offersTrust && radio == RadioTrustFolderId,
                StripMotw = isMotw && verificationChecked != 0,
            };
        }
        finally
        {
            s_delayPending = false;
            s_delayedButtonId = 0;
            Free(allocations);
        }
    }

    /// <inheritdoc />
    public string? AskArgs(ScriptInfo script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return ArgumentPromptDialog.Show(script.FileName, _logger);
    }

    /// <inheritdoc />
    public void ShowError(string title, string body)
    {
        if (!ShowSimple(title, body, NativeMethods.TdErrorIcon, NativeMethods.TdcbfOkButton, null, out _))
        {
            // The dialog itself failed; the console is the only channel left.
            Console.Error.WriteLine($"{title}: {body}");
        }
    }

    /// <summary>Shows the neon "Ayarları aç" question; returns whether that button was pressed.</summary>
    internal bool AskOpenSettings(string title, string body, string fileName)
    {
        if (MissingHandlerDialog.Show(title, body, fileName, _logger) is { } answer)
        {
            return answer;
        }

        // No GUI surface (console host, or the window could not be created): stderr is the only channel left.
        Console.Error.WriteLine($"{title}: {body}");
        return false;
    }

    /// <summary>
    /// Shows which processes hold a file open and offers to end them (K33). Returns <see langword="true"/>
    /// when the user asked for that; the caller decides what to retry afterwards.
    /// </summary>
    internal bool AskUnlock(string fileName, IReadOnlyList<FileLockHolder> holders)
    {
        ArgumentNullException.ThrowIfNull(holders);

        var body = new StringBuilder();
        body.Append(UiLanguage.Pick($"\"{fileName}\" şu an başka bir program tarafından kullanılıyor:\n\n", $"“{fileName}”正在被以下程序占用：\n\n"));

        foreach (var holder in holders)
        {
            body.Append("• ").Append(holder.Name).Append(" (PID ").Append(holder.ProcessId).Append(')');
            if (holder.ExecutablePath is { Length: > 0 } path)
            {
                body.Append('\n').Append("   ").Append(path);
            }

            body.Append('\n');
        }

        body.Append(UiLanguage.Pick("\nBu programları kapatırsanız kaydedilmemiş çalışmaları kaybolabilir.", "\n结束这些程序可能会丢失尚未保存的内容。"));

        const int endButtonId = 3001;
        var pressed = ShowSimple(
            UiLanguage.Pick("Dosya kullanımda", "文件正在使用中"),
            body.ToString(),
            NativeMethods.TdWarningIcon,
            NativeMethods.TdcbfCancelButton,
            [(endButtonId, UiLanguage.Pick("Sonlandır ve yeniden dene", "结束进程并重试"))],
            out var button);

        return pressed && button == endButtonId;
    }

    private bool ShowSimple(
        string title,
        string body,
        nint icon,
        int commonButtons,
        (int Id, string Text)[]? customButtons,
        out int pressedButton)
    {
        pressedButton = NativeMethods.IdCancel;
        var allocations = new List<nint>();
        try
        {
            var config = new NativeMethods.TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<NativeMethods.TaskDialogConfig>(),
                Parent = NativeMethods.GetConsoleWindow(),
                Flags = NativeMethods.TdfAllowDialogCancellation,
                CommonButtons = commonButtons,
                WindowTitle = Alloc(allocations, Runly.Core.Shell.RunlyRegistryLayout.ApplicationName),
                MainIcon = icon,
                MainInstruction = Alloc(allocations, title),
                Content = Alloc(allocations, body),
                Width = DialogWidthDialogUnits,
            };

            SetLocalizedButtons(ref config, allocations, customButtons);

            var hresult = NativeMethods.TaskDialogIndirect(in config, out pressedButton, out _, out _);
            if (hresult == 0)
            {
                return true;
            }

            _logger.Error($"Diyalog gösterilemedi (HRESULT 0x{hresult:X8}): {title}");
            return false;
        }
        finally
        {
            Free(allocations);
        }
    }

    // TDN_TIMER fires roughly every 200 ms with the elapsed milliseconds in lParam; the run button
    // starts disabled so a reflex click cannot approve a downloaded script (T3.md).
    [UnmanagedCallersOnly]
    private static int SecurityDialogCallback(nint hwnd, uint notification, nint wParam, nint lParam, nint refData)
    {
        switch (notification)
        {
            case NativeMethods.TdnCreated when s_delayPending:
                NativeMethods.SendMessageW(hwnd, NativeMethods.TdmEnableButton, s_delayedButtonId, 0);
                break;

            // TDN_TIMER carries the elapsed milliseconds in wParam; lParam is the (unused) reference data.
            case NativeMethods.TdnTimer when s_delayPending && (long)wParam >= MotwDelayMilliseconds:
                NativeMethods.SendMessageW(hwnd, NativeMethods.TdmEnableButton, s_delayedButtonId, 1);
                s_delayPending = false;
                break;
        }

        return 0;
    }

    private static string BuildContent(ScriptInfo script, string commandLine, SecurityVerdict verdict)
    {
        var builder = new StringBuilder();

        if (verdict == SecurityVerdict.MotwBlocked)
        {
            builder.Append(UiLanguage.Pick("Bu dosya başka bir bilgisayardan geldi ve güvenli olmayabilir", "此文件来自其他计算机，可能不安全"))
                   .Append(script.ZoneId is { } zone ? UiLanguage.Pick($" (bölge {zone}).", $"（区域 {zone}）。") : UiLanguage.Pick(".", "。"))
                   .Append('\n')
                   .Append('\n');
        }
        else if (verdict == SecurityVerdict.Changed)
        {
            builder.Append(UiLanguage.Pick("İçeriği en son onayladığınız hâlinden farklı.\n\n", "文件内容与您上次确认时不同。\n\n"));
        }

        builder.Append(UiLanguage.Pick("Tam yol:\n", "完整路径：\n")).Append(script.Path).Append('\n').Append('\n');
        builder.Append(UiLanguage.Pick("Uzantı: ", "扩展名：")).Append(script.Extension.Length == 0 ? UiLanguage.Pick("(yok)", "（无）") : script.Extension).Append('\n');
        builder.Append(UiLanguage.Pick("Boyut: ", "大小：")).Append(script.SizeBytes.ToString("N0", CultureInfo.InvariantCulture)).Append(UiLanguage.Pick(" bayt\n", " 字节\n"));
        builder.Append(UiLanguage.Pick("Değiştirilme: ", "修改时间："))
               .Append(script.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
               .Append('\n').Append('\n');
        builder.Append(UiLanguage.Pick("Çalışacak komut:\n", "将执行的命令：\n")).Append(commandLine);

        return builder.ToString();
    }

    private static string BuildCodePreview(ScriptInfo script)
    {
        if (script.FirstLines.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var line in script.FirstLines)
        {
            var trimmed = line.Length > MaxExpandedLineLength ? line[..MaxExpandedLineLength] + "…" : line;
            builder.Append(trimmed).Append('\n');
        }

        return builder.ToString().TrimEnd('\n');
    }

    // Common-button captions follow the OS language. Keep their Win32 IDs but supply Chinese
    // captions explicitly, so the selected Runly language also works on a non-Chinese Windows install.
    private static void SetLocalizedButtons(
        ref NativeMethods.TaskDialogConfig config,
        List<nint> allocations,
        (int Id, string Text)[]? customButtons)
    {
        if (!UiLanguage.IsChinese)
        {
            if (customButtons is { Length: > 0 }) SetCustomButtons(ref config, allocations, customButtons);
            return;
        }

        var buttons = new List<(int Id, string Text)>(customButtons ?? []);
        if ((config.CommonButtons & NativeMethods.TdcbfOkButton) != 0)
        {
            buttons.Add((NativeMethods.IdOk, "确定"));
        }
        if ((config.CommonButtons & NativeMethods.TdcbfCancelButton) != 0)
        {
            buttons.Add((NativeMethods.IdCancel, "取消"));
        }
        config.CommonButtons &= ~(NativeMethods.TdcbfOkButton | NativeMethods.TdcbfCancelButton);
        if (buttons.Count > 0) SetCustomButtons(ref config, allocations, [.. buttons]);
    }

    private static void SetCustomButtons(ref NativeMethods.TaskDialogConfig config, List<nint> allocations, (int Id, string Text)[] buttons)
    {
        config.Buttons = AllocButtons(allocations, buttons);
        config.ButtonCount = (uint)buttons.Length;
    }

    private static void SetRadioButtons(ref NativeMethods.TaskDialogConfig config, List<nint> allocations, (int Id, string Text)[] buttons)
    {
        config.RadioButtons = AllocButtons(allocations, buttons);
        config.RadioButtonCount = (uint)buttons.Length;
    }

    private static nint AllocButtons(List<nint> allocations, (int Id, string Text)[] buttons)
    {
        var block = Marshal.AllocHGlobal(sizeof(NativeMethods.TaskDialogButton) * buttons.Length);
        allocations.Add(block);

        var typed = (NativeMethods.TaskDialogButton*)block;
        for (var i = 0; i < buttons.Length; i++)
        {
            typed[i] = new NativeMethods.TaskDialogButton
            {
                ButtonId = buttons[i].Id,
                ButtonText = Alloc(allocations, buttons[i].Text),
            };
        }

        return block;
    }

    private static nint Alloc(List<nint> allocations, string text)
    {
        var pointer = Marshal.StringToHGlobalUni(text);
        allocations.Add(pointer);
        return pointer;
    }

    private static void Free(List<nint> allocations)
    {
        foreach (var pointer in allocations)
        {
            Marshal.FreeHGlobal(pointer);
        }
    }
}
