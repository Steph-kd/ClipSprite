using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using ClipSprite.App;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// B-03 / B-04 (task M2-4F-R2): the settings titles are hit-tested where their
/// text is, and a disabled row still explains itself.
/// </summary>
/// <remarks>
/// The style assertions read the real <c>MainWindow.xaml</c> as XML rather than
/// opening the window: what the app builds from is that file, and a window would
/// need a desktop session the gate does not guarantee.
/// </remarks>
public sealed class RowLabelHelpTests
{
    private static readonly XNamespace Presentation =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static readonly XNamespace Xaml =
        "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument MainWindowXaml()
    {
        var path = Path.Combine(TestPaths.RepoRoot, "src", "ClipSprite.App", "MainWindow.xaml");
        Assert.True(File.Exists(path), "MainWindow.xaml not found at " + path);
        return XDocument.Load(path);
    }

    [Fact]
    public void RowLabel_style_is_left_aligned()
    {
        var document = MainWindowXaml();
        var style = document
            .Descendants(Presentation + "Style")
            .Single(element => (string?)element.Attribute(Xaml + "Key") == "RowLabel");

        var setter = style
            .Elements(Presentation + "Setter")
            .SingleOrDefault(element => (string?)element.Attribute("Property") == "HorizontalAlignment");

        // A setter on the style, not an inline property: ApplyHelpToolTips
        // matches rows by ReferenceEquals(text.Style, rowStyle), so moving this
        // onto the TextBlocks would silently unhook every tooltip.
        Assert.NotNull(setter);
        Assert.Equal("Left", (string?)setter!.Attribute("Value"));
    }

    [Fact]
    public void Every_help_title_in_the_catalog_matches_a_row_label_string()
    {
        var document = MainWindowXaml();
        var labels = document
            .Descendants(Presentation + "TextBlock")
            .Where(element => (string?)element.Attribute("Style") == "{StaticResource RowLabel}")
            .Select(element => (string?)element.Attribute("Text"))
            .Where(text => !string.IsNullOrEmpty(text))
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(labels);
        Assert.NotEmpty(SettingsHelpCatalog.Rows);

        var missing = SettingsHelpCatalog.Rows
            .Where(row => !labels.Contains(row.Title))
            .Select(row => row.Title)
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void Disabled_row_still_shows_its_tooltip()
    {
        RunOnSta(() =>
        {
            var text = new TextBlock { Text = "边框（整窗）", IsEnabled = false };
            MainWindow.AttachHelp(text, "仅「整个窗口」模式生效。", tipStyle: null);

            Assert.True(ToolTipService.GetShowOnDisabled(text));
            var toolTip = Assert.IsType<ToolTip>(text.ToolTip);
            Assert.Equal("仅「整个窗口」模式生效。", toolTip.Content);

            // The behaviour the property exists for: the same text block, still
            // disabled, keeps its help reachable.
            Assert.False(text.IsEnabled);
        });
    }

    /// <summary>WPF controls are apartment-affine; run the body on an STA thread.</summary>
    private static void RunOnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new Xunit.Sdk.XunitException(failure.ToString());
        }
    }
}
