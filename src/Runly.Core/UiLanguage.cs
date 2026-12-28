namespace Runly.Core;

/// <summary>Display language shared by the settings window and the NativeAOT launchers.
/// Does not change the culture used to parse commands, identifiers or configuration.</summary>
public static class UiLanguage
{
    /// <summary>Language for new profiles and before the launcher has loaded a profile.</summary>
    public const string Default = "zh";

    // Library consumers that do not select a UI language keep the original neutral strings.
    private static volatile string s_current = "tr";

    /// <summary>Two-letter language code used by the current process.</summary>
    public static string Current
    {
        get => s_current;
        set => s_current = value?.Trim().ToLowerInvariant() switch
        {
            "tr" or "tr-tr" => "tr",
            "en" or "en-us" or "en-gb" => "en",
            _ => Default,
        };
    }

    /// <summary>Whether to display Simplified Chinese.</summary>
    public static bool IsChinese => Current == "zh";

    /// <summary>For surfaces that originally only provided Turkish, keep the original outside zh.</summary>
    public static string Pick(string tr, string zh) => IsChinese ? zh : tr;
}
