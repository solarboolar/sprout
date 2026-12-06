using Sprout.Core.Moods;
using Sprout.Core.Sharing;
using Sprout.Core.Simulation;
using Sprout.Mcp;

namespace Sprout.Core.Tests.Mcp;

public sealed class StatusReaderTests : IDisposable
{
    private readonly SampleStatusFiles _files = new();
    private readonly FakeClock _clock = new(SampleStatusFiles.WrittenAt + TimeSpan.FromSeconds(20));

    public void Dispose() => _files.Dispose();

    private StatusReader Reader() => new(_files.StatusFile, _clock);

    [Fact]
    public void Reads_a_fresh_status_file()
    {
        _files.Write(SampleStatusFiles.Wilted);

        var result = Reader().Read();

        Assert.True(result.IsAvailable);
        Assert.Equal(StatusProblem.None, result.Problem);
        Assert.Equal(string.Empty, result.Message);
        Assert.Equal(TimeSpan.FromSeconds(20), result.Age);
        Assert.Equal(Mood.Wilted, result.Document.Mood);
        Assert.Equal("Pixel Studio", result.Document.Culprit?.Name);
        Assert.Equal(5, result.Document.TopApps.Count);
    }

    [Fact]
    public void Samples_are_in_the_format_the_app_writes()
    {
        // If the contract's JSON format changes, the samples must follow.
        foreach (var sample in new[] { SampleStatusFiles.Wilted, SampleStatusFiles.Thriving })
        {
            var document = StatusJson.Deserialize(sample)!;
            var again = StatusJson.Deserialize(StatusJson.Serialize(document))!;

            Assert.Equal(StatusJson.CurrentSchemaVersion, document.SchemaVersion);
            Assert.Equal(SampleStatusFiles.WrittenAt, document.UpdatedAt);
            Assert.Equal(document.Mood, again.Mood);
            Assert.Equal(document.Culprit, again.Culprit);
            Assert.Equal(document.Vitals, again.Vitals);
            Assert.Equal(document.TopApps, again.TopApps);
            Assert.Equal(document.Last24Hours, again.Last24Hours);
        }
    }

    [Fact]
    public void Missing_file_is_explained_politely()
    {
        var result = Reader().Read();

        Assert.False(result.IsAvailable);
        Assert.Equal(StatusProblem.Missing, result.Problem);
        Assert.StartsWith("Sprout isn't running or sharing is off.", result.Message);
        Assert.Contains("turn on local sharing", result.Message);
    }

    [Fact]
    public void Missing_folder_is_the_same_as_a_missing_file()
    {
        var reader = new StatusReader(Path.Combine(_files.StatusFile, "nowhere", "status.json"), _clock);

        Assert.Equal(StatusProblem.Missing, reader.Read().Problem);
    }

    [Fact]
    public void A_folder_where_the_file_should_be_counts_as_missing()
    {
        Directory.CreateDirectory(_files.StatusFile);

        var result = Reader().Read();

        Assert.False(result.IsAvailable);
        Assert.StartsWith(StatusReader.NotRunningMessage, result.Message);
    }

    [Fact]
    public void Stale_file_is_explained_politely_and_says_how_old_it_is()
    {
        _files.Write(SampleStatusFiles.Wilted);
        _clock.Advance(TimeSpan.FromMinutes(42));

        var result = Reader().Read();

        Assert.False(result.IsAvailable);
        Assert.Equal(StatusProblem.Stale, result.Problem);
        Assert.StartsWith("Sprout isn't running or sharing is off.", result.Message);
        Assert.Contains("42 minutes ago", result.Message);
        Assert.Contains("2026-03-14 10:15", result.Message);
    }

    [Fact]
    public void Status_goes_stale_just_after_the_limit_not_at_it()
    {
        _files.Write(SampleStatusFiles.Wilted);

        _clock.Set(SampleStatusFiles.WrittenAt + StatusReader.DefaultStaleAfter);
        Assert.True(Reader().Read().IsAvailable);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(StatusProblem.Stale, Reader().Read().Problem);
    }

    [Fact]
    public void Stale_limit_can_be_changed()
    {
        _files.Write(SampleStatusFiles.Wilted);
        var strict = new StatusReader(_files.StatusFile, _clock, staleAfter: TimeSpan.FromSeconds(10));

        Assert.Equal(StatusProblem.Stale, strict.Read().Problem);
    }

    [Fact]
    public void A_status_from_the_future_is_fresh_not_stale()
    {
        // The PC clock was adjusted backwards after the file was written.
        _files.Write(SampleStatusFiles.Wilted);
        _clock.Set(SampleStatusFiles.WrittenAt - TimeSpan.FromHours(1));

        var result = Reader().Read();

        Assert.True(result.IsAvailable);
        Assert.Equal(TimeSpan.Zero, result.Age);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("not json at all")]
    [InlineData("{ \"schemaVersion\": 1, \"updatedAt\": \"2026-03-14T10:15:00+00:00\", \"mood\": \"wil")]
    [InlineData("{ \"schemaVersion\": 1, \"updatedAt\": \"2026-03-14T10:15:00+00:00\", \"mood\": \"grumpy\" }")]
    [InlineData("{ \"hello\": \"world\" }")]
    [InlineData("[1, 2, 3]")]
    public void Damaged_file_is_explained_politely(string contents)
    {
        _files.Write(contents);

        var result = Reader().Read();

        Assert.False(result.IsAvailable);
        Assert.Equal(StatusProblem.Unreadable, result.Problem);
        Assert.StartsWith("Sorry, Sprout's status file", result.Message);
        Assert.DoesNotContain("Exception", result.Message);
    }

    [Fact]
    public void File_from_a_newer_sprout_asks_for_an_update()
    {
        _files.Write(SampleStatusFiles.NewerSchema);

        var result = Reader().Read();

        Assert.False(result.IsAvailable);
        Assert.Equal(StatusProblem.NewerSchema, result.Problem);
        Assert.Contains("newer version of Sprout", result.Message);
    }

    [Fact]
    public void Every_read_sees_the_latest_file()
    {
        var reader = Reader();
        Assert.Equal(StatusProblem.Missing, reader.Read().Problem);

        _files.Write(SampleStatusFiles.Wilted);
        Assert.Equal(Mood.Wilted, reader.Read().Document?.Mood);

        _files.Write(SampleStatusFiles.Thriving);
        Assert.Equal(Mood.Thriving, reader.Read().Document?.Mood);

        File.Delete(_files.StatusFile);
        Assert.Equal(StatusProblem.Missing, reader.Read().Problem);
    }

    [Fact]
    public void Reading_does_not_lock_or_change_the_file()
    {
        _files.Write(SampleStatusFiles.Wilted);
        var before = File.ReadAllBytes(_files.StatusFile);

        // The app holds the file open for writing while we read it.
        using (new FileStream(_files.StatusFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.True(Reader().Read().IsAvailable);
        }

        Assert.Equal(before, File.ReadAllBytes(_files.StatusFile));
    }

    [Fact]
    public void Path_defaults_to_the_shared_status_file()
    {
        Assert.Equal(SproutPaths.StatusFile, StatusReader.ResolvePath(_ => null));
        Assert.Equal(SproutPaths.StatusFile, StatusReader.ResolvePath(_ => "  "));
    }

    [Fact]
    public void Path_can_be_overridden_with_an_environment_variable()
    {
        string? asked = null;

        var path = StatusReader.ResolvePath(name =>
        {
            asked = name;
            return " /somewhere/else/status.json ";
        });

        Assert.Equal("SPROUT_STATUS_FILE", asked);
        Assert.Equal("/somewhere/else/status.json", path);
    }

    [Theory]
    [InlineData(0, "0 seconds")]
    [InlineData(1, "1 second")]
    [InlineData(89, "89 seconds")]
    [InlineData(90, "2 minutes")]
    [InlineData(60 * 60, "60 minutes")]
    [InlineData(3 * 60 * 60, "3 hours")]
    [InlineData(3 * 24 * 60 * 60, "3 days")]
    public void Durations_read_naturally(int seconds, string expected)
    {
        Assert.Equal(expected, StatusReader.Describe(TimeSpan.FromSeconds(seconds)));
    }
}
