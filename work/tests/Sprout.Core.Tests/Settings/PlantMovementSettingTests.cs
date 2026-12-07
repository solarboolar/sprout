using Sprout.Core.Settings;

namespace Sprout.Core.Tests.Settings;

/// <summary>The setting for how much the plant moves: its default, its place in the file, and noticing a change.</summary>
public class PlantMovementSettingTests
{
    [Fact]
    public void A_fresh_install_moves_gently()
    {
        Assert.Equal(PlantMovement.Gentle, new SproutSettings().PlantMovement);
    }

    [Fact]
    public void A_settings_file_from_before_the_choice_existed_moves_gently()
    {
        var settings = SettingsJson.Deserialize("""{ "schemaVersion": 1, "plantName": "Fern" }""");

        Assert.Equal("Fern", settings.PlantName);
        Assert.Equal(PlantMovement.Gentle, settings.PlantMovement);
    }

    [Theory]
    [InlineData(PlantMovement.Off, "off")]
    [InlineData(PlantMovement.Gentle, "gentle")]
    [InlineData(PlantMovement.Lively, "lively")]
    public void The_choice_survives_a_round_trip(PlantMovement movement, string written)
    {
        var json = SettingsJson.Serialize(new SproutSettings { PlantMovement = movement });

        Assert.Contains($"\"plantMovement\": \"{written}\"", json);
        Assert.Equal(movement, SettingsJson.Deserialize(json).PlantMovement);
    }

    [Fact]
    public void Changing_it_is_told_apart_from_every_other_change()
    {
        var before = new SproutSettings();

        Assert.Equal(SettingsChange.PlantMovement, SettingsChanges.Between(before, before with { PlantMovement = PlantMovement.Off }));
        Assert.Equal(SettingsChange.None, SettingsChanges.Between(before, before with { PlantMovement = PlantMovement.Gentle }));
        Assert.Equal(
            SettingsChange.PlantMovement | SettingsChange.Appearance,
            SettingsChanges.Between(before, before with { PlantMovement = PlantMovement.Lively, Appearance = Appearance.Dark }));
    }
}
