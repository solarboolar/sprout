using System.Reflection;
using Sprout.Core.Moods;
using Sprout.Core.Time;

namespace Sprout.Probe;

/// <summary>
/// Picks the mood engine. The real <c>MoodEngine</c> is built in another thread and may
/// not exist yet, so it is found by name at run time; until it lands the probe falls back
/// to <see cref="PlaceholderMoodEngine"/> (always Thriving). No probe change is needed
/// when the real engine arrives.
/// </summary>
internal static class MoodEngines
{
    private const string RealEngineTypeName = "Sprout.Core.Moods.MoodEngine";

    public static (IMoodEngine Engine, string Name) Create(IClock clock)
    {
        var type = typeof(IMoodEngine).Assembly.GetType(RealEngineTypeName);
        if (type is not null && typeof(IMoodEngine).IsAssignableFrom(type) && !type.IsAbstract)
        {
            // Prefer the constructor that takes the most arguments we know how to supply.
            foreach (var constructor in type.GetConstructors().OrderByDescending(c => c.GetParameters().Length))
            {
                if (TryBuildArguments(constructor, clock, out var arguments))
                {
                    try
                    {
                        return ((IMoodEngine)constructor.Invoke(arguments), type.Name);
                    }
                    catch (TargetInvocationException)
                    {
                        // Try the next constructor.
                    }
                }
            }
        }

        return (new PlaceholderMoodEngine(), nameof(PlaceholderMoodEngine));
    }

    private static bool TryBuildArguments(ConstructorInfo constructor, IClock clock, out object?[] arguments)
    {
        var parameters = constructor.GetParameters();
        arguments = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            if (parameter.ParameterType.IsInstanceOfType(clock))
            {
                arguments[i] = clock;
            }
            else if (parameter.HasDefaultValue)
            {
                arguments[i] = parameter.DefaultValue;
            }
            else if (TryCreateDefault(parameter.ParameterType, clock, out var value))
            {
                arguments[i] = value;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Builds settings-style arguments (Thresholds, BusyList) with their defaults.</summary>
    private static bool TryCreateDefault(Type type, IClock clock, out object? value)
    {
        value = null;
        if (type.IsAbstract || type.IsInterface)
        {
            return false;
        }

        try
        {
            if (type.GetConstructor(Type.EmptyTypes) is not null)
            {
                value = Activator.CreateInstance(type);
                return true;
            }

            if (type.GetConstructor([typeof(IClock)]) is { } withClock)
            {
                value = withClock.Invoke([clock]);
                return true;
            }
        }
        catch (Exception e) when (e is TargetInvocationException or MissingMethodException or MemberAccessException)
        {
            // Not something we can build.
        }

        return false;
    }
}
