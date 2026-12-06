namespace Sprout.App;

/// <summary>What kind of build this is.</summary>
internal static class BuildInfo
{
    /// <summary>
    /// True for a build made while developing (Debug). Such a build shows the developer
    /// card in Settings, and keeps its hands off a startup entry that points at the
    /// installed Sprout.
    /// </summary>
    public static bool IsDevBuild =>
#if DEBUG
        true;
#else
        false;
#endif
}
