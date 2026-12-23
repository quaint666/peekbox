using System.Diagnostics;

namespace Peekbox.Tests;

// The tests' clock: it starts at one fixed moment on every run and moves on from there, so a date written in a test means
// the same next year. The app gets it in PeekboxFixture, through the TimeProvider it already takes; a test that needs
// "now" asks it too, never the machine. Timers and elapsed time stay real (TimeProvider's own).
internal sealed class TestClock : TimeProvider
{
    // Noon in Vietnam: no run gets near midnight, so "today" is the same day from the first test to the last.
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 5, 0, 0, TimeSpan.Zero);

    private readonly long _started = Stopwatch.GetTimestamp();

    public static TestClock Instance { get; } = new();

    public override DateTimeOffset GetUtcNow() => Start + Stopwatch.GetElapsedTime(_started);
}
