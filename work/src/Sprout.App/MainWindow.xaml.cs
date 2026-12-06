using System.Windows;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var clock = new FakeClock(DateTimeOffset.Now);
        var snapshot = new FakeSensors(clock).ToSnapshotSource().Capture();
        var result = new PlaceholderMoodEngine().Update(snapshot);
        Status.Text = $"Projects are wired up. Current (simulated) mood: {result.Mood}. The tray app comes later.";
    }
}
