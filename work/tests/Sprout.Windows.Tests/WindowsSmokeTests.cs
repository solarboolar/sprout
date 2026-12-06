namespace Sprout.Windows.Tests;

// Windows-only tests for Sprout.Windows. Cloud threads can build but not run these;
// run them on a real Windows PC.
public class WindowsSmokeTests
{
    [Fact]
    public void Runs_on_windows()
    {
        Assert.True(OperatingSystem.IsWindows());
    }
}
