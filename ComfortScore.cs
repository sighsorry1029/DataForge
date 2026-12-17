using System;
using System.Collections.Generic;

namespace DataForge;

// Capture GetComfort() once per placed piece. Preserve zeroes in the sort, even though
// inactive pieces have no visible contribution. Source indexes the current radius query.
internal readonly struct ComfortScore : IComparable<ComfortScore>
{
    internal readonly int Group, Points, Source;
    internal readonly string Name;

    internal ComfortScore(int group, int points, string name, int source = -1)
    {
        Group = group;
        Points = points;
        Name = name;
        Source = source;
    }

    public int CompareTo(ComfortScore other)
    {
        int order = Group.CompareTo(other.Group);
        if (order != 0) return order;
        order = other.Points.CompareTo(Points);
        return order != 0 ? order : other.Name.CompareTo(Name);
    }

    // SE_Rested.CalculateComfortLevel compares adjacent sorted entries, including skipped
    // ones. Group zero (None) is exempt from the group check, but not the name check.
    private int After(ComfortScore previous) =>
        (Group != 0 && Group == previous.Group) || Name == previous.Name ? 0 : Points;

    internal static int Sum(List<ComfortScore> sorted, List<ComfortScore> contributors)
    {
        contributors.Clear();
        sorted.Sort();
        int sum = 0;
        for (int i = 0; i < sorted.Count; ++i)
        {
            int value = i == 0 ? sorted[i].Points : sorted[i].After(sorted[i - 1]);
            if (value == 0) continue;
            contributors.Add(sorted[i]);
            sum += value;
        }
        return sum;
    }

    // Inserting a hypothetical active piece can change only its own and its successor's score.
    internal int Gain(List<ComfortScore> sorted)
    {
        int index = sorted.BinarySearch(this);
        if (index >= 0) return 0;
        index = ~index;
        int gain = index == 0 ? Points : After(sorted[index - 1]);
        if (index == sorted.Count) return gain;
        var next = sorted[index];
        return gain + next.After(this) - (index == 0 ? next.Points : next.After(sorted[index - 1]));
    }
}
