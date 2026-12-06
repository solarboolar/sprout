using Sprout.App;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// <c>Sprout.exe --quit</c>: how the installer closes a running Sprout before it updates or
/// removes the program. Every test uses a scope of its own, never the real Sprout's.
/// </summary>
public class QuitRequestTests
{
    [Fact]
    public void Quit_is_understood_on_the_command_line()
    {
        Assert.True(AppOptions.Parse(["--quit"]).Quit);
        Assert.False(AppOptions.Parse([]).Quit);
    }

    [Fact]
    public void With_no_sprout_running_there_is_nothing_to_wait_for()
    {
        Assert.True(SingleInstance.RequestQuit(NewScope(), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void A_running_sprout_is_asked_to_quit_and_waited_for()
    {
        var scope = NewScope();
        using var running = new ManualResetEventSlim();
        using var quitHeard = new ManualResetEventSlim();
        var openRequests = 0;

        // A mutex belongs to a thread, so the "running Sprout" lives on one of its own, and
        // lets go of everything once it is asked to quit.
        var sprout = new Thread(() =>
        {
            using var instance = SingleInstance.TryAcquire(scope);
            instance?.Listen(() => Interlocked.Increment(ref openRequests), quitHeard.Set);
            running.Set();
            quitHeard.Wait(TimeSpan.FromSeconds(30));
        });
        sprout.Start();
        Assert.True(running.Wait(TimeSpan.FromSeconds(5)));

        Assert.True(SingleInstance.RequestQuit(scope, TimeSpan.FromSeconds(10)), "it quit in time");

        Assert.True(quitHeard.IsSet, "the running Sprout heard the request");
        Assert.True(sprout.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, openRequests); // asking to quit is not asking to open the flyout
        Assert.True(SingleInstance.RequestQuit(scope, TimeSpan.FromSeconds(1)), "and nothing is left running");
    }

    [Fact]
    public void A_sprout_that_does_not_leave_is_reported()
    {
        var scope = NewScope();
        using var running = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        var stuck = new Thread(() =>
        {
            using var instance = SingleInstance.TryAcquire(scope);
            running.Set();
            release.Wait(TimeSpan.FromSeconds(30)); // never listens, so it never hears the request
        });
        stuck.Start();
        Assert.True(running.Wait(TimeSpan.FromSeconds(5)));

        try
        {
            Assert.False(SingleInstance.RequestQuit(scope, TimeSpan.FromMilliseconds(200)));
        }
        finally
        {
            release.Set();
            stuck.Join();
        }
    }

    [Fact]
    public void Opening_the_flyout_still_works_beside_the_quit_request()
    {
        var scope = NewScope();
        using var first = SingleInstance.TryAcquire(scope);
        Assert.NotNull(first);

        using var opened = new ManualResetEventSlim();
        using var quit = new ManualResetEventSlim();
        first.Listen(opened.Set, quit.Set);

        SingleInstance.SignalExisting(scope);

        Assert.True(opened.Wait(TimeSpan.FromSeconds(5)));
        Assert.False(quit.IsSet);
    }

    private static string NewScope() => "Test" + Guid.NewGuid().ToString("N");
}
