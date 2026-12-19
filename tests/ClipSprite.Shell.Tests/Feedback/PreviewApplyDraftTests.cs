using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using System.Windows.Threading;
using ClipSprite.App;
using ClipSprite.App.Views;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4K-R1: a play start applies the draft before it animates, and the
/// sample's sprite size keeps room for the gap.
/// </summary>
/// <remarks>
/// The Owner reported "精灵的方向调节了上下之后他并没有变……有时候调完之后过一会才变".
/// The window skips its settled redraw while a play is on screen; the play itself
/// only ever composed a frame and never rebuilt the scene, so the text bar and
/// the selection stayed where the previous direction had put them until some
/// later redraw - and the frame is anchored to that stale selection, so the whole
/// sample froze. These tests pin that <see cref="FeedbackPreview.UpdateAndPlay"/>
/// applies the draft first.
/// </remarks>
public sealed class PreviewApplyDraftTests : IDisposable
{
    private readonly TempDirectory _directory = new("preview-apply-draft");

    public void Dispose() => _directory.Dispose();
    private static FeedbackSettings Draft(
        string direction = "down",
        int size = 76,
        int gapPx = 12) =>
        SettingsDefaults.Current.Feedback with
        {
            SpriteEnabled = true,
            SpriteDirection = direction,
            SpriteTargetHeightPx = size,
            SpriteGapPx = gapPx,
        };

    /// <summary>The text bar's top edge as actually laid out in the scene.</summary>
    private static double BarTop(FeedbackPreview preview) =>
        preview.Scene.Children
            .OfType<Rectangle>()
            .Where(r => r.Fill is SolidColorBrush brush
                        && brush.Color == Color.FromRgb(0xF1, 0xF4, 0xF8))
            .Select(Canvas.GetTop)
            .Single();

    [Fact]
    public void APlayStartMovesTheTextBarBeforeTheAnimationRuns()
    {
        var result = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.Update(Draft("down"));
            var barBefore = BarTop(preview);
            var selectionBefore = preview.LastSelection;

            // The direction chip's own path: the window's play debounce reaches
            // UpdateAndPlay 160 ms after the click, and the settled redraw is
            // skipped while the play is on screen.
            preview.UpdateAndPlay(Draft("up"));

            return (
                barBefore,
                barAfter: BarTop(preview),
                selectionBefore,
                selectionAfter: preview.LastSelection,
                playing: preview.IsPlaying,
                played: preview.PlayStartCount);
        });

        var downBar = FeedbackPreview.TextBarFor(SpriteDirection.Down);
        var upBar = FeedbackPreview.TextBarFor(SpriteDirection.Up);

        Assert.Equal(downBar.Top, result.barBefore);
        Assert.Equal(upBar.Top, result.barAfter);
        Assert.NotEqual(result.barBefore, result.barAfter);
        Assert.NotEqual(result.selectionBefore.Top, result.selectionAfter.Top);
        Assert.True(result.playing);
        Assert.Equal(1, result.played);
    }

    [Fact]
    public void TheNewSelectionIsWhereTheFrameIsAnchored()
    {
        // The frame is anchored on LastSelection; a play start that did not
        // refresh the scene left the sprite planning against the old side.
        var sides = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.Update(Draft("down", size: 48));
            var down = (preview.LastSpriteBox, preview.LastSelection);

            preview.UpdateAndPlay(Draft("up", size: 48));
            var up = (preview.LastSpriteBox, preview.LastSelection);
            return (down, up);
        });

        Assert.True(
            sides.down.Item1.Top >= sides.down.Item2.Bottom,
            $"down: sprite at {sides.down.Item1.Top} is not under the selection at {sides.down.Item2.Bottom}");
        Assert.True(
            sides.up.Item1.Bottom <= sides.up.Item2.Top,
            $"up: sprite ends at {sides.up.Item1.Bottom}, past the selection top {sides.up.Item2.Top}");
    }

    [Fact]
    public void TheScaledNoteIsDrawnOnThePlayStartToo()
    {
        // The note used to be decided after the scene had already been built,
        // so it only appeared on the next redraw.
        var note = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.UpdateAndPlay(Draft(size: 480));

            return preview.Scene.Children
                .OfType<TextBlock>()
                .Any(t => t.Text == FeedbackPreview.ScaledDownNote);
        });

        Assert.True(note, "the play start must draw 已缩小显示 for a sprite it had to cap");
    }

    [Theory]
    [InlineData(2, 2, "down")]
    [InlineData(72, 72, "down")]
    [InlineData(108, 108, "down")]
    [InlineData(140, 108, "down")]
    [InlineData(480, 108, "down")]
    [InlineData(480, 130, "left")]
    [InlineData(480, 130, "right")]
    public void TheSampleSpriteSizeKeepsRoomForTheGap(int requested, int expected, string direction)
    {
        var size = FeedbackPreview.SampleSizeFor(
            Draft(direction),
            FeedbackPreview.SelectionFor(SpriteDirectionText.Parse(direction)),
            new PhysicalRect(0, 0, 360, 200),
            requested);

        Assert.Equal(expected, size);
    }

    [Fact]
    public void TheLargestSpriteStillMovesThroughTheWholeGapSlider()
    {
        // The Owner's two sliders share one canvas: at 480 px the sprite takes
        // everything the 200 px canvas has unless the sample keeps the gap's
        // own room.
        var tops = new List<double>();
        foreach (var percent in new[] { 0, 25, 50, 100 })
        {
            tops.Add(StaUi.Run(() =>
            {
                var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
                preview.Update(Draft(
                    size: 480,
                    gapPx: FeedbackParameterRanges.SpriteGap.FromPercent(percent)));
                return preview.LastSpriteBox.Top;
            }));
        }

        for (var i = 1; i < tops.Count; i++)
        {
            Assert.True(
                tops[i] > tops[i - 1],
                $"gap {i}: {tops[i]} px is not further than {tops[i - 1]} px");
        }

        Assert.True(
            tops[^1] - tops[0] > 30,
            $"the whole slider moved the sprite only {tops[^1] - tops[0]} px");
    }

    [Fact]
    public void ClickingADirectionChipMovesTheBarBeforeThePlayEnds()
    {
        var bars = StaUi.Run(() =>
        {
            var window = CreateWindow();
            window.ShowSection("sprite");
            var preview = (FeedbackPreview)window.FindName("SpritePreview");

            // The page switch plays once; let it settle before measuring.
            PumpFor(TimeSpan.FromMilliseconds(500));
            var before = BarTop(preview);

            var up = (ToggleButton)window.FindName("SpriteDirectionUp");
            up.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // 160 ms is the play debounce; the settled redraw is at 250 ms and is
            // skipped while the play is on screen. The bar has to have moved by
            // then, or the direction has not taken effect at all.
            PumpFor(TimeSpan.FromMilliseconds(400));
            return (
                before,
                after: BarTop(preview),
                draft: window.CurrentSettings.Feedback.SpriteDirection,
                plays: preview.PlayStartCount);
        });

        Assert.Equal("up", bars.draft);
        Assert.Equal(FeedbackPreview.TextBarFor(SpriteDirection.Down).Top, bars.before);
        Assert.Equal(FeedbackPreview.TextBarFor(SpriteDirection.Up).Top, bars.after);

        // The page switch (1) and the direction chip (2): every discrete control
        // is one play, and that play is what carries the new scene.
        Assert.Equal(2, bars.plays);
    }

    private static void PumpFor(TimeSpan time)
    {
        var deadline = DateTime.UtcNow + time;
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
    }

    private MainWindow CreateWindow()
    {
        var window = new MainWindow();
        window.Bind(
            SettingsDefaults.Current,
            _directory.Path,
            _ => null,
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new ClipSprite.Sprites.SpriteDeleteResult(false, "not-found", false));
        return window;
    }
}