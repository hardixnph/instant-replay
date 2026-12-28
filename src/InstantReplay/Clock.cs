using System.Diagnostics;

namespace InstantReplay;

/// <summary>The one time source: 100 ns units of the performance counter, as WASAPI and window capture report it.</summary>
static class Clock
{
    public const long Second = 10_000_000;

    public static long Now => Stopwatch.GetElapsedTime(0).Ticks;
}
