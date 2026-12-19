using System.IO;
using System.Text;
using ClipSprite.Core.Halo;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// Window-scoped halo settings: an older file loads with the documented
/// defaults, and a hand-edited value falls back instead of throwing.
/// </summary>
/// <remarks>
/// Task M2-3 §2.4 removed the 边框深度 control: the depth the window halo uses
/// is now the halo thickness, so <c>haloWindowDepthPx</c> is kept in the model
/// for file compatibility but derived on load. The tests below assert that
/// derivation rather than the old independent 4–48 range.
/// </remarks>
public sealed class HaloWindowSettingsTests : IDisposable
{
    private readonly TempDirectory _directory = new("halo-window");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    public void Dispose() => _directory.Dispose();

    private JsonSettingsStore StoreWith(string feedbackJson)
    {
        Directory.CreateDirectory(_directory.Path);
        File.WriteAllText(
            ConfigPath,
            "{\"schemaVersion\":3,\"feedback\":{" + feedbackJson + "}}",
            Encoding.UTF8);
        return new JsonSettingsStore(ConfigPath);
    }

    [Fact]
    public void TheDefaultsAreSelectionAllTwelve()
    {
        var feedback = SettingsDefaults.Current.Feedback;

        Assert.Equal("selection", feedback.HaloAnchor);
        Assert.Equal("all", feedback.HaloEdges);
        Assert.Equal(feedback.HaloThicknessPx, feedback.HaloWindowDepthPx);
    }

    [Fact]
    public void AnOlderFileWithoutTheFieldsLoadsTheDefaults()
    {
        var loaded = StoreWith("\"haloEnabled\":true").Load();

        Assert.Equal("selection", loaded.Feedback.HaloAnchor);
        Assert.Equal("all", loaded.Feedback.HaloEdges);
        Assert.Equal(loaded.Feedback.HaloThicknessPx, loaded.Feedback.HaloWindowDepthPx);
    }

    [Fact]
    public void WindowScopeAndASingleEdgeRoundTripThroughSave()
    {
        var store = new JsonSettingsStore(ConfigPath);
        store.Save(SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with
            {
                HaloAnchor = "window",
                HaloEdges = "top,right",
                HaloThicknessPx = 20,
            },
        });

        var loaded = new JsonSettingsStore(ConfigPath).Load().Feedback;

        Assert.Equal("window", loaded.HaloAnchor);
        Assert.Equal("top,right", loaded.HaloEdges);
        Assert.Equal(20, loaded.HaloWindowDepthPx);
    }

    [Fact]
    public void AnUnknownAnchorFallsBackToSelectionWithAWarning()
    {
        var store = StoreWith("\"haloAnchor\":\"monitor\"");
        var loaded = store.Load();

        Assert.Equal("selection", loaded.Feedback.HaloAnchor);
        Assert.Contains("unknown-value:feedback.haloAnchor->selection", store.LastOutcome.Warnings);
    }

    [Fact]
    public void AnUnknownEdgeFallsBackToAllWithAWarning()
    {
        var store = StoreWith("\"haloEdges\":\"diagonal\"");
        var loaded = store.Load();

        Assert.Equal("all", loaded.Feedback.HaloEdges);
        Assert.Contains("unknown-value:feedback.haloEdges->all", store.LastOutcome.Warnings);
    }

    [Fact]
    public void ADepthInTheFileIsReplacedByTheThicknessWithAWarning()
    {
        var store = StoreWith("\"haloThicknessPx\":22,\"haloWindowDepthPx\":0");
        var loaded = store.Load();

        // The stored depth is ignored: the window halo's band width follows the
        // 粗细 slider now, so the two can never disagree again.
        Assert.Equal(22, loaded.Feedback.HaloWindowDepthPx);
        Assert.Contains(
            "derived:feedback.haloWindowDepthPx:0->22",
            store.LastOutcome.Warnings);
    }

    [Fact]
    public void EdgeTokensAreNormalizedToCanonicalOrder()
    {
        var loaded = StoreWith("\"haloEdges\":\" Right , TOP \"").Load();

        Assert.Equal("top,right", loaded.Feedback.HaloEdges);
    }

    [Fact]
    public void AWrongJsonTypeForTheAnchorIsTolerated()
    {
        var loaded = StoreWith("\"haloAnchor\":42").Load();

        Assert.Equal("selection", loaded.Feedback.HaloAnchor);
    }

    [Fact]
    public void TheStoredEdgeListParsesBackToTheSameMask()
    {
        var loaded = StoreWith("\"haloEdges\":\"bottom,left\"").Load();

        Assert.Equal(
            HaloEdgeMask.Bottom | HaloEdgeMask.Left,
            HaloEdgeText.Parse(loaded.Feedback.HaloEdges));
    }
}
