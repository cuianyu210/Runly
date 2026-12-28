using System.Reflection;
using System.Text.Json;
using Runly.Core;

namespace Runly.Settings;

/// <summary>UI dictionary loaded from the embedded <c>locale/*.json</c> files. Translators edit the
/// JSON; nothing here changes. Embedded rather than satellite assemblies so the shipped layout stays
/// a single folder, and parsed at runtime because this project is never trimmed or AOT-compiled.</summary>
internal static class Strings
{
    private const string SourceLanguage = "tr";

    private static readonly Dictionary<string, Dictionary<string, string>> Catalogs = LoadCatalogs();

    /// <summary>Source text to key. Built once so a language switch is a lookup, not a scan.</summary>
    private static readonly Dictionary<string, string> KeyByText = BuildReverseIndex();

    public static string Language
    {
        get => UiLanguage.Current;
        set => UiLanguage.Current = value;
    }

    public static string Format(string key, params object?[] values) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, Get(key), values);

    public static string Get(string key) =>
        Catalogs.TryGetValue(Language, out var catalog) && catalog.TryGetValue(key, out var value)
            ? value
            : Catalogs[SourceLanguage].TryGetValue(key, out var source) ? source : key;

    /// <summary>Reads a key in a named language regardless of the current one, so a layout can be sized
    /// against the longest translation instead of whichever language happens to be showing.</summary>
    public static string GetIn(string language, string key) =>
        Catalogs.TryGetValue(language, out var catalog) && catalog.TryGetValue(key, out var value)
            ? value
            : Get(key);

    public static IReadOnlyCollection<string> Languages => Catalogs.Keys;

    public static string Translate(string text) =>
        string.IsNullOrEmpty(text) ? text : KeyByText.TryGetValue(text, out var key) ? Get(key) : text;

    public static void Apply(Control root)
    {
        // Never translate user input, selected paths, or the formatted runs of a RichTextBox.
        if (root is TextBoxBase or ListControl)
        {
            return;
        }

        root.Text = root is Label { Tag: string key } && Catalogs[SourceLanguage].ContainsKey(key)
            ? Get(key) : Translate(root.Text);
        if (root is NeonGroupPanel group) group.Title = Translate(group.Title);
        if (root is DataGridView grid)
        {
            foreach (DataGridViewColumn column in grid.Columns) column.HeaderText = Translate(column.HeaderText);
        }
        foreach (Control child in root.Controls) Apply(child);
        root.Invalidate();
    }

    private static Dictionary<string, Dictionary<string, string>> LoadCatalogs()
    {
        var catalogs = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith("Runly.Settings.locale.", StringComparison.Ordinal) ||
                !name.EndsWith(".json", StringComparison.Ordinal))
            {
                continue;
            }

            var code = name["Runly.Settings.locale.".Length..^".json".Length];
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
            if (parsed is not null) catalogs[code] = new Dictionary<string, string>(parsed, StringComparer.Ordinal);
        }

        foreach (var (code, catalog) in catalogs)
        {
            using var stream = assembly.GetManifestResourceStream($"Runly.Settings.labels.{code}.json");
            if (stream is null) continue;
            var labels = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
            if (labels is null) continue;
            foreach (var (key, value) in labels)
            {
                if (key != "app.title") catalog[key] = value;
            }
        }

        if (!catalogs.ContainsKey(SourceLanguage))
        {
            throw new InvalidOperationException(UiLanguage.Pick($"locale/{SourceLanguage}.json gömülü kaynaklarda bulunamadı.", $"未找到内嵌的语言文件 locale/{SourceLanguage}.json。"));
        }

        return catalogs;
    }

    private static Dictionary<string, string> BuildReverseIndex()
    {
        // Every language maps back to its key so switching works in both directions. A repeated value
        // resolves to the first key that declared it; the ones that repeat today are identical across
        // languages, so the winner does not matter.
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var catalog in Catalogs.Values)
        {
            foreach (var pair in catalog) index.TryAdd(pair.Value, pair.Key);
        }
        return index;
    }
}
