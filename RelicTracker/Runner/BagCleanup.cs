namespace RelicTracker.Runner;

public readonly record struct BagItem(uint Page, int Slot, uint Item, int Count);

public interface IBagWorld
{
    bool Ready { get; }
    bool InCombat { get; }
    bool CanDiscard { get; }
    int FreeSlots { get; }
    IReadOnlyList<BagItem> Items { get; }
    bool IsJunk(uint item);
    bool Discard(BagItem item);
}

public sealed class BagCleanup(IBagWorld world, Func<long> clockMs, Func<bool> enabled, Action<IReadOnlyList<(uint Item, int Count)>> discarded, Action<int> low,
    Action<string>? log = null)
{
    public const int LowSlots = 5;
    private const long LookMs = 1_000;
    private const long FightMs = 10_000;
    private const long AnswerMs = 5_000;
    private const long RefusedMs = 10_000;
    private const int MaxRefusals = 6;

    private readonly HashSet<uint> mine = [];
    private readonly HashSet<uint> loot = [];
    private readonly List<(uint Item, int Count)> gone = [];
    private Dictionary<uint, int>? counts;
    private long lastLook = long.MinValue;
    private long? lastFight;
    private long nextTry = long.MinValue;
    private BagItem? pending;
    private long pendingAt;
    private uint refused;
    private int refusals;
    private bool cleaning;
    private bool warned;
    private bool junkLeft;
    private int free = int.MaxValue;

    // No room for a drop, and nothing here that would make some.
    public bool Full => free == 0 && !junkLeft;

    public void Update(bool running)
    {
        if (!running)
        {
            Reset();
            return;
        }

        var now = clockMs();
        if (world.InCombat)
        {
            lastFight = now;
        }

        if ((lastLook != long.MinValue && now - lastLook < LookMs) || !world.Ready)
        {
            return;
        }

        lastLook = now;
        var items = world.Items;
        Sort(items, lastFight is { } fought && now - fought <= FightMs);
        free = world.FreeSlots;
        Settle(items, now);
        List<BagItem> junk = enabled() ? [.. items.Where(item => loot.Contains(item.Item) && world.IsJunk(item.Item))] : [];
        junkLeft = junk.Count > 0;
        cleaning = junkLeft && (cleaning || free <= LowSlots);
        if (cleaning)
        {
            if (pending is null && now >= nextTry && world.CanDiscard)
            {
                var next = junk[0];
                if (world.Discard(next))
                {
                    (pending, pendingAt) = (next, now);
                }
                else
                {
                    nextTry = now + RefusedMs;
                    (refused, refusals) = (next.Item, refused == next.Item ? refusals + 1 : 1);
                    if (refusals >= MaxRefusals)
                    {
                        Keep(next.Item, "the game keeps refusing to discard it");
                    }
                }
            }

            return;
        }

        Report();
        if (free > LowSlots)
        {
            warned = false;
        }
        else if (!warned)
        {
            warned = true;
            low(free);
        }
    }

    private void Sort(IReadOnlyList<BagItem> items, bool fighting)
    {
        var current = items.GroupBy(item => item.Item).ToDictionary(group => group.Key, group => group.Sum(item => item.Count));
        if (counts is null)
        {
            mine.UnionWith(current.Keys);
        }

        foreach (var (item, count) in current.Where(entry => !mine.Contains(entry.Key)))
        {
            if (count > counts!.GetValueOrDefault(item) && !fighting)
            {
                Keep(item, "came in outside a fight");
            }
            else if (loot.Add(item))
            {
                log?.Invoke($"Bags: item {item} counts as loot");
            }
        }

        counts = current;
    }

    private void Settle(IReadOnlyList<BagItem> items, long now)
    {
        if (pending is not { } sent)
        {
            return;
        }

        if (!items.Any(item => (item.Page, item.Slot, item.Item) == (sent.Page, sent.Slot, sent.Item)))
        {
            gone.Add((sent.Item, sent.Count));
            pending = null;
        }
        else if (now - pendingAt >= AnswerMs)
        {
            Keep(sent.Item, "it stayed after discarding");
            pending = null;
        }
    }

    private void Keep(uint item, string why)
    {
        mine.Add(item);
        loot.Remove(item);
        log?.Invoke($"Bags: item {item} is kept, {why}");
    }

    private void Report()
    {
        if (gone.Count > 0)
        {
            discarded([.. gone.GroupBy(entry => entry.Item).Select(group => (group.Key, group.Sum(entry => entry.Count)))]);
            gone.Clear();
        }
    }

    private void Reset()
    {
        if (counts is null)
        {
            return;
        }

        Report();
        mine.Clear();
        loot.Clear();
        (counts, pending, lastFight) = (null, null, null);
        (refused, refusals) = (0, 0);
        (lastLook, nextTry, free) = (long.MinValue, long.MinValue, int.MaxValue);
        cleaning = warned = junkLeft = false;
    }
}
