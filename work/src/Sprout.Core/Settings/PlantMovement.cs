namespace Sprout.Core.Settings;

/// <summary>
/// How much the plant moves while it is on screen: its idle sway and breathing, and the
/// wiggle when it is patted. Nothing else depends on it.
/// </summary>
public enum PlantMovement
{
    /// <summary>The plant stays still.</summary>
    Off,

    /// <summary>A small, slow sway. The default.</summary>
    Gentle,

    /// <summary>A wider, quicker sway, for those who like to see it move.</summary>
    Lively,
}
