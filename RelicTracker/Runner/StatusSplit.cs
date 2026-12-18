namespace RelicTracker.Runner;

// A run's status is plain text: "» name 2/3" starts a group, indented lines are its targets, "→" is what is happening now.
public sealed record StatusSplit(IReadOnlyList<string> Intro, IReadOnlyList<StatusSplit.Group> Groups, string? Now, IReadOnlyList<string> Detail)
{
    public const char Heading = '»';
    public const char Arrow = '→';

    public sealed record Group(string Title, float Fraction, List<string> Targets);

    public static StatusSplit Of(string status)
    {
        List<string> intro = [], detail = [];
        List<Group> groups = [];
        string? now = null;
        foreach (var line in status.Split('\n'))
        {
            if (line.StartsWith(Heading))
            {
                groups.Add(new(line[1..].Trim(), FractionOf(line), []));
            }
            else if (line.StartsWith(Arrow))
            {
                now = line[1..].Trim();
            }
            else if (groups.Count > 0 && line.StartsWith(' '))
            {
                groups[^1].Targets.Add(line.Trim());
            }
            else
            {
                (now is null ? intro : detail).Add(line);
            }
        }

        return new(intro, groups, now, detail);
    }

    private static float FractionOf(string heading)
    {
        var count = heading[(heading.LastIndexOf(' ') + 1)..].Split('/');
        return count.Length == 2 && int.TryParse(count[0], out var done) && int.TryParse(count[1], out var total) && total > 0 ? (float)done / total : 0f;
    }
}
