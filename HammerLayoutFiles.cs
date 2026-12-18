using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DataForge;

internal static partial class PieceOverrideManager
{
    private const string LayoutHeader = "# Full build menu. Move tab blocks or piece lines to change their order.\n" +
        "# Show All lists available pieces in tab order. The first occurrence wins. Unlisted pieces come last.\n";

    // Build both modes from provider registrations. Never switch the live world's
    // merge setting or patch prefabs to generate the inactive file.
    private static HammerLayout BuildLayoutDefaults(PieceCategoryConfiguration config, LayoutReferenceTags tags)
    {
        var tables = GetAllPieceTables(includeIgnored: true).ToDictionary(t => t, t => OriginalLayoutPieces(t).ToList());
        var projected = new Dictionary<GameObject, (Piece.PieceCategory Category, Piece.UsageTagFlags Usage)>();
        Piece.PieceCategory Category(GameObject prefab, Piece piece) => projected.TryGetValue(prefab, out var values)
            ? values.Category : GetReferencePieceCategory(prefab, piece);
        var localCategories = new Dictionary<string, Piece.PieceCategory>(StringComparer.Ordinal);
        var localNames = new Dictionary<Piece.PieceCategory, string>();
        string CategoryName(Piece.PieceCategory c, string label) => localNames.TryGetValue(c, out var name)
            ? name : GetPieceCategoryReferenceName(c, label);
        bool ResolveCategory(PieceTable table, string name, out Piece.PieceCategory found)
        {
            var baseline = PieceCategoryReferenceBaselines.TryGetValue(table, out var captured)
                ? captured : PieceCategoryReferenceBaseline.From(table);
            for (int i = 0; i < baseline.Categories.Count; i++)
            {
                var c = baseline.Categories[i];
                if (CategoryName(c, i < baseline.Labels.Count ? baseline.Labels[i] : "") == name)
                {
                    found = c;
                    return true;
                }
            }
            if (tables.TryGetValue(table, out var members))
                foreach (var prefab in members)
                    if (prefab && prefab.TryGetComponent<Piece>(out var p) && CategoryName(Category(prefab, p), "") == name)
                    {
                        found = Category(prefab, p);
                        return true;
                    }
            found = default;
            return false;
        }
        foreach (var entry in ActiveEntries)
        {
            if (!entry.Override || entry.Remove || string.IsNullOrWhiteSpace(entry.Category)) continue;
            var prefab = ResolvePiecePrefab(entry.Piece);
            if (!prefab || !prefab!.TryGetComponent<Piece>(out var p)) continue;
            string name = entry.Category!.Trim();
            if (!TryResolvePieceCategory(name, out var c))
            {
                // Group an as-yet unallocated custom category for this projection
                // without allocating a category ID in the live game.
                if (!localCategories.TryGetValue(name, out c))
                {
                    c = (Piece.PieceCategory)(int.MinValue + localCategories.Count);
                    localCategories.Add(name, c);
                    localNames.Add(c, name);
                }
            }
            if (!IsOwnerManagedHomesteadCategory(c))
                projected[prefab] = (c, OriginalLayoutUsage(prefab, p));
        }
        var assignments = GetActivePieceTableAssignments(ActiveEntries, true);
        var removed = GetActiveRemovedPieces(ActiveEntries, true);
        var manual = ResolvePieceCategoryMoveTables(GetActivePieceCategoryMoves(config, true));
        var supported = GetAllPieceTables().Where(tables.ContainsKey).ToList();

        void Move(GameObject prefab, PieceTable target, IEnumerable<PieceTable> sources)
        {
            if (!tables.TryGetValue(target, out var destination)) return;
            string name = GetPrefabName(prefab);
            foreach (var source in sources)
                if (source != target) tables[source].RemoveAll(p => p && string.Equals(GetPrefabName(p), name, StringComparison.OrdinalIgnoreCase));
            if (!destination.Any(p => p && string.Equals(GetPrefabName(p), name, StringComparison.OrdinalIgnoreCase)))
                destination.Add(prefab);
        }

        void ApplyGroups(List<PendingPieceCategoryMove> groups)
        {
            if (groups.Count == 0) return;
            var shared = new HashSet<GameObject>();
            var seen = new HashSet<GameObject>();
            foreach (var list in tables.Values)
                foreach (var p in list.Distinct())
                    if (p && !seen.Add(p)) shared.Add(p);
            var original = groups.Select(g => g.Source).Where(tables.ContainsKey).Distinct().ToDictionary(t => t, t => tables[t].ToList());
            foreach (var group in groups)
            {
                if (!original.TryGetValue(group.Source, out var source) || !tables.ContainsKey(group.Target)) continue;
                var category = group.ImportCategory.GetValueOrDefault();
                if (!group.ImportCategory.HasValue && !ResolveCategory(group.Source, group.CategoryName, out category)) continue;
                var target = group.AutomaticTarget ?? (ResolveCategory(group.Target, group.CategoryName, out var found) ? found : category);
                var redundant = TryResolveVanillaUsageTag(group.CategoryName, out var vanilla)
                    ? GetEmbeddedPieceManagerUsageTags(group.CategoryName) & ~vanilla : 0;
                bool sourceOnly = group.ImportCategory.HasValue || config.AutoMerge;
                foreach (var prefab in group.AutomaticMembers ?? source)
                {
                    if (!prefab || !prefab.TryGetComponent<Piece>(out var piece) || assignments.ContainsKey(GetPrefabName(prefab)) ||
                        !tables[group.Source].Contains(prefab) || (group.AutomaticMembers == null && Category(prefab, piece) != category) ||
                        (group.ImportCategory.HasValue && (piece.m_repairPiece || piece.m_removePiece))) continue;
                    if (!sourceOnly || (!shared.Contains(prefab) && (group.AutomaticMembers == null || Category(prefab, piece) == category)))
                    {
                        var usage = projected.TryGetValue(prefab, out var prior) ? prior.Usage : OriginalLayoutUsage(prefab, piece);
                        projected[prefab] = (target, redundant != 0 ? (usage & ~redundant) | vanilla : usage);
                    }
                    Move(prefab, group.Target, sourceOnly ? new[] { group.Source } : supported);
                }
            }
        }

        if (config.AutoMerge)
            ApplyGroups(new AutomaticHammerLayout(FindAutomaticHammerSources()).UnclaimedGroups(manual));
        ApplyGroups(ExpandImportCategories(manual, t => tables.TryGetValue(t, out var list) ? list : Enumerable.Empty<GameObject>(), Category, ResolveCategory, CategoryName));
        foreach (var pair in assignments.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase))
        {
            var prefab = ResolvePiecePrefab(pair.Key);
            var target = ResolvePieceTable(pair.Value.PieceTable);
            if (prefab && target) Move(prefab!, target!, supported);
        }

        var layout = new HammerLayout();
        foreach (var table in supported)
        {
            string name = GetFriendlyPieceTableName(table);
            if (name.Length == 0 || layout.Tools.ContainsKey(name)) continue;
            var list = tables[table];
            if (removed.Count > 0) list.RemoveAll(p => p && removed.Contains(GetPrefabName(p)));
            tags.AddReferenceTabs(layout.GetTool(name), list, projected);
        }
        return layout;
    }

    private static string? ReadLayoutFile(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    private static bool CommitLayoutFile(string path, string? before, string after)
    {
        if (before == after) return false;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, after);
            if (ReadLayoutFile(path) != before) throw new IOException($"Concurrent edit of {path}. Reloading the file is required.");
            if (before == null) File.Move(temp, path);
            else File.Replace(temp, path, null);
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static bool WritePieceCategoryReferenceArtifactCore()
    {
        var tags = new LayoutReferenceTags();
        var original = BuildOriginalLayout(tags);
        if (!original.Tools.TryGetValue("Hammer", out var hammer) || hammer.Tabs.Count == 0)
            throw new InvalidDataException("Registered Hammer pieces are not ready.");
        var ids = original.Catalog();
        string path = Path.Combine(ConfigDirectory, PieceCategoryReferenceFileName);
        string? priorText = ReadLayoutFile(path);
        string role = "# Catalog role: " + (ZNet.instance != null && ZNet.instance.IsDedicated() ? "dedicated" : "local") + "\n";
        HammerLayout previous = original;
        bool sameRole = false;
        if (priorText != null)
        {
            try
            {
                previous = HammerLayout.Parse(priorText);
                sameRole = priorText.StartsWith(role, StringComparison.Ordinal);
            }
            catch (Exception ex) { DataForgePlugin.Log.LogWarning($"Could not compare the previous hammer reference. Preserving existing edits. {ex.Message}"); }
        }
        var retained = previous.Catalog();
        retained.ExceptWith(ids);
        retained.RemoveWhere(id => !ZNetScene.instance.GetPrefab(id));
        var pending = new List<(string Path, string? Before, string After)>();
        PieceCategoryConfiguration? selected = null;
        bool bothValid = true;
        foreach (bool merge in new[] { false, true })
        {
            string file = Path.Combine(ConfigDirectory, LayoutFileName(merge));
            string? before = ReadLayoutFile(file);
            try
            {
                var config = DeserializePieceCategoryConfiguration(before ?? "{}", file, merge);
                var layout = config.Layout;
                string beforeRules = layout.Serialize();
                var defaults = BuildLayoutDefaults(config, tags);
                if (layout.Tools.Count == 0)
                {
                    foreach (var tool in defaults.Tools.Values) tool.Unfiltered.Clear();
                    config.Layout = defaults;
                }
                else layout.Reconcile(defaults, previous, original, sameRole, merge, retained);
                string after = config.Layout.Serialize();
                pending.Add((file, before, beforeRules != after || before == null ? LayoutHeader + after : before));
                if (merge == DataForgePlugin.AutoMergeHammers) selected = config;
            }
            catch (Exception ex)
            {
                bothValid = false;
                DataForgePlugin.Log.LogError($"Could not load {file}. The file was preserved. {ex.Message}");
            }
        }
        if (bothValid)
        {
            foreach (var file in pending)
            {
                if (ReadLayoutFile(file.Path) != file.Before) throw new IOException($"Layout changed during reload: {file.Path}");
                CommitLayoutFile(file.Path, file.Before, file.After);
            }
        }
        // Advance the reference last. An interrupted write or invalid inactive file
        // can be retried against the same prior catalog without losing additions.
        bool changed = bothValid && CommitLayoutFile(path, priorText, role +
            "# Original registered tools and tabs before automatic merging or manual edits.\n" + original.Serialize());
        if (selected != null)
        {
            LastAppliedPieceCategorySyncedPayload = null;
            lock (StateLock) SetActivePieceCategoryConfiguration(selected);
            PublishPieceCategoryPayload(SerializePieceCategoryConfiguration(selected));
        }
        return changed;
    }
}
