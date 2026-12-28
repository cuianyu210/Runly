using Runly.Core.Models;
using Runly.Settings.Catalog;

namespace Runly.Core.Tests;

public sealed class CatalogGridProjectionTests
{
    [Fact]
    public void Search_MatchesChineseTypeNameInCachedCatalog()
    {
        var config = new RunlyConfig();

        Assert.Contains(".js", CatalogGridProjection.GetExtensions(ExtensionCatalog.Entries, config, "images", "脚本"));
        Assert.Contains(".ttf", CatalogGridProjection.GetExtensions(ExtensionCatalog.Entries, config, "scripts", "字体"));
        Assert.Contains(".xlsx", CatalogGridProjection.GetExtensions(ExtensionCatalog.Entries, config, "images", "工作簿"));
    }

    [Fact]
    public void Search_MatchesChineseTypeNameInSuppliedCatalog()
    {
        CatalogEntry[] entries =
        [
            new() { Extension = ".sample", Category = "special", DisplayName = new("Örnek", "Sample", "示例文件") },
        ];

        Assert.Contains(".sample", CatalogGridProjection.GetExtensions(entries, new RunlyConfig(), "images", "示例"));
    }

    [Theory]
    [InlineData("zh", "示例")]
    [InlineData("zh-CN", "示例")]
    [InlineData("ZH-HANS", "示例")]
    [InlineData("en", "Sample")]
    [InlineData("tr", "Örnek")]
    public void LocalizedName_ReturnsRequestedLanguage(string language, string expected)
    {
        Assert.Equal(expected, new LocalizedName("Örnek", "Sample", "示例").In(language));
    }

    [Fact]
    public void LocalizedName_FallsBackForLegacyTwoLanguageEntry()
    {
        Assert.Equal("Sample", new LocalizedName("Örnek", "Sample").In("zh"));
    }

    [Fact]
    public void SpecialCategory_IncludesDisabledCustomExtensionWithoutThrowing()
    {
        var config = new RunlyConfig
        {
            Extensions = new Dictionary<string, ExtensionMapping>(StringComparer.OrdinalIgnoreCase)
            {
                [".foo"] = new() { Category = "special", Enabled = false },
            },
        };

        var result = CatalogGridProjection.GetExtensions(ExtensionCatalog.Entries, config, "special", string.Empty);

        Assert.Contains(".foo", result);
    }

    [Fact]
    public void Search_FindsExtensionOutsideTheSelectedCategory()
    {
        var config = new RunlyConfig();

        var result = CatalogGridProjection.GetExtensions(ExtensionCatalog.Entries, config, "scripts", "md");

        Assert.Contains(".md", result);
    }

    [Fact]
    public void Search_MatchesLocalisedTypeNameAndSuggestedApplication()
    {
        var config = new RunlyConfig();

        Assert.Contains(".md", CatalogGridProjection.GetExtensions(ExtensionCatalog.Entries, config, "images", "markdown"));
        Assert.Contains(".md", CatalogGridProjection.GetExtensions(ExtensionCatalog.Entries, config, "images", "notepad.exe"));
    }
}
