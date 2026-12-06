using System.Xml.Linq;

namespace Sprout.App.Nudges;

/// <summary>What pressing part of a notification asks Sprout to do.</summary>
internal enum ToastAction
{
    /// <summary>The notification itself was clicked: open the flyout.</summary>
    Open,

    /// <summary>"Fix it": open the confirm dialog for the fix on offer. Never runs the fix itself.</summary>
    Fix,

    /// <summary>"Why?": open the flyout with the numbers behind the mood.</summary>
    Why,

    /// <summary>"Not today": nothing more about this problem until midnight.</summary>
    NotToday,
}

internal sealed record ToastButton(string Label, ToastAction Action);

/// <summary>One notification, in plain terms. <see cref="ToastXml"/> turns it into what Windows wants.</summary>
/// <param name="Tag">Identifies it: showing another with the same tag replaces this one.</param>
/// <param name="Lines">Up to two lines under the title.</param>
/// <param name="ImagePath">A picture shown beside the text, or null.</param>
/// <param name="Attribution">Small print under the text, e.g. "Simulated".</param>
/// <param name="ExpiresAfter">Windows removes it from the notification centre after this long.</param>
internal sealed record ToastRequest(
    string Tag,
    string Title,
    IReadOnlyList<string> Lines,
    IReadOnlyList<ToastButton> Buttons,
    string? ImagePath = null,
    string? ImageDescription = null,
    string? Attribution = null,
    TimeSpan? ExpiresAfter = null);

/// <summary>
/// Writes the XML Windows draws a notification from, and reads back which button was
/// pressed. Pure text handling, so it can be tested without showing anything.
/// </summary>
internal static class ToastXml
{
    public static string Build(ToastRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var binding = new XElement("binding", new XAttribute("template", "ToastGeneric"));
        if (!string.IsNullOrEmpty(request.ImagePath))
        {
            binding.Add(new XElement(
                "image",
                new XAttribute("placement", "appLogoOverride"),
                new XAttribute("src", new Uri(request.ImagePath).AbsoluteUri),
                new XAttribute("alt", request.ImageDescription ?? string.Empty)));
        }

        binding.Add(new XElement("text", request.Title));
        foreach (var line in request.Lines.Where(line => !string.IsNullOrWhiteSpace(line)).Take(2))
        {
            binding.Add(new XElement("text", line));
        }

        if (!string.IsNullOrWhiteSpace(request.Attribution))
        {
            binding.Add(new XElement("text", new XAttribute("placement", "attribution"), request.Attribution));
        }

        var toast = new XElement(
            "toast",
            new XAttribute("launch", Arguments(ToastAction.Open, request.Tag)),
            new XElement("visual", binding));

        if (request.Buttons.Count > 0)
        {
            toast.Add(new XElement("actions", request.Buttons.Select(button => new XElement(
                "action",
                new XAttribute("content", button.Label),
                new XAttribute("arguments", Arguments(button.Action, request.Tag)),
                new XAttribute("activationType", "foreground")))));
        }

        // A companion taps you on the shoulder; it doesn't ring a bell.
        toast.Add(new XElement("audio", new XAttribute("silent", "true")));
        return toast.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>What Windows hands back when this part of the notification is pressed.</summary>
    public static string Arguments(ToastAction action, string tag) => $"{action.ToString().ToLowerInvariant()}|{tag}";

    public static bool TryParse(string? arguments, out ToastAction action, out string tag)
    {
        action = default;
        tag = string.Empty;
        if (string.IsNullOrEmpty(arguments))
        {
            return false;
        }

        var bar = arguments.IndexOf('|', StringComparison.Ordinal);
        if (bar <= 0 || !Enum.TryParse(arguments[..bar], ignoreCase: true, out action) || !Enum.IsDefined(action))
        {
            return false;
        }

        tag = arguments[(bar + 1)..];
        return tag.Length > 0;
    }
}

/// <summary>
/// Shows notifications. The real one talks to Windows; tests use a fake. Calls return at
/// once and the work happens in the background, so the UI thread never waits on Windows.
/// </summary>
internal interface IToastSender : IDisposable
{
    /// <summary>A notification or one of its buttons was pressed. May be raised on any thread.</summary>
    event Action<string, ToastAction>? Activated;

    void Show(ToastRequest request);

    /// <summary>Takes one notification off the screen and out of the notification centre.</summary>
    void Remove(string tag);

    void RemoveAll();
}
