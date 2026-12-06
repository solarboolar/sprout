using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.Core.Tests;

/// <summary>A throwaway folder tree for pack tests, deleted afterwards.</summary>
internal sealed class TempFolders : IDisposable
{
    public TempFolders()
    {
        Root = Path.Combine(Path.GetTempPath(), "sprout-pack-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    /// <summary>Creates a sub-folder and returns its path.</summary>
    public string Folder(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Writes a file (making folders as needed) and returns its full path.</summary>
    public static string Put(string folder, string relative, string content = "art")
    {
        var path = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a temp folder left behind is harmless.
        }
    }
}

public class BuiltInArtTests
{
    /// <summary>work/assets/sprites in this checkout.</summary>
    private static string BuiltInFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "assets", "sprites");
            if (File.Exists(Path.Combine(candidate, SpritePack.ManifestFileName)))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Couldn't find work/assets/sprites/pack.json above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void The_built_in_art_is_a_valid_pack()
    {
        Assert.True(SpritePack.TryOpen(BuiltInFolder(), out var pack, out var problem), problem);
        Assert.NotNull(pack);
        Assert.Equal(SpritePackManifest.CurrentFormatVersion, pack.Manifest.FormatVersion);
        Assert.Equal(32, pack.Manifest.SpriteSize);
        Assert.Equal([16, 20, 24, 32], pack.Manifest.TraySizes);
        Assert.Empty(pack.TemplateProblems());
    }

    [Fact]
    public void Every_mood_at_every_stage_has_a_sprite()
    {
        var library = new SpriteLibrary(BuiltInFolder());

        foreach (var stage in Enum.GetValues<GrowthStage>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                var file = library.SpriteFile(stage, mood);
                Assert.True(file is not null, $"No sprite for {stage} / {mood}");
                Assert.True(new FileInfo(file).Length > 0);
            }
        }
    }

    [Fact]
    public void Every_mood_has_tray_icons_at_all_four_sizes_for_both_taskbars()
    {
        var library = new SpriteLibrary(BuiltInFolder());

        foreach (var taskbar in Enum.GetValues<TaskbarTheme>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                Assert.True(library.TrayIconFile(mood, taskbar) is not null, $"No .ico for {mood} / {taskbar}");
                foreach (var size in new[] { 16, 20, 24, 32 })
                {
                    Assert.True(library.TrayFile(mood, size, taskbar) is not null, $"No tray image for {mood} / {size} / {taskbar}");
                }
            }
        }
    }

    [Fact]
    public void Every_streak_unlock_in_the_growth_rules_has_art()
    {
        var library = new SpriteLibrary(BuiltInFolder());

        foreach (var unlock in GrowthRules.Default.Unlocks)
        {
            Assert.True(library.CosmeticFile(unlock.Id) is not null, $"No art for unlock {unlock.Id}");
        }
    }

    [Fact]
    public void Nothing_is_missing_and_nothing_is_wrong()
    {
        var library = new SpriteLibrary(BuiltInFolder());

        Assert.Empty(library.Problems());
        Assert.Empty(library.Missing(GrowthRules.Default.Unlocks.Select(u => u.Id)));
    }

    [Fact]
    public void The_manifest_on_disk_matches_the_default_layout()
    {
        // So a folder with no pack.json, using the built-in file names, just works.
        Assert.True(SpritePack.TryOpen(BuiltInFolder(), out var pack, out _));
        var onDisk = pack!.Manifest;
        var fallback = SpritePackManifest.Default;

        Assert.Equal(fallback.Sprite, onDisk.Sprite);
        Assert.Equal(fallback.Tray, onDisk.Tray);
        Assert.Equal(fallback.TrayIcon, onDisk.TrayIcon);
        Assert.Equal(fallback.Cosmetic, onDisk.Cosmetic);
        Assert.Equal(fallback.TraySizes, onDisk.TraySizes);
        Assert.Equal(fallback.SpriteSize, onDisk.SpriteSize);
    }
}

public class SpritePackTests
{
    [Fact]
    public void A_folder_without_a_manifest_uses_the_built_in_file_names()
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("mine");
        var sprite = TempFolders.Put(folder, "sprout/wilted.png");
        var tray = TempFolders.Put(folder, "tray/dark/drowsy-20.png");
        var icon = TempFolders.Put(folder, "tray/light/scorched.ico");
        var cosmetic = TempFolders.Put(folder, "cosmetics/pot-speckled.png");

        Assert.True(SpritePack.TryOpen(folder, out var pack, out var problem), problem);

        Assert.Equal(sprite, pack!.SpriteFile(GrowthStage.Sprout, Mood.Wilted));
        Assert.Equal(tray, pack.TrayFile(Mood.Drowsy, 20, TaskbarTheme.Dark));
        Assert.Equal(icon, pack.TrayIconFile(Mood.Scorched, TaskbarTheme.Light));
        Assert.Equal(cosmetic, pack.CosmeticFile("pot.speckled"));
        Assert.Null(pack.SpriteFile(GrowthStage.Bloom, Mood.Thriving));
        Assert.Null(pack.TrayFile(Mood.Drowsy, 24, TaskbarTheme.Dark));
    }

    [Fact]
    public void Root_bound_is_spelled_rootbound_in_file_names()
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("mine");
        var sprite = TempFolders.Put(folder, "seed/rootbound.png");

        Assert.True(SpritePack.TryOpen(folder, out var pack, out _));

        Assert.Equal(sprite, pack!.SpriteFile(GrowthStage.Seed, Mood.RootBound));
    }

    [Fact]
    public void A_manifest_can_lay_files_out_its_own_way()
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("flat");
        TempFolders.Put(folder, "pack.json", """
            {
              // comments and trailing commas are fine in a hand-written file
              "formatVersion": 1,
              "name": "Flat pack",
              "author": "Someone",
              "spriteSize": 48,
              "sprite": "{mood}_{stage}.png",
              "tray": "icons/{size}/{taskbar}-{mood}.png",
              "trayIcon": null,
              "traySizes": [16, 32,],
              "cosmetic": "extras/{unlock}.png",
            }
            """);
        var sprite = TempFolders.Put(folder, "thriving_bloom.png");
        var tray = TempFolders.Put(folder, "icons/32/light-wilted.png");
        TempFolders.Put(folder, "tray/light/wilted.ico");

        Assert.True(SpritePack.TryOpen(folder, out var pack, out var problem), problem);

        Assert.Equal("Flat pack", pack!.Manifest.Name);
        Assert.Equal("Someone", pack.Manifest.Author);
        Assert.Equal(48, pack.Manifest.SpriteSize);
        Assert.Equal([16, 32], pack.Manifest.TraySizes);
        Assert.Equal(sprite, pack.SpriteFile(GrowthStage.Bloom, Mood.Thriving));
        Assert.Equal(tray, pack.TrayFile(Mood.Wilted, 32, TaskbarTheme.Light));
        Assert.Null(pack.TrayIconFile(Mood.Wilted, TaskbarTheme.Light)); // "trayIcon": null turns them off
        Assert.Empty(pack.TemplateProblems());
    }

    [Fact]
    public void A_manifest_round_trips_through_json()
    {
        var manifest = new SpritePackManifest
        {
            Name = "Cactus",
            Author = "Me",
            Description = "Spiky",
            SpriteSize = 64,
            Sprite = "{stage}-{mood}.png",
            TrayIcon = null,
            TraySizes = [16, 24],
        };

        var back = SpritePackJson.Deserialize(SpritePackJson.Serialize(manifest));

        Assert.Equal(manifest.Name, back.Name);
        Assert.Equal(manifest.Author, back.Author);
        Assert.Equal(manifest.Description, back.Description);
        Assert.Equal(manifest.SpriteSize, back.SpriteSize);
        Assert.Equal(manifest.Sprite, back.Sprite);
        Assert.Equal(manifest.Tray, back.Tray);
        Assert.Null(back.TrayIcon);
        Assert.Equal(manifest.TraySizes, back.TraySizes);
        Assert.Equal(manifest.Cosmetic, back.Cosmetic);
    }

    [Fact]
    public void Fields_left_out_of_a_manifest_keep_their_defaults()
    {
        var manifest = SpritePackJson.Deserialize("""{ "name": "Tiny" }""");

        Assert.Equal("Tiny", manifest.Name);
        Assert.Equal(SpritePackManifest.CurrentFormatVersion, manifest.FormatVersion);
        Assert.Equal(SpritePackManifest.Default.Sprite, manifest.Sprite);
        Assert.Equal(SpritePackManifest.Default.TraySizes, manifest.TraySizes);
    }

    [Theory]
    [InlineData("../outside/{mood}.png")]
    [InlineData("{stage}/../../{mood}.png")]
    [InlineData("/etc/{mood}.png")]
    [InlineData("C:/Windows/{mood}.png")]
    [InlineData("C:\\Windows\\{mood}.png")]
    [InlineData("\\\\server\\share\\{mood}.png")]
    [InlineData("{stage}/{mood}/{secret}.png")]
    [InlineData("./{stage}/{mood}.png")]
    public void A_template_can_never_point_outside_the_pack_folder(string template)
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("sneaky");
        var json = SpritePackJson.Serialize(SpritePackManifest.Default with { Sprite = template });
        TempFolders.Put(folder, "pack.json", json);
        TempFolders.Put(temp.Root, "outside/thriving.png");
        TempFolders.Put(temp.Root, "thriving.png");

        Assert.True(SpritePack.TryOpen(folder, out var pack, out _));

        foreach (var stage in Enum.GetValues<GrowthStage>())
        {
            Assert.Null(pack!.SpriteFile(stage, Mood.Thriving));
        }

        Assert.Contains(pack!.TemplateProblems(), p => p.Contains("\"sprite\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("../../secrets")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("")]
    [InlineData("pot speckled")]
    public void Odd_unlock_ids_never_become_paths(string unlockId)
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("mine");
        TempFolders.Put(folder, "cosmetics/pot-speckled.png");

        Assert.True(SpritePack.TryOpen(folder, out var pack, out _));

        Assert.Null(pack!.CosmeticFile(unlockId));
    }

    [Fact]
    public void Broken_json_is_reported_in_plain_words_and_does_not_throw()
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("broken");
        TempFolders.Put(folder, "pack.json", "{ \"name\": ");

        Assert.False(SpritePack.TryOpen(folder, out var pack, out var problem));

        Assert.Null(pack);
        Assert.Contains("pack.json", problem);
        Assert.Contains("not valid JSON", problem);
    }

    [Fact]
    public void A_newer_format_version_is_refused_with_a_reason()
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("future");
        TempFolders.Put(folder, "pack.json", """{ "formatVersion": 2 }""");

        Assert.False(SpritePack.TryOpen(folder, out _, out var problem));

        Assert.Contains("formatVersion 2", problem);
    }

    [Fact]
    public void A_folder_that_does_not_exist_is_reported()
    {
        using var temp = new TempFolders();

        Assert.False(SpritePack.TryOpen(Path.Combine(temp.Root, "nope"), out _, out var problem));

        Assert.Contains("doesn't exist", problem);
    }

    [Fact]
    public void A_pack_lists_what_it_still_needs()
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("started");
        TempFolders.Put(folder, "seed/thriving.png");
        TempFolders.Put(folder, "cosmetics/leaf-mint.png");

        Assert.True(SpritePack.TryOpen(folder, out var pack, out _));
        var expected = pack!.ExpectedFiles(["leaf.mint", "flower.daisy"]);
        var missing = pack.MissingFiles(["leaf.mint", "flower.daisy"]);

        // 20 sprites + 2 taskbars x 5 moods x (1 .ico + 4 sizes) + 2 cosmetics
        Assert.Equal(20 + 50 + 2, expected.Count);
        Assert.Equal(expected.Count - 2, missing.Count);
        Assert.DoesNotContain("seed/thriving.png", missing);
        Assert.DoesNotContain("cosmetics/leaf-mint.png", missing);
        Assert.Contains("seed/wilted.png", missing);
        Assert.Contains("tray/dark/rootbound-24.png", missing);
        Assert.Contains("cosmetics/flower-daisy.png", missing);
    }
}

public class SpriteLibraryTests
{
    /// <summary>A stand-in for the built-in art: every sprite and tray file, default layout.</summary>
    private static string FullPack(TempFolders temp, string name = "builtin")
    {
        var folder = temp.Folder(name);
        Assert.True(SpritePack.TryOpen(folder, out var pack, out _));
        foreach (var relative in pack!.ExpectedFiles(GrowthRules.Default.Unlocks.Select(u => u.Id)))
        {
            TempFolders.Put(folder, relative, "built-in");
        }

        return folder;
    }

    [Fact]
    public void One_dropped_in_file_replaces_just_that_sprite()
    {
        using var temp = new TempFolders();
        var builtIn = FullPack(temp);
        var mine = temp.Folder("mine");
        var library = new SpriteLibrary(mine, builtIn);

        var before = library.SpriteFile(GrowthStage.Sapling, Mood.Thriving);
        var replacement = TempFolders.Put(mine, "sapling/thriving.png", "my drawing");

        Assert.StartsWith(builtIn, before);
        Assert.Equal(replacement, library.SpriteFile(GrowthStage.Sapling, Mood.Thriving));
        Assert.StartsWith(builtIn, library.SpriteFile(GrowthStage.Sapling, Mood.Wilted));
        Assert.StartsWith(builtIn, library.TrayIconFile(Mood.Thriving, TaskbarTheme.Dark));
    }

    [Fact]
    public void Art_can_be_swapped_and_swapped_back_while_running()
    {
        using var temp = new TempFolders();
        var builtIn = FullPack(temp);
        var mine = temp.Folder("mine");
        var library = new SpriteLibrary(mine, builtIn);

        var mineFile = TempFolders.Put(mine, "tray/light/wilted-16.png");
        Assert.Equal(mineFile, library.TrayFile(Mood.Wilted, 16, TaskbarTheme.Light));

        File.Delete(mineFile);
        Assert.StartsWith(builtIn, library.TrayFile(Mood.Wilted, 16, TaskbarTheme.Light));
    }

    [Fact]
    public void A_user_folder_that_does_not_exist_is_fine()
    {
        using var temp = new TempFolders();
        var builtIn = FullPack(temp);
        var library = new SpriteLibrary(Path.Combine(temp.Root, "not-there"), builtIn);

        Assert.Empty(library.Problems());
        Assert.Single(library.Packs());
        Assert.NotNull(library.SpriteFile(GrowthStage.Seed, Mood.Thriving));
        Assert.Empty(library.Missing());
    }

    [Fact]
    public void A_broken_user_pack_is_skipped_and_explained_and_the_built_in_art_still_shows()
    {
        using var temp = new TempFolders();
        var builtIn = FullPack(temp);
        var mine = temp.Folder("mine");
        TempFolders.Put(mine, "pack.json", "this is not json");
        TempFolders.Put(mine, "seed/thriving.png");
        var library = new SpriteLibrary(mine, builtIn);

        Assert.StartsWith(builtIn, library.SpriteFile(GrowthStage.Seed, Mood.Thriving));
        var problem = Assert.Single(library.Problems());
        Assert.Contains("not valid JSON", problem);
    }

    [Fact]
    public void A_whole_custom_pack_with_its_own_layout_takes_over()
    {
        using var temp = new TempFolders();
        var builtIn = FullPack(temp);
        var mine = temp.Folder("mine");
        TempFolders.Put(mine, "pack.json", """{ "name": "Cactus", "sprite": "{mood}/{stage}.png" }""");
        var sprite = TempFolders.Put(mine, "drowsy/bloom.png");
        var library = new SpriteLibrary(mine, builtIn);

        Assert.Equal(sprite, library.SpriteFile(GrowthStage.Bloom, Mood.Drowsy));
        Assert.Equal(["Cactus", "Unnamed pack"], library.Packs().Select(p => p.Manifest.Name));
    }

    [Fact]
    public void With_no_art_anywhere_lookups_return_null_and_say_what_is_missing()
    {
        using var temp = new TempFolders();
        var library = new SpriteLibrary(temp.Folder("empty"));

        Assert.Null(library.SpriteFile(GrowthStage.Seed, Mood.Thriving));
        Assert.Null(library.BestTrayFile(Mood.Thriving, 16, TaskbarTheme.Dark));
        var missing = library.Missing(["pot.striped"]);
        Assert.Equal(20 + 50 + 1, missing.Count);
        Assert.Contains("sprite: seed / thriving", missing);
        Assert.Contains("tray: rootbound / 24 px / dark", missing);
        Assert.Contains("tray icon: wilted / light", missing);
        Assert.Contains("cosmetic: pot.striped", missing);
    }

    [Theory]
    [InlineData(16, "thriving-16.png")]
    [InlineData(20, "thriving-20.png")]
    [InlineData(18, "thriving-20.png")]
    [InlineData(28, "thriving-32.png")]
    [InlineData(32, "thriving-32.png")]
    [InlineData(48, "thriving-32.png")]
    [InlineData(1, "thriving-16.png")]
    public void The_best_tray_image_is_the_smallest_one_big_enough(int wanted, string expectedFileName)
    {
        using var temp = new TempFolders();
        var library = new SpriteLibrary(FullPack(temp));

        var file = library.BestTrayFile(Mood.Thriving, wanted, TaskbarTheme.Dark);

        Assert.Equal(expectedFileName, Path.GetFileName(file));
    }

    [Fact]
    public void The_best_tray_image_skips_sizes_that_have_no_file()
    {
        using var temp = new TempFolders();
        var folder = temp.Folder("partial");
        TempFolders.Put(folder, "tray/dark/wilted-16.png");
        TempFolders.Put(folder, "tray/dark/wilted-32.png");
        var library = new SpriteLibrary(folder);

        Assert.Equal("wilted-32.png", Path.GetFileName(library.BestTrayFile(Mood.Wilted, 20, TaskbarTheme.Dark)));
        Assert.Equal("wilted-16.png", Path.GetFileName(library.BestTrayFile(Mood.Wilted, 12, TaskbarTheme.Dark)));
    }

    [Fact]
    public void The_fingerprint_is_stable_while_nothing_changes()
    {
        using var temp = new TempFolders();
        var library = new SpriteLibrary(temp.Folder("mine"), FullPack(temp));

        Assert.Equal(library.Fingerprint(), library.Fingerprint());
    }

    [Fact]
    public void The_fingerprint_changes_when_a_file_is_added_replaced_or_removed()
    {
        using var temp = new TempFolders();
        var mine = temp.Folder("mine");
        var library = new SpriteLibrary(mine, FullPack(temp));
        var seen = new HashSet<string> { library.Fingerprint() };

        var file = TempFolders.Put(mine, "seed/thriving.png", "first");
        Assert.True(seen.Add(library.Fingerprint()), "adding a file should change it");

        File.WriteAllText(file, "second, longer");
        Assert.True(seen.Add(library.Fingerprint()), "replacing a file with a different size should change it");

        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(5));
        Assert.True(seen.Add(library.Fingerprint()), "a newer modified time should change it");

        TempFolders.Put(mine, "pack.json", """{ "name": "Mine" }""");
        Assert.True(seen.Add(library.Fingerprint()), "adding a manifest should change it");

        File.Delete(file);
        Assert.True(seen.Add(library.Fingerprint()), "removing a file should change it");
    }

    [Fact]
    public void The_fingerprint_changes_when_the_user_folder_appears()
    {
        using var temp = new TempFolders();
        var mine = Path.Combine(temp.Root, "later");
        var library = new SpriteLibrary(mine, FullPack(temp));
        var before = library.Fingerprint();

        Directory.CreateDirectory(mine);

        Assert.NotEqual(before, library.Fingerprint());
    }

    [Fact]
    public void The_user_folder_is_inside_sprouts_own_data_folder()
    {
        Assert.Equal(Path.Combine(SproutPaths.DataDirectory, "sprites"), SpriteLibrary.UserFolder);
    }
}
