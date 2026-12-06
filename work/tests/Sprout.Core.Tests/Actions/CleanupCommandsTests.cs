using Sprout.Core.Actions;

namespace Sprout.Core.Tests.Actions;

public class CleanupCommandsTests
{
    [Fact]
    public void Every_known_command_is_complete_and_unique()
    {
        Assert.NotEmpty(CleanupCommands.Known);
        Assert.All(CleanupCommands.Known, known =>
        {
            Assert.False(string.IsNullOrWhiteSpace(known.Name));
            Assert.False(string.IsNullOrWhiteSpace(known.Command));
            Assert.False(string.IsNullOrWhiteSpace(known.Clears));
        });
        Assert.Equal(CleanupCommands.Known.Count, CleanupCommands.Known.Select(k => k.Name).Distinct().Count());
        Assert.Equal(CleanupCommands.Known.Count, CleanupCommands.Known.Select(k => k.Command).Distinct().Count());
    }

    [Fact]
    public void Known_commands_only_ask_tools_to_clear_their_own_caches()
    {
        // Sprout never deletes folders itself, and nothing here may chain a second command.
        string[] forbidden = ["&", "|", ">", "<", ";", "^", "%", "del ", "rmdir", "rd ", "rm ", "remove-item", "format"];

        Assert.All(CleanupCommands.Known, known =>
            Assert.All(forbidden, part => Assert.DoesNotContain(part, known.Command, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void The_plans_example_commands_are_known()
    {
        Assert.True(CleanupCommands.IsKnown("npm cache clean --force"));
        Assert.True(CleanupCommands.IsKnown("dotnet nuget locals all --clear"));
        Assert.True(CleanupCommands.IsKnown("pip cache purge"));
    }

    [Theory]
    [InlineData("NPM cache clean --FORCE")]
    [InlineData("  npm   cache clean  --force ")]
    public void Case_and_extra_spaces_do_not_matter(string command)
    {
        Assert.True(CleanupCommands.IsKnown(command));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("npm cache clean")]
    [InlineData("npm cache clean --force --prefix C:\\")]
    [InlineData("npm cache clean --force & del /s /q C:\\Users")]
    [InlineData("npm cache clean --force\ndel /s /q C:\\Users")]
    [InlineData("npm cache\tclean --force")]
    [InlineData("rmdir /s /q C:\\Users")]
    public void Anything_else_is_not_known(string? command)
    {
        Assert.False(CleanupCommands.IsKnown(command));
    }

    [Fact]
    public void A_custom_allowed_list_replaces_the_known_one()
    {
        string[] allowed = ["echo hello"];

        Assert.True(CleanupCommands.IsAllowed("echo  HELLO", allowed));
        Assert.False(CleanupCommands.IsAllowed("npm cache clean --force", allowed));
        Assert.False(CleanupCommands.IsAllowed("echo hello", []));
    }

    [Fact]
    public void A_known_command_turns_into_a_fix_offer()
    {
        var known = CleanupCommands.Known[0];

        var fix = known.ToFix(estimatedBytes: 1234);

        Assert.Equal(known.Name, fix.Name);
        Assert.Equal(known.Command, fix.Command);
        Assert.Equal(1234, fix.EstimatedBytes);
        Assert.Equal(FixRisk.Destructive, fix.Risk);
    }
}
