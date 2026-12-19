using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// Task M2-4J F-2: the close button is the one control in a title bar that
/// reads as destructive, so it turns red on hover and deeper red while pressed.
/// The colours live in <c>Tokens.xaml</c>; the style only names brushes.
/// </summary>
/// <remarks>
/// <para>
/// <c>StaticResource</c> is resolved when the dictionary loads and the brush is
/// frozen into the template, so a setter holds a brush with the token's colour
/// and not the token's identity. The key is therefore recovered by colour, and
/// a second assertion scans the style for hex literals: the two together say
/// "this style paints token colours, and it names them nowhere by hand".
/// </para>
/// </remarks>
public sealed class CloseButtonStyleTests
{
    private const string StyleKey = "CsCloseButton";
    private const string HoverBackgroundKey = "CsDangerSoft";
    private const string HoverIconKey = "CsDangerIcon";
    private const string PressedBackgroundKey = "CsDangerSoftPressed";
    private const string PressedIconKey = "CsDangerIconPressed";
    private const string RestIconKey = "CsCloseIcon";

    [Fact]
    public void CloseButton_hoverUsesDangerBrush()
    {
        var result = StaUi.Run(() =>
        {
            var resources = Application.Current.Resources;
            var style = Assert.IsType<Style>(Lookup(resources, StyleKey));

            var rest = style.Setters.OfType<Setter>()
                .Last(setter => setter.Property == Control.ForegroundProperty)
                .Value;

            var template = style.Setters.OfType<Setter>()
                .Single(setter => setter.Property == Control.TemplateProperty)
                .Value as ControlTemplate
                ?? throw new InvalidOperationException("the style has no template");

            var hover = template.Triggers.OfType<Trigger>()
                .Single(value => value.Property == UIElement.IsMouseOverProperty);
            var pressed = template.Triggers.OfType<Trigger>()
                .Single(value => value.Property == ButtonBase.IsPressedProperty);

            return (
                rest: KeyOf(resources, rest),
                hoverBackground: KeyOf(resources, SetterValue(hover, "Chrome", Border.BackgroundProperty)),
                hoverIcon: KeyOf(resources, SetterValue(hover, null, Control.ForegroundProperty)),
                pressedBackground: KeyOf(resources, SetterValue(pressed, "Chrome", Border.BackgroundProperty)),
                pressedIcon: KeyOf(resources, SetterValue(pressed, null, Control.ForegroundProperty)),
                hoverBackgroundColour: ColourOf(resources, HoverBackgroundKey),
                hoverIconColour: ColourOf(resources, HoverIconKey),
                pressedBackgroundColour: ColourOf(resources, PressedBackgroundKey),
                pressedIconColour: ColourOf(resources, PressedIconKey),
                restIconColour: ColourOf(resources, RestIconKey));
        });

        Assert.Equal(RestIconKey, result.rest);
        Assert.Equal(HoverBackgroundKey, result.hoverBackground);
        Assert.Equal(HoverIconKey, result.hoverIcon);
        Assert.Equal(PressedBackgroundKey, result.pressedBackground);
        Assert.Equal(PressedIconKey, result.pressedIcon);

        // No hex literal may appear inside the style: every colour is a token.
        var controls = ReadRepoFile(@"src\ClipSprite.App\Themes\Controls.xaml");
        var body = BodyOf(controls, "x:Key=\"CsCloseButton\"");
        Assert.DoesNotContain("#", body, StringComparison.Ordinal);

        // The documented colours, so a brush edited in place cannot drift.
        Assert.Equal("#FF4A5A6E", result.restIconColour);
        Assert.Equal("#FFFDECEC", result.hoverBackgroundColour);
        Assert.Equal("#FFE5484D", result.hoverIconColour);
        Assert.Equal("#FFFAD1D1", result.pressedBackgroundColour);
        Assert.Equal("#FFC62D32", result.pressedIconColour);
    }

    private static object? SetterValue(Trigger trigger, string? targetName, DependencyProperty property)
    {
        foreach (var setter in trigger.Setters.OfType<Setter>())
        {
            if (setter.Property == property
                && (targetName is null || string.Equals(setter.TargetName, targetName, StringComparison.Ordinal)))
            {
                return setter.Value;
            }
        }

        return null;
    }

    /// <summary>The resource key whose value is this very object, or a description of it.</summary>
    private static string? KeyOf(ResourceDictionary resources, object? value)
    {
        if (value is DynamicResourceExtension dyn)
        {
            return dyn.ResourceKey?.ToString();
        }

        if (value is not SolidColorBrush brush)
        {
            return value?.ToString();
        }

        foreach (var (key, token) in EveryBrush(resources))
        {
            if (token.Color == brush.Color)
            {
                return key;
            }
        }

        return "literal:" + brush.Color;
    }

    /// <summary>Every brush in the merged dictionaries, with the key it is filed under.</summary>
    private static IEnumerable<(string Key, SolidColorBrush Brush)> EveryBrush(ResourceDictionary resources)
    {
        foreach (var key in resources.Keys)
        {
            if (resources[key] is SolidColorBrush brush)
            {
                yield return (key.ToString() ?? string.Empty, brush);
            }
        }

        foreach (var merged in resources.MergedDictionaries)
        {
            foreach (var pair in EveryBrush(merged))
            {
                yield return pair;
            }
        }
    }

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

    private static string BodyOf(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, "missing signature: " + signature);
        var open = source.IndexOf('>', start);
        var close = source.IndexOf("</Style>", open, StringComparison.Ordinal);
        Assert.True(close > open, "unterminated style: " + signature);
        return source[open..close];
    }

    private static string ColourOf(ResourceDictionary resources, string key) =>
        Lookup(resources, key) is SolidColorBrush brush ? brush.Color.ToString() : "missing:" + key;

    /// <summary>Finds a key through the merged dictionaries, the way the app resolves it.</summary>
    private static object? Lookup(ResourceDictionary resources, string key)
    {
        for (var current = resources; current is not null;)
        {
            if (current.Contains(key))
            {
                return current[key];
            }

            current = current.MergedDictionaries.Count == 0 ? null : current.MergedDictionaries[0];
        }

        return null;
    }
}
