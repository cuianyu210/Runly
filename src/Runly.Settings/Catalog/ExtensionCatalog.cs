using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Runly.Settings.Catalog;

internal static class ExtensionCatalog
{
    private const string ResourceName = "Runly.Settings.catalog.json";
    private static readonly Lazy<IReadOnlyList<CatalogEntry>> EntriesSource = new(LoadCore);
    public static IReadOnlyList<CatalogEntry> Entries => EntriesSource.Value;

    private static IReadOnlyList<CatalogEntry> LoadCore()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(Core.UiLanguage.Pick($"Embedded catalog resource '{ResourceName}' was not found.", $"未找到内嵌的文件类型目录“{ResourceName}”。"));
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        return JsonSerializer.Deserialize<CatalogEntry[]>(stream, options)
            ?? throw new InvalidDataException(Core.UiLanguage.Pick("The embedded extension catalog is empty.", "内嵌的文件类型目录为空。"));
    }
}
