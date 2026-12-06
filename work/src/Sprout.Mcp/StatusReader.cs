using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Sprout.Core;
using Sprout.Core.Sharing;
using Sprout.Core.Time;

namespace Sprout.Mcp;

/// <summary>Why the status file could not be served.</summary>
public enum StatusProblem
{
    None,

    /// <summary>No file at the path: Sprout isn't running or sharing is off.</summary>
    Missing,

    /// <summary>The file exists but hasn't been updated for too long: Sprout has stopped writing it.</summary>
    Stale,

    /// <summary>The file exists but isn't a status document we can parse.</summary>
    Unreadable,

    /// <summary>The file was written by a newer Sprout than this server understands.</summary>
    NewerSchema,
}

/// <summary>The outcome of one attempt to read the status file.</summary>
/// <param name="Document">The status, or null when there is a <see cref="Problem"/>.</param>
/// <param name="Message">A polite explanation for the agent when there is a problem; empty otherwise.</param>
/// <param name="Age">How long ago the status was written (zero if unknown).</param>
public sealed record StatusReadResult(StatusDocument? Document, StatusProblem Problem, string Message, TimeSpan Age)
{
    [MemberNotNullWhen(true, nameof(Document))]
    public bool IsAvailable => Document is not null;
}

/// <summary>
/// Reads Sprout's status file. This is the only thing the MCP server touches: one small JSON
/// file, opened read-only, on each tool call. Nothing is cached, written or sent anywhere.
/// </summary>
public sealed class StatusReader
{
    /// <summary>Set this to read a different file than <see cref="SproutPaths.StatusFile"/> (used by tests).</summary>
    public const string PathEnvironmentVariable = "SPROUT_STATUS_FILE";

    /// <summary>Every "no status" answer for a missing or stale file starts with this sentence.</summary>
    public const string NotRunningMessage = "Sprout isn't running or sharing is off.";

    /// <summary>
    /// A status older than this is treated as stale. The app rewrites the file far more often
    /// than this while it runs, so anything older means it has stopped.
    /// </summary>
    public static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromMinutes(5);

    // A real status file is a few kilobytes. Refuse anything wildly bigger rather than load it.
    private const long MaxFileBytes = 4 * 1024 * 1024;

    // The app may be rewriting the file at the moment we open it, so try a few times.
    private const int MaxAttempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(40);

    private readonly IClock _clock;
    private readonly TimeSpan _staleAfter;

    public StatusReader(string filePath, IClock clock, TimeSpan? staleAfter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(clock);

        FilePath = filePath;
        _clock = clock;
        _staleAfter = staleAfter ?? DefaultStaleAfter;
    }

    public string FilePath { get; }

    /// <summary>
    /// The status file to read: <see cref="PathEnvironmentVariable"/> if set, otherwise
    /// <see cref="SproutPaths.StatusFile"/>.
    /// </summary>
    public static string ResolvePath(Func<string, string?>? getEnvironmentVariable = null)
    {
        var overridePath = (getEnvironmentVariable ?? Environment.GetEnvironmentVariable)(PathEnvironmentVariable);
        return string.IsNullOrWhiteSpace(overridePath) ? SproutPaths.StatusFile : overridePath.Trim();
    }

    public StatusReadResult Read()
    {
        StatusDocument? document;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var info = new FileInfo(FilePath);
                if (!info.Exists)
                {
                    return Missing();
                }

                if (info.Length > MaxFileBytes)
                {
                    return Unreadable();
                }

                // Share generously: we must never get in the way of the app replacing the file.
                using var stream = new FileStream(
                    FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                document = StatusJson.Deserialize(reader.ReadToEnd());
                break;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return Missing();
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException
                                          or NotSupportedException or ArgumentException)
            {
                if (attempt >= MaxAttempts)
                {
                    return Unreadable();
                }

                Thread.Sleep(RetryDelay);
            }
        }

        if (document is null || document.SchemaVersion < 1)
        {
            return Unreadable();
        }

        if (document.SchemaVersion > StatusJson.CurrentSchemaVersion)
        {
            return Problem(
                StatusProblem.NewerSchema,
                $"Sprout's status file was written by a newer version of Sprout (format {document.SchemaVersion}; " +
                $"this server understands up to format {StatusJson.CurrentSchemaVersion}). " +
                "Please update the Sprout MCP server so it can read it.");
        }

        var age = _clock.Now - document.UpdatedAt;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero; // a clock adjustment, not a stale file
        }

        if (age > _staleAfter)
        {
            return Problem(
                StatusProblem.Stale,
                $"{NotRunningMessage} The last status Sprout wrote is from " +
                $"{document.UpdatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} ({Describe(age)} ago), " +
                "which is too old to describe the PC now. " +
                "To get live readings, open Sprout on this PC and check that local sharing is on in its settings.",
                age);
        }

        return new StatusReadResult(document, StatusProblem.None, string.Empty, age);
    }

    /// <summary>"42 seconds", "7 minutes", "3 hours", "2 days".</summary>
    public static string Describe(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        return duration.TotalSeconds < 90 ? Plural((long)duration.TotalSeconds, "second")
            : duration.TotalMinutes < 90 ? Plural((long)Math.Round(duration.TotalMinutes), "minute")
            : duration.TotalHours < 36 ? Plural((long)Math.Round(duration.TotalHours), "hour")
            : Plural((long)Math.Round(duration.TotalDays), "day");

        static string Plural(long count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";
    }

    private StatusReadResult Missing() => Problem(
        StatusProblem.Missing,
        $"{NotRunningMessage} There is no status file at {FilePath} yet. " +
        "To get readings, open Sprout on this PC and turn on local sharing in its settings.");

    private StatusReadResult Unreadable() => Problem(
        StatusProblem.Unreadable,
        $"Sorry, Sprout's status file at {FilePath} couldn't be read just now. " +
        "It may be damaged or from a different program. Please try again in a moment; " +
        "if it keeps happening, restarting Sprout rewrites the file.");

    private static StatusReadResult Problem(StatusProblem problem, string message, TimeSpan age = default) =>
        new(null, problem, message, age);
}
