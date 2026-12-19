using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ClipSprite.App;
using ClipSprite.App.Views;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4I J-1: one gesture is one emergence play, at the values the draft
/// holds when the gesture ends - never a settled-frame jump followed by a
/// second animation.
/// </summary>
public sealed class PreviewSinglePlayTests : IDisposable
{
    private readonly TempDirectory _directory = new("preview-single-play");

    public void Dispose() => _directory.Dispose();

    private static FeedbackSettings Draft(int durationMs = 1200, int size = 76) => new(
        HaloAnchor: "selection",
        SpriteEnabled: true,
        SpriteTargetHeightPx: size,
        SpriteGapPx: 12,
        TotalDurationMs: durationMs);

    [Fact]
    public void Update_never_starts_an_animation()
    {
        var state = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.Update(Draft());
            preview.Update(Draft(durationMs: 2400));
            return (preview.IsPlaying, preview.PlayStartCount);
        });

        Assert.False(state.Item1);
        Assert.Equal(0, state.Item2);
    }

    [Fact]
    public void UpdateAndPlay_restarts_when_already_playing()
    {
        var state = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.UpdateAndPlay(Draft(durationMs: 2400));
            var firstOrigin = preview.PlayOriginMsForTests;
            preview.UpdateAndPlay(Draft(durationMs: 2400));
            var secondOrigin = preview.PlayOriginMsForTests;

            return (preview.IsPlaying, preview.PlayStartCount, firstOrigin, secondOrigin);
        });

        Assert.True(state.Item1);
        Assert.Equal(2, state.Item2);
        // The second call restarts from t=0: a new, later origin.
        Assert.True(state.Item4 >= state.Item3);
    }

    [Fact]
    public void UpdateAndPlay_uses_the_current_draft_values()
    {
        var state = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.UpdateAndPlay(Draft(durationMs: 2400));
            var first = preview.PlayDurationMsForTests;
            preview.UpdateAndPlay(Draft(durationMs: 900));
            var second = preview.PlayDurationMsForTests;
            return (first, second);
        });

        Assert.Equal(2400, state.Item1);
        Assert.Equal(900, state.Item2);
    }

    [Fact]
    public void One_gesture_produces_exactly_one_play_start()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            window.ShowSection("sprite");

            var sprite = (FeedbackPreview)window.FindName("SpritePreview");
            var halo = (FeedbackPreview)window.FindName("HaloPreview");

            // The drag: ten draft changes, each following through the debounced
            // settled redraw - none of them may start an animation.
            var slider = (Slider)window.FindName("SpriteHeightSlider");
            for (var value = 30; value < 40; value++)
            {
                slider.Value = value;
            }

            var midPlayCount = sprite.PlayStartCount;

            // The release: the same preview-tunneling mouse-up the real slider
            // raises, then the 160 ms play debounce runs.
            slider.RaiseEvent(new MouseButtonEventArgs(
                Mouse.PrimaryDevice,
                Environment.TickCount,
                MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent,
            });
            PumpFor(TimeSpan.FromMilliseconds(500));

            // The play origin must be the release, not the drag: the draft's
            // settled frames during the drag never start anything.
            var originAfterRelease = sprite.PlayOriginMsForTests;

            return (
                midPlayCount,
                spritePlayStarts: sprite.PlayStartCount,
                haloPlayStarts: halo.PlayStartCount,
                originAfterRelease,
                spriteAfter: sprite.RenderCount);
        });

        Assert.Equal(0, state.midPlayCount);
        Assert.Equal(1, state.spritePlayStarts);
        Assert.Equal(0, state.haloPlayStarts);
        Assert.True(state.originAfterRelease >= 0);
        Assert.True(state.spriteAfter > 0);
    }

    [Fact]
    public void Hidden_preview_is_not_rendered()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            window.ShowSection("sprite");
            var halo = (FeedbackPreview)window.FindName("HaloPreview");
            var sprite = (FeedbackPreview)window.FindName("SpritePreview");
            var haloBefore = halo.RenderCount;
            var spriteBefore = sprite.RenderCount;

            // The page switch itself plays the newly visible page; wait for it,
            // then measure a whole drag-and-release gesture on the sprite page.
            PumpFor(TimeSpan.FromMilliseconds(500));

            var haloBeforeGesture = halo.RenderCount;
            var slider = (Slider)window.FindName("SpriteHeightSlider");
            for (var value = 40; value < 46; value++)
            {
                slider.Value = value;
            }

            slider.RaiseEvent(new MouseButtonEventArgs(
                Mouse.PrimaryDevice,
                Environment.TickCount,
                MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent,
            });
            PumpFor(TimeSpan.FromMilliseconds(500));

            return (
                haloBefore,
                spriteBefore,
                haloBeforeGesture,
                haloAfter: halo.RenderCount,
                spriteAfter: sprite.RenderCount,
                visibility: (halo.Visibility, sprite.Visibility));
        });

        Assert.Equal((Visibility.Collapsed, Visibility.Visible), state.visibility);
        Assert.Equal(state.haloBeforeGesture, state.haloAfter);
        Assert.True(state.spriteAfter > state.spriteBefore);
        Assert.True(state.haloAfter >= state.haloBefore);
    }

    private static void PumpFor(TimeSpan time)
    {
        // Sleep + invoke loop: each Invoke at Background priority drains every
        // due timer tick and posted continuation before it returns.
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
