using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>Task M2-4F S6: every row and page has hover help of the right shape.</summary>
public sealed class SettingsHelpCatalogTests
{
    [Fact]
    public void EveryRowHasHelpText()
    {
        Assert.Equal(43, SettingsHelpCatalog.Rows.Count);
        Assert.All(SettingsHelpCatalog.Rows, row =>
        {
            Assert.False(string.IsNullOrWhiteSpace(row.Id));
            Assert.False(string.IsNullOrWhiteSpace(row.Title));
            Assert.False(string.IsNullOrWhiteSpace(row.Help));
        });
        Assert.Equal(
            SettingsHelpCatalog.Rows.Count,
            SettingsHelpCatalog.Rows.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void PageNotesCoverAllPages()
    {
        var expected = new[] { "高亮", "精灵", "历史记录", "捕获与隐私", "常规", "存储与数据", "关于 ClipSprite" };
        Assert.Equal(expected.Length, SettingsHelpCatalog.PageNotes.Count);
        foreach (var page in expected)
        {
            Assert.True(SettingsHelpCatalog.PageNotes.ContainsKey(page), "missing page note: " + page);
            Assert.False(string.IsNullOrWhiteSpace(SettingsHelpCatalog.PageNotes[page]));
        }
    }

    [Fact]
    public void HelpTextMeetsMinimumLength()
    {
        Assert.All(
            SettingsHelpCatalog.Rows,
            row => Assert.True(
                row.Help.Length >= SettingsHelpCatalog.MinimumHelpLength,
                row.Id + " help is " + row.Help.Length + " chars, need >= " + SettingsHelpCatalog.MinimumHelpLength));
    }
}
