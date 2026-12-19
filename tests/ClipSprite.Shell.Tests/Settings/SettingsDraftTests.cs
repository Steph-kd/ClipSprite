using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// M2-4B §4.1: the draft is the only thing controls edit, and record equality
/// decides whether the window is dirty.
/// </summary>
public sealed class SettingsDraftTests
{
    private static ClipSpriteSettings Saved => SettingsDefaults.Current;

    [Fact]
    public void ANewDraft_isClean_andHoldsTheSavedValue()
    {
        var draft = new SettingsDraft(Saved);

        Assert.Same(Saved, draft.Saved);
        Assert.Equal(Saved, draft.Current);
        Assert.False(draft.IsDirty);
        Assert.Equal(SettingsSaveState.Saved, draft.State);
        Assert.Null(draft.SavedAt);
    }

    [Fact]
    public void ChangingAValue_makesTheDraftDirty_butNotTheSavedSnapshot()
    {
        var draft = new SettingsDraft(Saved);
        var changed = Saved with
        {
            Feedback = Saved.Feedback with { HaloThicknessPx = 30 },
        };

        draft.Update(changed);

        Assert.True(draft.IsDirty);
        Assert.Equal(SettingsSaveState.Dirty, draft.State);
        Assert.Equal(30, draft.Current.Feedback.HaloThicknessPx);
        Assert.Equal(Saved.Feedback.HaloThicknessPx, draft.Saved.Feedback.HaloThicknessPx);
    }

    [Fact]
    public void ChangingAValueBack_makesTheDraftCleanAgain()
    {
        var draft = new SettingsDraft(Saved);
        draft.Update(Saved with { Feedback = Saved.Feedback with { SpriteTargetHeightPx = 100 } });

        draft.Update(Saved);

        Assert.False(draft.IsDirty);
        Assert.Equal(SettingsSaveState.Saved, draft.State);
    }

    [Fact]
    public void RevertToSaved_discardsEveryEdit()
    {
        var draft = new SettingsDraft(Saved);
        draft.Update(Saved with { App = Saved.App with { AccentColor = "#118AB2" } });

        draft.RevertToSaved();

        Assert.Equal(Saved, draft.Current);
        Assert.False(draft.IsDirty);
        Assert.Equal(SettingsSaveState.Saved, draft.State);
    }

    [Fact]
    public void MarkSaved_promotesTheSnapshot_andRecordsTheTime()
    {
        var draft = new SettingsDraft(Saved);
        var changed = Saved with { App = Saved.App with { AccentColor = "#118AB2" } };
        var savedAt = new DateTime(2026, 11, 15, 20, 58, 0);
        draft.Update(changed);

        draft.MarkSaved(changed, savedAt);

        Assert.False(draft.IsDirty);
        Assert.Equal(changed, draft.Saved);
        Assert.Equal(changed, draft.Current);
        Assert.Equal(savedAt, draft.SavedAt);
        Assert.Equal(SettingsSaveState.Saved, draft.State);
    }

    [Fact]
    public void MarkSaveFailed_keepsTheDraftAndTheReason()
    {
        var draft = new SettingsDraft(Saved);
        var changed = Saved with { Feedback = Saved.Feedback with { HaloSpreadPx = 40 } };
        draft.Update(changed);

        draft.MarkSaving();
        Assert.Equal(SettingsSaveState.Saving, draft.State);
        Assert.False(SettingsBarStatus.CanSave(draft.State));

        draft.MarkSaveFailed("磁盘只读");

        Assert.Equal(SettingsSaveState.SaveFailed, draft.State);
        Assert.Equal("磁盘只读", draft.LastError);
        Assert.True(draft.IsDirty);
        Assert.Equal(changed, draft.Current);
        Assert.Equal(40, draft.Current.Feedback.HaloSpreadPx);
    }

    [Fact]
    public void SyncSaved_keepsADirtyDraft_whenTheTrayChangesTheBaseline()
    {
        var draft = new SettingsDraft(Saved);
        draft.Update(Saved with { Feedback = Saved.Feedback with { HaloThicknessPx = 30 } });
        var paused = Saved with { Capture = Saved.Capture with { Paused = true } };

        draft.SyncSaved(paused);

        Assert.Equal(paused, draft.Saved);
        Assert.Equal(30, draft.Current.Feedback.HaloThicknessPx);
        Assert.False(draft.Current.Capture.Paused);
        Assert.True(draft.IsDirty);
    }

    [Fact]
    public void SyncSaved_movesACleanDraftForward()
    {
        var draft = new SettingsDraft(Saved);
        var paused = Saved with { Capture = Saved.Capture with { Paused = true } };

        draft.SyncSaved(paused);

        Assert.Equal(paused, draft.Current);
        Assert.False(draft.IsDirty);
        Assert.Equal(SettingsSaveState.Saved, draft.State);
    }
}
