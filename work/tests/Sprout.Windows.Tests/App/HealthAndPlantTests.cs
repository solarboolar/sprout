using System.IO;
using Sprout.App.Health;
using Sprout.App.Plant;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.Windows.Tests.App;

/// <summary>The sampling loop and where the plant is kept.</summary>
public class HealthAndPlantTests
{
    [Fact]
    public void The_monitor_reports_readings_and_saves_the_plant_when_it_stops()
    {
        var store = new RecordingPlantStore();
        using var arrived = new ManualResetEventSlim();
        HealthUpdate? seen = null;

        var monitor = new HealthMonitor(() => new SimulatedSampler(Mood.Thriving), store, "Fern")
        {
            StageOverride = GrowthStage.Bloom,
        };
        monitor.Updated += update =>
        {
            seen = update;
            arrived.Set();
        };

        monitor.Start();
        Assert.True(arrived.Wait(TimeSpan.FromSeconds(10)), "a reading arrived");
        monitor.Dispose();

        Assert.Equal(Mood.Thriving, seen!.Result.Mood);
        Assert.Equal(GrowthStage.Bloom, seen.Stage);
        Assert.Equal("Fern", seen.Plant.Name);
        Assert.NotNull(monitor.Latest);

        // A healthy moment earned a little growth, and stopping wrote it down.
        Assert.NotNull(store.Saved);
        Assert.True(store.Saved.GrowthPoints > 0);
    }

    [Fact]
    public void Asking_for_a_reading_now_does_not_wait_for_the_timer()
    {
        using var readings = new CountdownEvent(3);
        using var monitor = new HealthMonitor(() => new SimulatedSampler(Mood.Thriving), new MemoryPlantStore(), "Fern");
        monitor.Updated += _ =>
        {
            if (!readings.IsSet)
            {
                readings.Signal();
            }

            monitor.SampleNow();
        };

        monitor.Start();

        // On the timer alone three readings would take 20 seconds.
        Assert.True(readings.Wait(TimeSpan.FromSeconds(8)));
    }

    [Fact]
    public void The_live_sampler_reads_this_pc_with_the_real_mood_engine()
    {
        using var sampler = new LiveSampler(new SproutSettings());

        var (snapshot, result) = sampler.Sample(TimeSpan.FromSeconds(1));

        Assert.True(snapshot.Memory.TotalPhysicalBytes > 0);
        Assert.True(snapshot.SystemDisk.TotalBytes > 0);
        Assert.Equal(4, result.Vitals.Count);
        Assert.All(result.Vitals, vital => Assert.False(string.IsNullOrWhiteSpace(vital.Reason)));
    }

    [Fact]
    public void A_plant_survives_a_restart()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "plant.json");
        var born = new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(1));
        var plant = new PlantState("Fern", born, 12.5, 4, new DateOnly(2026, 3, 5), ["pot.speckled"]);

        new FilePlantStore(path).Save(plant);
        var loaded = new FilePlantStore(path).Load("Other name", born.AddDays(30));

        Assert.Equal("Fern", loaded.Name);
        Assert.Equal(born, loaded.BornAt);
        Assert.Equal(12.5, loaded.GrowthPoints);
        Assert.Equal(4, loaded.CareStreakDays);
        Assert.Equal(new DateOnly(2026, 3, 5), loaded.LastCareDay);
        Assert.Equal(["pot.speckled"], loaded.Unlocks);
    }

    [Fact]
    public void With_no_file_a_new_plant_is_born_now()
    {
        using var folder = new TempFolder();
        var now = new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

        var path = Path.Combine(folder.Path, "missing", "plant.json");

        var plant = new FilePlantStore(path).Load("Fern", now);

        Assert.Equal(now, plant.BornAt);
        Assert.Equal("Fern", plant.Name);
        Assert.Equal(0, plant.GrowthPoints);

        // Its birthday is written down at once, so the next run finds the same plant.
        Assert.Equal(now, new FilePlantStore(path).Load("Someone else", now.AddDays(3)).BornAt);
    }

    [Fact]
    public void A_broken_plant_file_is_set_aside_not_deleted()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "plant.json");
        File.WriteAllText(path, "{ this is not json");

        var plant = new FilePlantStore(path).Load("Fern", DateTimeOffset.Now);

        Assert.Equal("Fern", plant.Name);
        Assert.Equal("{ this is not json", File.ReadAllText(path + ".unreadable"));

        // The new plant took the file's place, so the app keeps working from here on.
        Assert.Equal(plant.BornAt, new FilePlantStore(path).Load("Other", DateTimeOffset.Now.AddDays(1)).BornAt);
    }

    private sealed class RecordingPlantStore : IPlantStore
    {
        public PlantState? Saved { get; private set; }

        public PlantState Load(string name, DateTimeOffset now) => PlantState.New(name, now);

        public void Save(PlantState plant) => Saved = plant;
    }

    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sprout-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp folder is not worth failing a test for.
            }
        }
    }
}
