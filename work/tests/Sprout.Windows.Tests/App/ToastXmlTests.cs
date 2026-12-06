using System.Xml.Linq;
using Sprout.App.Nudges;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Sprout.Windows.Tests.App;

/// <summary>The text Windows draws a notification from, and what comes back when a button is pressed.</summary>
public class ToastXmlTests
{
    private static readonly ToastButton[] ThreeButtons =
    [
        new("Fix it", ToastAction.Fix),
        new("Why?", ToastAction.Why),
        new("Not today", ToastAction.NotToday),
    ];

    [Fact]
    public void A_nudge_has_a_title_its_lines_and_its_buttons()
    {
        var toast = Parse(new ToastRequest("nudge-wilted", "Sprout is wilting", ["Memory is nearly full.", "Fix it asks you first."], ThreeButtons));

        var texts = toast.Descendants("text").Select(text => text.Value).ToArray();
        Assert.Equal(["Sprout is wilting", "Memory is nearly full.", "Fix it asks you first."], texts);
        Assert.Equal("ToastGeneric", toast.Descendants("binding").Single().Attribute("template")!.Value);

        var actions = toast.Descendants("action").ToArray();
        Assert.Equal(["Fix it", "Why?", "Not today"], actions.Select(a => a.Attribute("content")!.Value));
        Assert.Equal(
            ["fix|nudge-wilted", "why|nudge-wilted", "nottoday|nudge-wilted"],
            actions.Select(a => a.Attribute("arguments")!.Value));
    }

    [Fact]
    public void Every_button_comes_back_to_the_running_sprout()
    {
        var toast = Parse(new ToastRequest("nudge-wilted", "Title", ["Line"], ThreeButtons));

        // "foreground" hands the press to this process. Nothing is started, and nothing runs in the background.
        Assert.All(toast.Descendants("action"), action => Assert.Equal("foreground", action.Attribute("activationType")!.Value));
    }

    [Fact]
    public void Clicking_the_notification_itself_only_opens_sprout()
    {
        var toast = Parse(new ToastRequest("nudge-scorched", "Title", ["Line"], ThreeButtons));

        Assert.Equal("open|nudge-scorched", toast.Attribute("launch")!.Value);
    }

    [Fact]
    public void It_makes_no_sound()
    {
        var toast = Parse(new ToastRequest("recap", "Title", ["Line"], []));

        Assert.Equal("true", toast.Element("audio")!.Attribute("silent")!.Value);
    }

    [Fact]
    public void Without_buttons_there_is_no_button_row()
    {
        var toast = Parse(new ToastRequest("recap", "Sprout's day", ["Thriving the whole time."], []));

        Assert.Empty(toast.Descendants("actions"));
    }

    [Fact]
    public void Only_two_lines_fit_under_the_title_and_blank_ones_are_skipped()
    {
        var toast = Parse(new ToastRequest("t", "Title", ["one", " ", "two", "three"], []));

        Assert.Equal(["Title", "one", "two"], toast.Descendants("text").Select(text => text.Value));
    }

    [Fact]
    public void Names_with_awkward_characters_cannot_break_the_notification()
    {
        var toast = Parse(new ToastRequest("t", "Tom & \"Jerry\" <Editor>", ["5 > 3 & 2 < 4"], [new("Fix <it>", ToastAction.Fix)]));

        Assert.Equal("Tom & \"Jerry\" <Editor>", toast.Descendants("text").First().Value);
        Assert.Equal("5 > 3 & 2 < 4", toast.Descendants("text").Last().Value);
        Assert.Equal("Fix <it>", toast.Descendants("action").Single().Attribute("content")!.Value);
    }

    [Fact]
    public void The_picture_goes_beside_the_text_with_a_description()
    {
        var path = Path.Combine(Path.GetTempPath(), "Sprout tests", "sprout-wilted.png");

        var toast = Parse(new ToastRequest("t", "Title", ["Line"], [], path, "Sprout, wilted"));

        var image = toast.Descendants("image").Single();
        Assert.Equal("appLogoOverride", image.Attribute("placement")!.Value);
        Assert.Equal("Sprout, wilted", image.Attribute("alt")!.Value);
        Assert.Equal(path, new Uri(image.Attribute("src")!.Value).LocalPath);
    }

    [Fact]
    public void Small_print_is_marked_as_such()
    {
        var toast = Parse(new ToastRequest("t", "Title", ["Line"], [], Attribution: "Simulated: these readings are made up"));

        var small = toast.Descendants("text").Single(text => text.Attribute("placement") is not null);
        Assert.Equal("attribution", small.Attribute("placement")!.Value);
        Assert.Equal("Simulated: these readings are made up", small.Value);
    }

    [Fact]
    public void What_a_button_sends_can_be_read_back()
    {
        foreach (var action in Enum.GetValues<ToastAction>())
        {
            Assert.True(ToastXml.TryParse(ToastXml.Arguments(action, "nudge-root-bound"), out var parsed, out var tag));

            Assert.Equal(action, parsed);
            Assert.Equal("nudge-root-bound", tag);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fix")]
    [InlineData("fix|")]
    [InlineData("|nudge-wilted")]
    [InlineData("delete-everything|nudge-wilted")]
    [InlineData("7|nudge-wilted")]
    public void Anything_else_is_ignored(string? arguments)
    {
        Assert.False(ToastXml.TryParse(arguments, out _, out _));
    }

    [Fact]
    public void Windows_accepts_what_is_built()
    {
        var request = new ToastRequest(
            "nudge-wilted",
            "Tom & \"Jerry\" is wilting",
            ["Memory is nearly full. <BigBrowser> is using the most.", "Fix it asks you first."],
            ThreeButtons,
            Path.Combine(Path.GetTempPath(), "Sprout tests", "sprout-wilted.png"),
            "Sprout, wilted",
            "Simulated: these readings are made up",
            TimeSpan.FromHours(8));

        // Windows' own XML reader and notification type: nothing is shown, only checked.
        var xml = new XmlDocument();
        xml.LoadXml(ToastXml.Build(request));
        var toast = new ToastNotification(xml) { Tag = request.Tag, Group = "sprout" };

        Assert.Equal("nudge-wilted", toast.Tag);
        Assert.Equal(3, xml.GetElementsByTagName("action").Count);
    }

    private static XElement Parse(ToastRequest request) => XElement.Parse(ToastXml.Build(request));
}
