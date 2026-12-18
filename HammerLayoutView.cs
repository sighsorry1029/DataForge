using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ComfortTabPosition = DataForge.DataForgePlugin.ComfortTabPosition;

namespace DataForge;

// The provider still builds its own rows (including Jotunn category rows) and filters.
// A projection is installed only in the existing Categories slot, never in favorites or admin lists.
internal sealed class HammerLayoutView : IPieceList
{
    private readonly ByUsagePieceList native;
    private readonly List<Row> rows = new();
    private readonly Dictionary<int, Row> byId = new();
    private readonly Dictionary<string, int> viewIds = new(StringComparer.Ordinal);
    private bool active;
    internal const int ComfortTagId = -9;
    private ComfortTabPosition comfortTab = ComfortTabPosition.Off;
    private PieceManagerUsageTags? external;
    private int nextId = -11; // -1 is Show All; -10 opens the vanilla favorites popup.
    private sealed class Row
    {
        internal string Key = "", Label = "";
        internal int? NativeId;
        internal int Id;
        internal int CollisionMask;
        internal HammerLayout.Tab? Rule;
    }

    private HammerLayoutView(ByUsagePieceList native) => this.native = native;
    public string DisplayName => native.DisplayName;
    public bool ShowTags => native.ShowTags;
    public bool CanCustomizeTags => native.CanCustomizeTags;
    public int TagSeparatorIndex => native.TagSeparatorIndex;
    private int RowCount => active ? rows.Count : native.TagCount;
    public int TagCount => RowCount + (comfortTab == ComfortTabPosition.Off ? 0 : 1);

    // The virtual row has no index in the native or configured layout.
    private int RowIndex(int index) => comfortTab switch
    {
        ComfortTabPosition.Top => index - 1,
        ComfortTabPosition.Bottom when index == RowCount => -1,
        _ => index
    };

    public int GetTagIdByIndex(int index)
    {
        index = RowIndex(index);
        if (index == -1) return ComfortTagId;
        return active ? rows[index].Id : native.GetTagIdByIndex(index);
    }

    public string GetTagDisplayName(int index)
    {
        index = RowIndex(index);
        if (index == -1) return "$se_rested_comfort";
        return active ? rows[index].Label : native.GetTagDisplayName(index);
    }

    private static readonly Dictionary<string, string> IdByToken =
        PieceOverrideManager.NativeLayoutTokens.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);

    public void UpdateAvailableTags(PieceTable table)
    {
        native.UpdateAvailableTags(table);
        rows.Clear();
        byId.Clear();
        active = false;
        external = null;
        // A local view of Show All. It owns no usage bit or editable layout row.
        List<Piece>? all = null;
        List<Piece> ShowAll()
        {
            if (all != null) return all;
            all = new List<Piece>();
            native.GetAvailablePiecesWithTag(-1, table, all);
            return all;
        }
        comfortTab = DataForgePlugin.ComfortTab;
        if (comfortTab != ComfortTabPosition.Off && !ShowAll().Exists(IsComfortPiece))
            comfortTab = ComfortTabPosition.Off;
        if (!DataForgePlugin.PieceOverridesEnabled) return;
        var tool = Rules(table);
        external = PieceOverrideManager.GetUsageTags();
        if (tool == null && external?.Collisions.Count is not > 0) return;

        var remaining = new List<Row>();
        for (int i = 0; i < native.TagCount; ++i)
        {
            var label = native.GetTagDisplayName(i);
            remaining.Add(new Row { Key = IdByToken.TryGetValue(label, out var id) ? id : label,
                Label = label, NativeId = native.GetTagIdByIndex(i) });
        }
        var ambiguous = new HashSet<string>(remaining.GroupBy(r => r.Key).Where(g => g.Count() > 1).Select(g => g.Key));
        foreach (var row in remaining)
            if (external != null && !ambiguous.Contains(row.Key)) external.Collisions.TryGetValue(row.Key, out row.CollisionMask);
        bool hasCollision = remaining.Any(r => r.CollisionMask != 0);
        if (tool != null)
        {
            var names = new HashSet<string>(ShowAll().Where(Ordinary).Select(PieceOverrideManager.LayoutPieceName), StringComparer.Ordinal);
            foreach (var tab in tool.Tabs)
            {
                if (!tab.Pieces.Any(names.Contains)) continue;
                var row = remaining.Find(r => r.Key == tab.Id) ?? new Row { Key = tab.Id, Label = tab.Id };
                row.Rule = tab;
                row.Label = tab.Label ?? row.Label;
                AddRow(row, ambiguous);
            }
            // Additional filters supplied directly by another BuildUi patch have no
            // registration to export. Keep them under that provider’s control.
            foreach (var row in remaining)
                if (row.Rule == null && !PieceOverrideManager.IsRegisteredLayoutRow(row.Key))
                    AddRow(row, ambiguous);
            active = true;
            return;
        }
        if (!hasCollision) return;

        if (hasCollision && external != null)
        {
            foreach (var collision in external.Collisions)
            {
                // Only reconstruct a missing row when the provider exposes this bit
                // on this tool and a currently available piece proves its registration.
                if (remaining.Exists(r => r.Key == collision.Key) ||
                    !remaining.Exists(r => r.NativeId.HasValue && r.CollisionMask == collision.Value)) continue;
                if (ShowAll().Any(p => Ordinary(p) && ((int)p.m_usage & collision.Value) != 0 &&
                        external.RegisteredRow(p.gameObject, collision.Value) == collision.Key))
                    remaining.Add(new Row { Key = collision.Key, Label = collision.Key, CollisionMask = collision.Value });
            }
        }
        var scratch = new List<Piece>();
        foreach (var row in remaining)
        {
            if (row.CollisionMask != 0)
            {
                scratch.Clear();
                ReadBase(row, table, scratch);
                if (!scratch.Any(Ordinary)) continue;
            }
            AddRow(row, ambiguous);
        }
        active = true;
    }

    private void AddRow(Row row, HashSet<string> ambiguous)
    {
        string key = ambiguous.Contains(row.Key) ? row.Key + "#" + row.NativeId : row.Key;
        if (row.NativeId.HasValue && PieceOverrideManager.NativeLayoutTokens.ContainsKey(key))
            row.Id = row.NativeId.Value;
        else if (!viewIds.TryGetValue(key, out row.Id))
            viewIds[key] = row.Id = nextId--;
        if (byId.ContainsKey(row.Id)) return;
        rows.Add(row);
        byId.Add(row.Id, row);
    }

    private static bool Ordinary(Piece p) => p && !p.m_repairPiece && !p.m_removePiece;
    private static bool IsComfortPiece(Piece p) => Ordinary(p) && p.m_comfort > 0 &&
        !VeiledRecipesSoftCompat.ShouldMaskPiece(Player.m_localPlayer, p);

    private static HammerLayout.Tool? Rules(PieceTable table) =>
        PieceOverrideManager.CurrentLayout.Tools.Count > 0 &&
        PieceOverrideManager.CurrentLayout.Tools.TryGetValue(PieceOverrideManager.LayoutToolName(table), out var tool) &&
        tool.HasTabs ? tool : null;

    private void ReadBase(Row row, PieceTable table, List<Piece> pieces)
    {
        native.GetAvailablePiecesWithTag(row.NativeId ?? -1, table, pieces);
        if (row.CollisionMask == 0) return;
        pieces.RemoveAll(p =>
        {
            if (!Ordinary(p)) return false;
            string? owner = ((int)p.m_usage & row.CollisionMask) != 0
                ? external!.RegisteredRow(p.gameObject, row.CollisionMask) : null;
            return owner != null ? owner != row.Key : !row.NativeId.HasValue;
        });
    }

    public void GetAvailablePiecesWithTag(int tagId, PieceTable table, IList<Piece> resultOut)
    {
        if (tagId == ComfortTagId)
        {
            if (comfortTab == ComfortTabPosition.Off) return;
            var pieces = new List<Piece>();
            native.GetAvailablePiecesWithTag(-1, table, pieces);
            foreach (var p in pieces)
                if (p && !Ordinary(p)) resultOut.Add(p);
            foreach (var p in pieces.Where(IsComfortPiece).OrderBy(p => p.m_comfortGroup).ThenByDescending(p => p.m_comfort))
                resultOut.Add(p);
            return;
        }
        if (!active || tagId == -1)
        {
            int start = resultOut.Count;
            native.GetAvailablePiecesWithTag(tagId, table, resultOut);
            // Simple tools skip UpdateAvailableTags, so rows may still belong to the previous tool.
            if (active && !table.m_hideAdvancedMenu && rows.Exists(r => r.Rule != null))
                OrderShowAll(resultOut, start);
            return;
        }
        if (!byId.TryGetValue(tagId, out var row)) return;
        if (row.Rule == null)
        {
            if (row.CollisionMask == 0) native.GetAvailablePiecesWithTag(row.NativeId!.Value, table, resultOut);
            else
            {
                var corrected = new List<Piece>();
                ReadBase(row, table, corrected);
                foreach (var p in corrected) resultOut.Add(p);
            }
            return;
        }
        var all = new List<Piece>();
        native.GetAvailablePiecesWithTag(-1, table, all);
        var eligible = new Dictionary<string, Piece>(StringComparer.Ordinal);
        foreach (var p in all)
        {
            if (!p) continue;
            if (Ordinary(p)) eligible[PieceOverrideManager.LayoutPieceName(p)] = p;
            else resultOut.Add(p);
        }
        foreach (var name in row.Rule.Pieces)
            if (eligible.TryGetValue(name, out var piece)) resultOut.Add(piece);
    }

    private void OrderShowAll(IList<Piece> pieces, int start)
    {
        // Only reorder the provider's available pieces. Keep special tools in their original slots.
        var remaining = new List<Piece?>(pieces.Count - start);
        var indices = new Dictionary<string, int>(pieces.Count - start, StringComparer.Ordinal);
        for (int i = start; i < pieces.Count; ++i)
        {
            var piece = pieces[i];
            if (!Ordinary(piece)) continue;
            indices[PieceOverrideManager.LayoutPieceName(piece)] = remaining.Count;
            remaining.Add(piece);
        }

        int next = start;
        void Place(Piece piece)
        {
            while (!Ordinary(pieces[next])) ++next;
            pieces[next++] = piece;
        }

        foreach (var row in rows)
        {
            if (row.Rule == null) continue;
            foreach (var name in row.Rule.Pieces)
            {
                if (!indices.TryGetValue(name, out int index) || remaining[index] is not { } piece) continue;
                Place(piece);
                remaining[index] = null; // The first tab containing this piece wins.
            }
        }
        foreach (var piece in remaining)
            if (piece != null) Place(piece);
    }

    // Infinity Hammer decorates Categories during Awake. Its outer lists own its
    // special hammer and pinned tools, and delegate ordinary Hammer rows to this slot.
    [HarmonyPatch(typeof(BuildUi), "Awake")]
    private static class BeforeInfinityHammer
    {
        [HarmonyPostfix, HarmonyBefore("infinity_hammer")]
        private static void Postfix(MethodBase __originalMethod, List<IPieceList> ___m_pieceLists)
        {
            if (___m_pieceLists.Count == 0 || ___m_pieceLists[0].GetType() != typeof(ByUsagePieceList)) return;
            var postfixes = Harmony.GetPatchInfo(__originalMethod)?.Postfixes;
            if (postfixes?.Any(p => p.owner == "infinity_hammer" &&
                p.PatchMethod.DeclaringType?.FullName == "InfinityHammer.DeepNorthBuildMenu" &&
                p.PatchMethod.Name == "InstallPieceList") == true)
                ___m_pieceLists[0] = new HammerLayoutView((ByUsagePieceList)___m_pieceLists[0]);
        }
    }

    [HarmonyPatch(typeof(BuildUi), "UpdateTagButtons")]
    private static class Install
    {
        [HarmonyPrefix, HarmonyPriority(Priority.Last)]
        private static void Prefix(List<IPieceList> ___m_pieceLists, int ___m_currentPieceList, PieceTable ___m_currentBuildTool)
        {
            var list = ___m_pieceLists[___m_currentPieceList];
            if (list is not HammerLayoutView && list.GetType() != typeof(ByUsagePieceList)) return;
            bool enabled = ___m_currentBuildTool && (DataForgePlugin.ComfortTab != ComfortTabPosition.Off ||
                (DataForgePlugin.PieceOverridesEnabled &&
                    (Rules(___m_currentBuildTool) != null || PieceOverrideManager.GetUsageTags()?.Collisions.Count > 0)));
            if (enabled && list is ByUsagePieceList original)
                ___m_pieceLists[___m_currentPieceList] = new HammerLayoutView(original);
            else if (!enabled && list is HammerLayoutView view)
                ___m_pieceLists[___m_currentPieceList] = view.native;
        }
    }

    private static readonly Action<BuildUi, bool> Refresh = AccessTools.MethodDelegate<Action<BuildUi, bool>>(
        AccessTools.DeclaredMethod(typeof(BuildUi), "UpdateTagButtons", new[] { typeof(bool) }));
    internal static void RefreshOpenMenu()
    {
        var ui = Hud.instance ? Hud.instance.m_buildUi : null;
        if (ui && ui!.gameObject.activeInHierarchy && Player.m_localPlayer && Player.m_localPlayer.GetBuildTool()) Refresh(ui, true);
    }
}
