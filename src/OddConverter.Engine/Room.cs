namespace OddConverter.Engine;

/// <summary>Memory that several share. Who wants more than is free waits, and nobody overtakes.</summary>
internal sealed class Room(long size)
{
    private readonly Queue<(long Size, TaskCompletionSource Here)> _waiting = new();
    private readonly Lock _gate = new();
    private readonly long _all = size;
    private long _free = size;

    /// <returns>What to give back. Not more than there is, so that the largest still gets its turn, alone.</returns>
    public async Task<long> TakeAsync(long size, CancellationToken stop)
    {
        size = Math.Clamp(size, 0, _all);
        TaskCompletionSource here;
        lock (_gate)
        {
            if (_waiting.Count == 0 && size <= _free)
            {
                _free -= size;
                return size;
            }

            here = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting.Enqueue((size, here));
        }

        await using var _ = stop.Register(() =>
        {
            if (here.TrySetCanceled(stop))
                Give(0); // the next one may fit
        }).ConfigureAwait(false);
        await here.Task.ConfigureAwait(false);
        return size;
    }

    public void Give(long size)
    {
        lock (_gate)
        {
            _free += size;
            while (_waiting.TryPeek(out var next) && (next.Size <= _free || next.Here.Task.IsCanceled))
            {
                _waiting.Dequeue();
                if (next.Here.TrySetResult())
                    _free -= next.Size;
            }
        }
    }
}
