namespace RelicTracker.Runner;

public static class QuestRoute
{
    public static List<uint> StillNeeded(
        IReadOnlyList<uint> prerequisites, IEnumerable<uint> targets, Func<uint, (IReadOnlyList<uint> Before, bool AnyOne)> links, Func<uint, bool> done, Func<uint, bool> canStart)
    {
        var listed = prerequisites.ToHashSet();
        uint[] goals = [.. targets];
        var earlier = prerequisites.Concat(goals).SelectMany(quest => links(quest).Before).ToHashSet();
        HashSet<uint> needed = [];
        HashSet<uint> visited = [];

        void Visit(uint quest)
        {
            if (done(quest) || !visited.Add(quest))
            {
                return;
            }

            if (listed.Contains(quest))
            {
                needed.Add(quest);
            }

            var (before, anyOne) = links(quest);
            if (!anyOne)
            {
                foreach (var step in before)
                {
                    Visit(step);
                }
            }
            else if (before.Count > 0 && !before.Any(done))
            {
                Visit(before.Cast<uint?>().FirstOrDefault(step => canStart(step!.Value)) ?? before.Cast<uint?>().FirstOrDefault(step => Open(step!.Value, [])) ?? before[^1]);
            }
        }

        bool Open(uint quest, HashSet<uint> path)
        {
            var (before, anyOne) = links(quest);
            return canStart(quest) || (path.Add(quest) && before.Count > 0
                && (anyOne ? before.Any(step => done(step) || Open(step, path)) : before.All(step => done(step) || Open(step, path))));
        }

        // Some prerequisites aren't linked in the game's data, so every loose end counts too.
        foreach (var quest in goals.Concat(prerequisites.Where(quest => !earlier.Contains(quest))))
        {
            Visit(quest);
        }

        return [.. prerequisites.Where(needed.Contains)];
    }
}
