using System.IO;
using System.Text.Json;
using Sprout.Core;
using Sprout.Core.Growth;

namespace Sprout.App.Plant;

/// <summary>Where the plant's growth is kept between runs.</summary>
internal interface IPlantStore
{
    /// <summary>The saved plant, or a new one born now when there is none yet.</summary>
    PlantState Load(string name, DateTimeOffset now);

    void Save(PlantState plant);
}

/// <summary>Simulate mode: growth is made up, so nothing is read or written.</summary>
internal sealed class MemoryPlantStore : IPlantStore
{
    public PlantState Load(string name, DateTimeOffset now) => PlantState.New(name, now);

    public void Save(PlantState plant)
    {
    }
}

/// <summary>
/// The plant as a small JSON file in Sprout's data folder. A file that can't be read is set
/// aside, never deleted, and a new plant starts: the app must always come up.
/// </summary>
internal sealed class FilePlantStore(string? path = null) : IPlantStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _path = path ?? SproutPaths.PlantFile;

    public PlantState Load(string name, DateTimeOffset now)
    {
        try
        {
            if (File.Exists(_path))
            {
                var plant = JsonSerializer.Deserialize<PlantState>(File.ReadAllText(_path), Options);
                if (plant is not null && plant.Unlocks is not null)
                {
                    return plant;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AppLog.Write("The plant file could not be read; starting a new plant and keeping the old file", e);
            SetAside();
        }

        // Save a new plant straight away, so its birthday is kept even if this run ends
        // before it has grown at all.
        var born = PlantState.New(name, now);
        Save(born);
        return born;
    }

    public void Save(PlantState plant)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // Write beside the real file and swap, so a crash mid-write can't leave half a plant.
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(plant, Options));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("The plant file could not be saved", e);
        }
    }

    private void SetAside()
    {
        try
        {
            File.Move(_path, _path + ".unreadable", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Leave it where it is. The next save will replace it.
        }
    }
}
