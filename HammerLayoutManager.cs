using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DataForge;

internal static partial class PieceOverrideManager
{
    private static readonly PieceCategoryConfiguration EmptyLayout = new();
    private static PieceCategoryConfiguration EffectiveLayout =>
        DataForgePlugin.IsRemoteServerClient && LastAppliedPieceCategorySyncedPayload == null
            ? EmptyLayout : ActivePieceCategoryConfiguration;
    internal static HammerLayout CurrentLayout => EffectiveLayout.Layout;
    internal static string LayoutPieceName(Piece piece) => GetPrefabName(piece.gameObject);
    internal static string LayoutToolName(PieceTable table) => GetFriendlyPieceTableName(table);

    private static AutomaticHammerLayout? automaticLayout;

    private static IReadOnlyList<GameObject> OriginalLayoutPieces(PieceTable table) =>
        PieceTableOrderBaselines.TryGetValue(table, out var original) ? original : table.m_pieces ?? new List<GameObject>();

    private static Piece.UsageTagFlags OriginalLayoutUsage(GameObject prefab, Piece piece) =>
        PieceUsageMoveBaselines.TryGetValue(prefab, out var original) ? original : piece.m_usage;

    private static bool RestrictedToolName(string name) =>
        name.IndexOf("admin", StringComparison.OrdinalIgnoreCase) >= 0 ||
        name.IndexOf("debug", StringComparison.OrdinalIgnoreCase) >= 0 ||
        name.IndexOf("cheat", StringComparison.OrdinalIgnoreCase) >= 0;

    // Only ObjectDB items can nominate a public build tool. A loose PieceTable or an
    // admin-only IPieceList is not a source. Check table identity as tools can share one.
    private static List<(string Name, PieceTable Table)> FindAutomaticHammerSources()
    {
        var db = ObjectDB.instance;
        var registered = db.m_items.Where(p => p).Select(p => p.GetComponent<ItemDrop>())
            .Where(item => item && item.m_itemData?.m_shared?.m_buildPieces).ToList();
        var craftable = RecipeOverrideManager.GetRegisteredCraftableItemNames();
        var sources = new List<(string Name, PieceTable Table)>();
        foreach (var owners in registered.GroupBy(item => item.m_itemData.m_shared.m_buildPieces))
        {
            var table = owners.Key;
            if (table.m_hideAdvancedMenu || !table.m_canRemovePieces || table.m_canRemoveFeasts ||
                table.m_skill is not (Skills.SkillType.None or Skills.SkillType.Crafting) ||
                RestrictedToolName(table.name) || PieceTableAliases.Values.Contains(table.name, StringComparer.OrdinalIgnoreCase)) continue;
            if (owners.Count() != 1) continue;
            var item = owners.First();
            string name = GetPrefabName(item.gameObject);
            var data = item.m_itemData.m_shared;
            if (PieceTableAliases.ContainsKey(name) || IsIgnoredPieceTableName(name) || IsIgnoredPieceTableName(table.name) ||
                RestrictedToolName(name) || RestrictedToolName(data.m_name ?? "") || !string.IsNullOrEmpty(data.m_dlc) ||
                data.m_itemType != ItemDrop.ItemData.ItemType.Tool || !craftable.Contains(name)) continue;
            sources.Add((name, table));
        }
        return sources.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    private sealed class AutomaticHammerLayout
    {
        internal readonly List<PendingPieceCategoryMove> Groups = new();
        internal AutomaticHammerLayout(List<(string Name, PieceTable Table)> tools)
        {
            var hammer = GetHammerPieceTable();
            if (!hammer || tools.Count == 0) return;
            var targetCategories = new Dictionary<string, Piece.PieceCategory>(StringComparer.Ordinal);
            var baseline = PieceCategoryReferenceBaselines.TryGetValue(hammer!, out var captured)
                ? captured : PieceCategoryReferenceBaseline.From(hammer!);
            for (int i = 0; i < baseline.Categories.Count; i++)
            {
                var c = baseline.Categories[i];
                string name = GetPieceCategoryReferenceName(c, i < baseline.Labels.Count ? baseline.Labels[i] : "");
                if (!targetCategories.ContainsKey(name)) targetCategories.Add(name, c);
            }
            foreach (var p in OriginalLayoutPieces(hammer!))
            {
                if (!p || !p.TryGetComponent<Piece>(out var piece)) continue;
                var c = GetReferencePieceCategory(p, piece);
                string name = GetPieceCategoryReferenceName(c, "");
                if (!targetCategories.ContainsKey(name)) targetCategories.Add(name, c);
            }

            foreach (var (_, source) in tools)
            {
                var pieces = OriginalLayoutPieces(source).Where(p => p).Select(p => p.GetComponent<Piece>())
                    .Where(p => p && !p.m_repairPiece && !p.m_removePiece && !RestrictedToolName(p.name));
                foreach (var group in pieces.GroupBy(p => GetReferencePieceCategory(p.gameObject, p)))
                {
                    var category = group.Key;
                    if (category is Piece.PieceCategory.All or Piece.PieceCategory.Max || IsOwnerManagedHomesteadCategory(category)) continue;
                    string key = GetPieceCategoryReferenceName(category, "");
                    if (key.Length == 0 || IsIgnoredCategoryName(key) || RestrictedToolName(key)) continue;
                    if (!targetCategories.TryGetValue(key, out var target)) targetCategories.Add(key, target = category);
                    var move = new PendingPieceCategoryMove(hammer!, source, key, "Auto Merge Mod Hammers")
                    {
                        ImportCategory = category, AutomaticTarget = target,
                        AutomaticMembers = group.Select(p => p.gameObject).ToList()
                    };
                    Groups.Add(move);
                }
            }
        }

        internal List<PendingPieceCategoryMove> UnclaimedGroups(IReadOnlyList<PendingPieceCategoryMove> manual) =>
            Groups.Where(group => !manual.Any(m => m.Source == group.Source &&
                (m.CategoryName.Length == 0 || m.CategoryName == group.CategoryName))).ToList();
    }

    private static bool layoutProvidersReady, layoutApplyDeferred;
    private static PieceManagerUsageTags? usageTags;

    internal static PieceManagerUsageTags? GetUsageTags()
    {
        if (!layoutProvidersReady) return null;
        usageTags ??= new PieceManagerUsageTags();
        usageTags.Refresh();
        return usageTags;
    }

    internal static IEnumerator FinishLayoutStartup(Game world)
    {
        // Jotunn consumers such as MoreGates complete tool registration and remove
        // disabled prefabs in their first Update after OnPiecesRegistered.
        yield return null;
        if (!world || world != Game.instance || DataForgeWorldLifecycle.IsShuttingDown) yield break;
        layoutProvidersReady = true;
        if (layoutApplyDeferred)
        {
            layoutApplyDeferred = false;
            DataForgeLifecycleStep.Run("registered hammer layout apply", ApplyCurrentConfiguration);
        }
        DataForgeLifecycleStep.Run("registered hammer layout reference", WritePieceCategoryReferenceArtifact);
    }

    private const string HammerLayoutOn = "hammerLayout.on.yml";
    private const string HammerLayoutOff = "hammerLayout.off.yml";
    private static string LayoutFileName(bool merge) => merge ? HammerLayoutOn : HammerLayoutOff;

    private static void ExpandLayoutImports(PieceCategoryConfiguration configuration, List<PieceCategoryMoveRule> moves)
    {
        foreach (var pair in configuration.Layout.Tools)
        foreach (string name in pair.Value.Imports)
            moves.Add(new PieceCategoryMoveRule(pair.Key, name, "", LayoutFileName(configuration.AutoMerge)));
    }

    // Expand only after restoring pre-DataForge membership and discovering source categories.
    private delegate bool CategoryResolver(PieceTable table, string name, out Piece.PieceCategory category);
    private static List<PendingPieceCategoryMove> ExpandImportCategories(List<PendingPieceCategoryMove> rules,
        Func<PieceTable, IEnumerable<GameObject>>? membership = null, Func<GameObject, Piece, Piece.PieceCategory>? categoryOf = null,
        CategoryResolver? resolve = null, Func<Piece.PieceCategory, string, string>? nameOf = null)
    {
        resolve ??= TryResolvePieceTableCategory;
        var result = rules.Where(r => r.CategoryName.Length != 0).ToList();
        foreach (var rule in rules.Where(r => r.CategoryName.Length == 0))
        {
            var handled = new HashSet<Piece.PieceCategory>();
            foreach (var explicitMove in result.Where(r => r.Source == rule.Source && !r.ImportCategory.HasValue))
                if (resolve(rule.Source, explicitMove.CategoryName, out var exact)) handled.Add(exact);
            foreach (var prefab in membership?.Invoke(rule.Source) ?? rule.Source.m_pieces ?? Enumerable.Empty<GameObject>())
            {
                var p = prefab ? prefab.GetComponent<Piece>() : null;
                if (!p || p!.m_repairPiece || p.m_removePiece) continue;
                var id = categoryOf?.Invoke(prefab!, p) ?? p.m_category;
                if (id is Piece.PieceCategory.All or Piece.PieceCategory.Max || IsOwnerManagedHomesteadCategory(id)) continue;
                string category = nameOf?.Invoke(id, "") ?? GetPieceCategoryReferenceName(id, "");
                if (category.Length == 0 || IsIgnoredCategoryName(category) ||
                    !handled.Add(id)) continue;
                result.Add(new PendingPieceCategoryMove(rule.Target, rule.Source, category, rule.LogContext) { ImportCategory = id });
            }
        }
        return result;
    }

    internal static readonly Dictionary<string, string> NativeLayoutTokens =
        typeof(Piece.UsageTagFlags).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.GetCustomAttribute<DisplayNameAttribute>() != null)
            .ToDictionary(f => f.Name, f => f.GetCustomAttribute<DisplayNameAttribute>().DisplayName, StringComparer.Ordinal);

    // No BuildUi or local-player dependency. Query provider registries only while building an artifact.
    private static HashSet<string>? knownLayoutRows;
    internal static bool IsRegisteredLayoutRow(string id)
    {
        if (knownLayoutRows == null) _ = new LayoutReferenceTags();
        return knownLayoutRows!.Contains(id);
    }

    private sealed class LayoutReferenceTags
    {
        private readonly List<(string Id, int Mask, string Label)> bits = new();
        private readonly Dictionary<Piece.PieceCategory, string> jotunn = new();
        private readonly PieceManagerUsageTags? external = GetUsageTags();

        internal LayoutReferenceTags()
        {
            foreach (var kv in NativeLayoutTokens)
                bits.Add((kv.Key, (int)Enum.Parse(typeof(Piece.UsageTagFlags), kv.Key), kv.Value));
            if (external != null)
                foreach (var tag in external.Tags) bits.Add((tag.Id, tag.Mask, tag.Id));
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var jt = asm.GetType("Jotunn.Managers.PieceManager");
                    if (jt == null) continue;
                    object? owner = AccessTools.Property(jt, "Instance")?.GetValue(null);
                    if (owner == null || AccessTools.Field(jt, "PieceCategories")?.GetValue(owner) is not IDictionary categories ||
                        AccessTools.Method(jt, "GetCategoryToken", new[] { typeof(string) }) is not MethodInfo getToken) continue;
                    foreach (DictionaryEntry entry in categories)
                        if (entry.Key is string name && entry.Value is Piece.PieceCategory category &&
                            getToken.Invoke(owner, new object[] { name }) is string tokenName)
                            jotunn[category] = "$" + tokenName;
                }
                catch (Exception e) { DataForgePlugin.Log.LogDebug($"Optional menu tag lookup ({asm.GetName().Name}): {e.Message}"); }
            }
            knownLayoutRows = new HashSet<string>(bits.Select(b => b.Id).Concat(jotunn.Values), StringComparer.Ordinal);
        }

        internal void AddReferenceTabs(HammerLayout.Tool tool, IReadOnlyList<GameObject> prefabs,
            Dictionary<GameObject, (Piece.PieceCategory Category, Piece.UsageTagFlags Usage)>? projected = null)
        {
            tool.HasTabs = true;
            var rows = new Dictionary<string, HammerLayout.Tab>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prefab in prefabs)
            {
                var p = prefab ? prefab.GetComponent<Piece>() : null;
                if (!p || p!.m_repairPiece || p.m_removePiece) continue;
                string name = GetPrefabName(prefab!);
                if (!names.Add(name)) continue;
                var c = GetReferencePieceCategory(prefab, p);
                var mask = OriginalLayoutUsage(prefab!, p);
                if (projected != null && projected.TryGetValue(prefab!, out var values)) (c, mask) = values;
                var matched = new HashSet<string>(StringComparer.Ordinal);
                void Add(string id, string label)
                {
                    if (!matched.Add(id)) return;
                    if (!rows.TryGetValue(id, out var row)) rows.Add(id, row = new HammerLayout.Tab(id) { Label = label });
                    row.Pieces.Add(name);
                }
                foreach (var bit in bits)
                {
                    if (((int)mask & bit.Mask) == 0) continue;
                    if (external != null && external.Collisions.ContainsKey(bit.Id) &&
                        external.RegisteredRow(prefab!, bit.Mask) is string ownerRow && ownerRow != bit.Id) continue;
                    Add(bit.Id, bit.Label);
                }
                if (jotunn.TryGetValue(c, out string tag)) Add(tag, tag);
                // A tagless piece is still in Show All; keep it discoverable without synthesizing a category.
                if (matched.Count == 0) tool.Unfiltered.Add(name);
            }
            foreach (string id in bits.Select(b => b.Id).Concat(jotunn.Values).Distinct())
                if (rows.TryGetValue(id, out var row)) tool.Tabs.Add(row);
        }
    }
}
