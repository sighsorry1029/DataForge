using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.RepresentationModel;

namespace DataForge;

internal sealed class HammerLayout
{
    internal sealed class Tool
    {
        internal readonly List<string> Imports = new();
        internal readonly List<Tab> Tabs = new();
        internal readonly List<string> Unfiltered = new(); // Reference-only inventory of pieces without a known filter.
        internal YamlSequenceNode? Categories;
        internal bool HasTabs;
    }

    internal sealed class Tab
    {
        internal string Id;
        internal string? Label;
        internal readonly List<string> Pieces = new();
        internal Tab(string id) => Id = id;
    }

    internal readonly Dictionary<string, Tool> Tools = new(StringComparer.OrdinalIgnoreCase);
    internal Tool GetTool(string name)
    {
        if (!Tools.TryGetValue(name, out var tool)) Tools.Add(name, tool = new Tool());
        return tool;
    }

    internal static HammerLayout Parse(string yaml)
    {
        var layout = new HammerLayout();
        var stream = new YamlStream();
        using var reader = new StringReader(yaml);
        stream.Load(reader);
        if (stream.Documents.Count == 0) throw new InvalidDataException("Empty layout. Use {} to restore this mode’s defaults.");
        if (stream.Documents.Count != 1) throw new InvalidDataException("Expected one YAML document.");
        var root = stream.Documents[0].RootNode;
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in Map(root).Children)
        {
            string name = Text(pair.Key);
            if (layout.Tools.ContainsKey(name)) throw new InvalidDataException($"Duplicate tool '{name}'.");
            var tool = layout.GetTool(name);
            foreach (var field in Map(pair.Value).Children)
            {
                switch (Text(field.Key))
                {
                    case "import":
                        foreach (var source in Strings(field.Value, StringComparer.OrdinalIgnoreCase))
                        {
                            if (source.Equals(name, StringComparison.OrdinalIgnoreCase) || !claimed.Add(source))
                                throw new InvalidDataException($"Invalid or duplicate import of '{source}'.");
                            tool.Imports.Add(source);
                        }
                        break;
                    case "showAllOnly": tool.Unfiltered.AddRange(Strings(field.Value, StringComparer.Ordinal)); break;
                    case "pieceCategories": tool.Categories = Seq(field.Value); break;
                    case "tabs":
                        tool.HasTabs = true;
                        var ids = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var node in Seq(field.Value))
                        {
                            var tab = new Tab("");
                            foreach (var property in Map(node).Children)
                            {
                                switch (Text(property.Key))
                                {
                                    case "id": tab.Id = Text(property.Value); break;
                                    case "label": tab.Label = Text(property.Value); break;
                                    case "pieces": tab.Pieces.AddRange(Strings(property.Value, StringComparer.Ordinal)); break;
                                    default: throw Error(property.Key, "Unknown tab field");
                                }
                            }
                            if (tab.Id.Length == 0 || !ids.Add(tab.Id)) throw Error(node, "Missing or duplicate tab id");
                            tool.Tabs.Add(tab);
                        }
                        break;
                    default: throw Error(field.Key, "Unknown tool field");
                }
            }
        }
        return layout;
    }

    private static InvalidDataException Error(YamlNode n, string msg) => new($"{msg} (line {n.Start.Line}).");
    private static string Text(YamlNode node) =>
        node is YamlScalarNode s && !string.IsNullOrWhiteSpace(s.Value) ? s.Value!.Trim() : throw Error(node, "Expected a non-empty name");
    private static YamlMappingNode Map(YamlNode n) => n as YamlMappingNode ?? throw Error(n, "Expected a mapping");
    private static YamlSequenceNode Seq(YamlNode n) => n as YamlSequenceNode ?? throw Error(n, "Expected a list");
    private static IEnumerable<string> Strings(YamlNode node, StringComparer comparer)
    {
        var seen = new HashSet<string>(comparer);
        foreach (var child in Seq(node))
        {
            string value = Text(child);
            if (!seen.Add(value)) throw Error(child, $"Duplicate '{value}'");
            yield return value;
        }
    }

    internal HashSet<string> Catalog() => new(Tools.Values.SelectMany(t =>
        t.Tabs.SelectMany(tab => tab.Pieces).Concat(t.Unfiltered)), StringComparer.Ordinal);

    // The previous original catalog records what was installed, including IDs a user
    // deliberately removed from every row. The editable files are never that baseline.
    internal void Reconcile(HammerLayout defaults, HammerLayout previous, HammerLayout current, bool sameRole, bool mergedHammer, ISet<string>? retain = null)
    {
        var currentIds = current.Catalog();
        var newRowIds = new HashSet<string>(current.Tools.Values.SelectMany(t => t.Tabs.Select(r => r.Id)), StringComparer.Ordinal);
        newRowIds.ExceptWith(previous.Tools.Values.SelectMany(t => t.Tabs.Select(r => r.Id)));
        var oldIds = previous.Catalog();
        var added = new HashSet<string>(currentIds, StringComparer.Ordinal);
        added.ExceptWith(oldIds);
        var removed = sameRole ? new HashSet<string>(oldIds, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        removed.ExceptWith(currentIds);
        if (retain != null) removed.ExceptWith(retain);
        var destinations = defaults.Catalog();
        var displaced = new HashSet<string>(StringComparer.Ordinal);
        // The reference is always unmerged. Imported groups can have belonged to a
        // different tool there; their provider's row IDs survive a change of tool.
        bool KnownRow(string name, string id)
        {
            bool Contains(Tool t) => t.Tabs.Any(r => r.Id == id);
            if (previous.Tools.TryGetValue(name, out var original) && Contains(original)) return true;
            if (!Tools.TryGetValue(name, out var edited)) return false;
            if (mergedHammer && name.Equals("Hammer", StringComparison.OrdinalIgnoreCase))
                return previous.Tools.Values.Any(Contains);
            return edited.Imports.Any(source => previous.Tools.TryGetValue(source, out var t) && Contains(t));
        }
        foreach (var pair in Tools.ToArray())
        {
            var tool = pair.Value;
            bool exists = defaults.Tools.TryGetValue(pair.Key, out var target);
            var eligible = exists ? new HashSet<string>(target!.Tabs.SelectMany(t => t.Pieces).Concat(target.Unfiltered), StringComparer.Ordinal) : null;
            foreach (var tab in tool.Tabs.ToArray())
            {
                bool pruned = tab.Pieces.RemoveAll(id => removed.Contains(id)) > 0;
                if (sameRole && eligible != null)
                    tab.Pieces.RemoveAll(id => {
                        if (!destinations.Contains(id) || eligible.Contains(id)) return false;
                        displaced.Add(id);
                        return true;
                    });
                if (pruned && tab.Pieces.Count == 0 && KnownRow(pair.Key, tab.Id) && target?.Tabs.Any(t => t.Id == tab.Id) != true)
                    tool.Tabs.Remove(tab);
            }
            if (!exists && sameRole && previous.Tools.ContainsKey(pair.Key) && tool.Imports.Count == 0 && tool.Categories == null && tool.Tabs.Count == 0)
                Tools.Remove(pair.Key);
        }

        foreach (var pair in defaults.Tools)
        {
            if (!Tools.TryGetValue(pair.Key, out var tool))
            {
                if (previous.Tools.ContainsKey(pair.Key)) continue;
                tool = GetTool(pair.Key);
            }
            bool seed = !tool.HasTabs;
            tool.HasTabs = true;
            foreach (var source in pair.Value.Tabs)
            {
                var tab = tool.Tabs.Find(t => t.Id == source.Id);
                bool newRow = tab == null && newRowIds.Contains(source.Id);
                var candidates = source.Pieces.Where(id => seed || newRow || added.Contains(id) || displaced.Contains(id)).ToList();
                if (tab == null)
                {
                    if (candidates.Count == 0 || (!seed && KnownRow(pair.Key, source.Id) && !candidates.Any(displaced.Contains))) continue;
                    tool.Tabs.Add(tab = new Tab(source.Id) { Label = source.Label });
                }
                foreach (string id in candidates)
                    if (!tab.Pieces.Contains(id)) tab.Pieces.Add(id);
            }
        }
    }

    internal YamlMappingNode CategoryMap()
    {
        var map = new YamlMappingNode();
        foreach (var pair in Tools)
            if (pair.Value.Categories != null) map.Add(pair.Key, pair.Value.Categories);
        return map;
    }

    internal static YamlSequenceNode Sequence(IEnumerable<string> values) =>
        new(values.Select(v => (YamlNode)new YamlScalarNode(v)));

    internal string Serialize()
    {
        var root = new YamlMappingNode();
        foreach (var pair in Tools.OrderBy(x => !x.Key.Equals("Hammer", StringComparison.OrdinalIgnoreCase)).ThenBy(x => x.Key, StringComparer.Ordinal))
        {
            var node = new YamlMappingNode();
            var tool = pair.Value;
            if (tool.Imports.Count > 0) node.Add("import", Sequence(tool.Imports));
            if (tool.Categories != null) node.Add("pieceCategories", tool.Categories);
            if (tool.HasTabs)
            {
                var tabs = new YamlSequenceNode();
                foreach (var tab in tool.Tabs)
                {
                    var row = new YamlMappingNode { { "id", tab.Id } };
                    if (tab.Label != null) row.Add("label", tab.Label);
                    row.Add("pieces", Sequence(tab.Pieces));
                    tabs.Add(row);
                }
                node.Add("tabs", tabs);
            }
            if (tool.Unfiltered.Count > 0) node.Add("showAllOnly", Sequence(tool.Unfiltered));
            root.Add(pair.Key, node);
        }
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        new YamlStream(new YamlDocument(root)).Save(writer, false);
        return writer.ToString().Replace("\r\n", "\n");
    }
}
