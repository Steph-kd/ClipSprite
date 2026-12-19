namespace ClipSprite.Core.Halo;

/// <summary>Which window edges a window-scoped halo covers.</summary>
[Flags]
public enum HaloEdgeMask
{
    /// <summary>No edge. Never a valid user choice; it converges to <see cref="All"/>.</summary>
    None = 0,

    /// <summary>The top edge, full window width.</summary>
    Top = 1,

    /// <summary>The bottom edge, full window width.</summary>
    Bottom = 2,

    /// <summary>The left edge, between the top and bottom bands.</summary>
    Left = 4,

    /// <summary>The right edge, between the top and bottom bands.</summary>
    Right = 8,

    /// <summary>All four edges.</summary>
    All = Top | Bottom | Left | Right,
}
