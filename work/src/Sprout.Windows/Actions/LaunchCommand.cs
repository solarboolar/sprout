namespace Sprout.Windows.Actions;

/// <summary>Takes a Windows command line apart so an app can be started again the same way.</summary>
internal static class LaunchCommand
{
    /// <summary>
    /// Everything after the program name, exactly as it was written (quotes and spacing
    /// kept), ready to hand to the same program again.
    /// </summary>
    /// <remarks>
    /// Windows' rule for the program name is simpler than for the arguments: if the line
    /// starts with a quote, the name runs to the next quote; otherwise to the first space.
    /// Backslashes are not escapes there.
    /// </remarks>
    public static string ArgumentsOf(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);

        var text = commandLine.AsSpan().TrimStart();
        if (text.IsEmpty)
        {
            return string.Empty;
        }

        int end;
        if (text[0] == '"')
        {
            var close = text[1..].IndexOf('"');
            end = close < 0 ? text.Length : close + 2;
        }
        else
        {
            var space = text.IndexOfAny(' ', '\t');
            end = space < 0 ? text.Length : space;
        }

        return text[end..].Trim().ToString();
    }
}
