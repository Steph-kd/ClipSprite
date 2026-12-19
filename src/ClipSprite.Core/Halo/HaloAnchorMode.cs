namespace ClipSprite.Core.Halo;

/// <summary>Where the halo is anchored when feedback is shown.</summary>
public enum HaloAnchorMode
{
    /// <summary>Around the selected text, the original behaviour.</summary>
    Selection = 0,

    /// <summary>Along the foreground window's edge.</summary>
    Window = 1,
}
