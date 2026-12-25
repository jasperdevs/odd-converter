namespace OddConverter.Engine;

/// <summary>How long it still takes, from how fast it went lately. Nothing is said before that is known well enough.</summary>
public sealed class TimeLeft
{
    private readonly Queue<(double Seconds, double Done)> _lately = [];
    private double _shown = -1, _saidAt;

    /// <param name="seconds">How long it has been working, without pauses.</param>
    /// <param name="done">From 0 to 1.</param>
    /// <returns>Null while nobody can tell.</returns>
    public TimeSpan? Add(double seconds, double done)
    {
        _lately.Enqueue((seconds, done));
        while (_lately.Count > 2 && seconds - _lately.Peek().Seconds > 30)
            _lately.Dequeue();
        var (from, had) = _lately.Peek();
        if (seconds < 3 || done < 0.01 || done >= 1 || seconds - from < 2 || done - had <= 0)
            return _shown < 0 || done >= 1 ? null : TimeSpan.FromSeconds(_shown);
        // Mostly how it goes now, and a bit how it went from the start, so that it does not jump.
        double rate = 0.7 * (done - had) / (seconds - from) + 0.3 * done / seconds, left = (1 - done) / rate;
        if (_shown >= 0)
            left = Math.Max(0, _shown - (seconds - _saidAt)) * 0.9 + left * 0.1;
        (_shown, _saidAt) = (left, seconds);
        return TimeSpan.FromSeconds(left);
    }

    /// <summary>In whole minutes, or in steps of five seconds: more would not be true.</summary>
    public static Message Say(TimeSpan left) => left.TotalSeconds switch
    {
        < 60 => new("{0} s left", Math.Max(5, (int)Math.Ceiling(left.TotalSeconds / 5) * 5)),
        < 3600 => new("{0} min left", (int)Math.Ceiling(left.TotalMinutes)),
        _ => new("{0} h {1} min left", (int)left.TotalHours, left.Minutes),
    };
}
