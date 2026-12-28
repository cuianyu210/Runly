using System.Text.Json;
using System.Text.RegularExpressions;
using Runly.Settings;

namespace Runly.Core.Tests;

/// <summary>Keeps all shipped UI dictionaries interchangeable: same keys, same placeholders.</summary>
public sealed partial class LocaleCatalogTests
{
    [GeneratedRegex(@"\{[a-zA-Z]+\}")]
    private static partial Regex Placeholder();

    private static Dictionary<string, string> Load(string language)
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "src", "Runly.Settings", "locale", language + ".json"));
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
    }

    [Fact]
    public void ChineseResources_AreEmbeddedWithTheSameKeysAndPlaceholders()
    {
        var en = Load("en");
        var zh = Load("zh");
        Assert.Equal(en.Keys.ToArray(), zh.Keys.ToArray());
        Assert.Contains("zh", Strings.Languages);
        Assert.Equal("请我喝杯咖啡", Strings.GetIn("zh", "sig.support"));
        foreach (var (key, source) in en)
        {
            var translated = zh[key];
            Assert.False(string.IsNullOrWhiteSpace(translated), key);
            Assert.Equal(translated, Strings.GetIn("zh", key));
            Assert.Equal(Placeholder().Matches(source).Select(m => m.Value).Order(),
                         Placeholder().Matches(translated).Select(m => m.Value).Order());
            if (source.Contains("{0}", StringComparison.Ordinal))
            {
                Assert.Equal(System.Text.CompositeFormat.Parse(source).MinimumArgumentCount,
                             System.Text.CompositeFormat.Parse(translated).MinimumArgumentCount);
                Assert.Equal(Numbered().Matches(source).Select(m => m.Value).Order(),
                             Numbered().Matches(translated).Select(m => m.Value).Order());
            }
            if (key.EndsWith(".filter", StringComparison.Ordinal))
            {
                Assert.Equal(source.Split('|').Where((_, i) => i % 2 == 1),
                             translated.Split('|').Where((_, i) => i % 2 == 1));
            }
        }
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Numbered();

    [Fact]
    public void BothLanguages_ShareTheSameKeys()
    {
        var tr = Load("tr");
        var en = Load("en");

        Assert.Empty(tr.Keys.Except(en.Keys, StringComparer.Ordinal));
        Assert.Empty(en.Keys.Except(tr.Keys, StringComparer.Ordinal));
    }

    [Fact]
    public void BothLanguages_ShareTheSamePlaceholders()
    {
        var tr = Load("tr");
        var en = Load("en");

        foreach (var pair in tr)
        {
            var source = Placeholder().Matches(pair.Value).Select(match => match.Value).OrderBy(value => value, StringComparer.Ordinal);
            var target = Placeholder().Matches(en[pair.Key]).Select(match => match.Value).OrderBy(value => value, StringComparer.Ordinal);
            Assert.Equal(source, target);
        }
    }

    [Fact]
    public void ApplicationPickerKeys_ArePresentInBothLanguages()
    {
        string[] required =
        [
            "catalog.searchLabel", "catalog.searchClear", "catalog.searchResults", "catalog.searchNoResults",
            "catalog.chooseApp", "chooseApp.title", "chooseApp.prompt", "chooseApp.promptRun",
            "chooseApp.searchLabel", "chooseApp.searchHelp", "chooseApp.suggested", "chooseApp.browse", "chooseApp.select",
            "chooseApp.empty", "chooseApp.filter", "chooseApp.pickOne", "chooseApp.noRow", "chooseApp.assigned",
            "handler.choosePrompt", "handler.notSelectedDetail", "bind.openFileTypePage",
            "bind.needsInstall", "bind.notRegistered", "install.launcherMissing",
        ];

        var tr = Load("tr");
        var en = Load("en");

        foreach (var key in required)
        {
            Assert.False(string.IsNullOrWhiteSpace(tr.GetValueOrDefault(key)), $"tr.json is missing {key}");
            Assert.False(string.IsNullOrWhiteSpace(en.GetValueOrDefault(key)), $"en.json is missing {key}");
        }
    }
}
