using System;
using System.Collections.Generic;

namespace DataForge;

// One destination and one set of sources per group. Commit before resolving
// the next group, which may read the membership left by this one.
internal sealed class PieceMoveBatch<T> where T : class
{
    private readonly Func<T, string?> nameOf;
    private readonly HashSet<T>? source;
    private readonly HashSet<string> moved = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<T> incoming = new();

    internal PieceMoveBatch(Func<T, string?> nameOf, IEnumerable<T>? currentSource = null)
    {
        this.nameOf = nameOf;
        if (currentSource != null) source = new HashSet<T>(currentSource);
    }

    internal bool Empty => incoming.Count == 0;

    internal bool Queue(T prefab)
    {
        string? name = nameOf(prefab);
        if (name == null || (source != null && !source.Contains(prefab))) return false;
        if (moved.Add(name))
        {
            incoming.Add(prefab);
            return true;
        }

        // A live source loses all aliases on its first move. A manual snapshot
        // still visits every original object for category and usage updates.
        return source == null;
    }

    internal void RemoveFrom(List<T> pieces, bool removeInvalid)
    {
        pieces.RemoveAll(piece => nameOf(piece) is string name ? moved.Contains(name) : removeInvalid);
    }

    internal void AppendTo(List<T> destination)
    {
        var missing = new HashSet<string>(moved, StringComparer.OrdinalIgnoreCase);
        foreach (var prefab in destination)
        {
            if (nameOf(prefab) is string name) missing.Remove(name);
            if (missing.Count == 0) return;
        }
        foreach (var prefab in incoming)
            if (nameOf(prefab) is string name && missing.Contains(name)) destination.Add(prefab);
    }
}
