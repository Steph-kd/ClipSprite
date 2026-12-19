using System.IO;
using System.Xml.Linq;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>Task M2-4G: the two P1 UI corrections, checked against the XAML itself.</summary>
public sealed class UiFixTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string ReadRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }
        }

        throw new FileNotFoundException(relative);
    }

    private static XDocument Load(string relative) => XDocument.Parse(ReadRepoFile(relative));

    private static XElement? OwningGrid(XElement element)
    {
        var current = element.Parent;
        while (current is not null)
        {
            if (current.Name.LocalName == "Grid")
            {
                return current;
            }

            current = current.Parent;
        }

        return null;
    }

    private static int ColumnCount(XElement grid)
    {
        var declarations = grid.Elements().FirstOrDefault(e => e.Name.LocalName == "Grid.ColumnDefinitions");
        return declarations?.Elements().Count(e => e.Name.LocalName == "ColumnDefinition") ?? 0;
    }

    [Fact]
    public void Every_grid_using_column_one_declares_two_columns()
    {
        var main = Load(@"src\ClipSprite.App\MainWindow.xaml");
        var columnOne = main.Descendants()
            .Where(e => (string?)e.Attribute("Grid.Column") == "1")
            .ToArray();

        Assert.NotEmpty(columnOne);
        foreach (var element in columnOne)
        {
            var grid = OwningGrid(element);
            Assert.NotNull(grid);
            Assert.True(
                ColumnCount(grid!) >= 2,
                $"{element.Name.LocalName} uses Grid.Column=1 but its Grid declares {ColumnCount(grid!)} columns");
        }
    }

    [Fact]
    public void The_diagnostics_retention_row_shows_a_short_note()
    {
        const string note = "转储 7 天 · 10 份　日志 14 天 · 30 份";
        var main = Load(@"src\ClipSprite.App\MainWindow.xaml");

        var label = Assert.Single(
            main.Descendants(Presentation + "TextBlock"),
            e => (string?)e.Attribute("Text") == note);
        Assert.Equal(note, (string?)label.Attribute("Text"));
        Assert.Equal("1", (string?)label.Parent?.Attribute("Grid.Column"));

        var grid = OwningGrid(label);
        Assert.NotNull(grid);
        Assert.Equal(2, ColumnCount(grid!));
        Assert.DoesNotContain("转储保留", ReadRepoFile(@"src\ClipSprite.App\MainWindow.xaml"));
    }

    [Fact]
    public void Segment_radio_style_has_a_minimum_touch_target()
    {
        var theme = Load(@"src\ClipSprite.App\Themes\Controls.xaml");
        var style = Assert.Single(
            theme.Descendants(Presentation + "Style"),
            e => (string?)e.Attribute(Xaml + "Key") == "CsSegmentRadio");

        var setters = style.Elements(Presentation + "Setter")
            .ToDictionary(e => (string?)e.Attribute("Property") ?? string.Empty, e => (string?)e.Attribute("Value"));

        Assert.Equal("78", setters["MinWidth"]);
        Assert.Equal("26", setters["MinHeight"]);
        Assert.Equal("13,0", setters["Padding"]);
        Assert.Equal("Display", setters["TextOptions.TextFormattingMode"]);

        var selected = Assert.Single(
            style.Descendants(Presentation + "Trigger"),
            t => (string?)t.Attribute("Property") == "IsChecked" && (string?)t.Attribute("Value") == "True");
        var weight = Assert.Single(
            selected.Elements(Presentation + "Setter"),
            s => (string?)s.Attribute("Property") == "FontWeight");
        Assert.Equal("SemiBold", (string?)weight.Attribute("Value"));

        var main = Load(@"src\ClipSprite.App\MainWindow.xaml");
        Assert.Contains(main.Descendants(Presentation + "Border"), border =>
            (string?)border.Attribute("CornerRadius") == "15.5"
            && (string?)border.Attribute("Padding") == "2.5"
            && border.Descendants(Presentation + "RadioButton").Any(r =>
                ((string?)r.Attribute("Style") ?? string.Empty).Contains("CsSegmentRadio")));
    }
}
