using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using PrefabComparer = DataForge.PieceOverrideManager.ReferenceComparer<UnityEngine.GameObject>;

namespace DataForge;

// Embedded PieceManagers can allocate the same usage bit in independent registries.
// Registration identifies the namespace of a piece's bits. Neither its name nor
// its current build table identifies the mod that registered it.
internal sealed class PieceManagerUsageTags
{
    private sealed class Provider
    {
        internal readonly IDictionary<string, Piece.UsageTagFlags> Tags;
        internal readonly Func<string, string> Token;
        internal readonly IList? Registrations;
        internal readonly FieldInfo? Prefab;
        internal readonly Dictionary<int, string?> ByMask = new();
        internal int TagCount = -1, PieceCount = -1;

        internal Provider(IDictionary<string, Piece.UsageTagFlags> tags, MethodInfo token, Type? buildPiece)
        {
            Tags = tags;
            Token = (Func<string, string>)token.CreateDelegate(typeof(Func<string, string>));
            if (buildPiece == null) return;
            Registrations = AccessTools.DeclaredField(buildPiece, "registeredPieces")?.GetValue(null) as IList;
            Prefab = AccessTools.DeclaredField(buildPiece, "Prefab");
        }
    }

    private List<Provider>? providers;
    private readonly Dictionary<GameObject, Provider?> owners = new(PrefabComparer.Instance);
    private readonly Dictionary<GameObject, GameObject> replacementOrigins = new(PrefabComparer.Instance);
    internal readonly List<(string Id, int Mask)> Tags = new();
    internal readonly Dictionary<string, int> Collisions = new(StringComparer.Ordinal);

    private static List<Provider> FindProviders()
    {
        const BindingFlags registryFlags = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var found = new List<Provider>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var manager = assembly.GetType("PieceManager.PiecePrefabManager");
                if (manager == null || manager.GetField("CustomUsageTags", registryFlags)?.GetValue(null)
                        is not IDictionary<string, Piece.UsageTagFlags> tags) continue;
                var token = AccessTools.DeclaredMethod(manager, "GetCategoryToken", new[] { typeof(string) });
                if (token == null || !token.IsStatic || token.ReturnType != typeof(string)) continue;
                found.Add(new Provider(tags, token, assembly.GetType("PieceManager.BuildPiece")));
            }
            catch (Exception ex) { DataForgePlugin.Log.LogDebug($"Optional usage registry ({assembly.GetName().Name}): {ex.Message}"); }
        }
        return found;
    }

    internal void Refresh()
    {
        // These registries append new names and BuildPiece instances. Revisit them
        // at a menu rebuild or reference export, never for each displayed icon.
        providers ??= FindProviders();
        if (!providers.Exists(p => p.Tags.Count != p.TagCount || (p.Registrations?.Count ?? 0) != p.PieceCount)) return;
        Tags.Clear();
        Collisions.Clear();
        owners.Clear();
        foreach (var p in providers)
        {
            p.ByMask.Clear();
            p.TagCount = p.Tags.Count;
            p.PieceCount = p.Registrations?.Count ?? 0;
            try
            {
                var entries = p.Tags.Where(tag => tag.Value != 0)
                    .Select(tag => (Id: "$" + p.Token(tag.Key), Mask: (int)tag.Value)).ToList();
                Tags.AddRange(entries);
                foreach (var (id, mask) in entries)
                {
                    if (!p.ByMask.TryGetValue(mask, out var previous)) p.ByMask.Add(mask, id);
                    else if (previous != id) p.ByMask[mask] = null;
                }
            }
            catch (Exception ex) { DataForgePlugin.Log.LogDebug($"Optional usage token lookup: {ex.Message}"); }
        }

        var ambiguousIds = new HashSet<string>(Tags.GroupBy(t => t.Id)
            .Where(g => g.Select(t => t.Mask).Distinct().Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
        foreach (var group in Tags.GroupBy(t => t.Mask))
        {
            int mask = group.Key;
            if ((mask & (mask - 1)) != 0 || Enum.IsDefined(typeof(Piece.UsageTagFlags), mask)) continue;
            var ids = group.Select(t => t.Id).Distinct().ToArray();
            if (ids.Length < 2 || ids.Any(ambiguousIds.Contains)) continue;
            foreach (var id in ids) Collisions.Add(id, mask);
        }
        if (Collisions.Count == 0) return;
        foreach (var p in providers)
        {
            if (p.Registrations == null || p.Prefab?.FieldType != typeof(GameObject) || p.Prefab.IsStatic) continue;
            try
            {
                var prefabs = p.Registrations.Cast<object>().Where(p.Prefab.DeclaringType!.IsInstanceOfType)
                    .Select(p.Prefab.GetValue).OfType<GameObject>().ToList();
                foreach (var prefab in prefabs)
                {
                    if (!owners.TryGetValue(prefab, out var previous)) owners.Add(prefab, p);
                    else if (previous != p) owners[prefab] = null;
                }
            }
            catch (Exception ex) { DataForgePlugin.Log.LogDebug($"Optional build piece registrations: {ex.Message}"); }
        }
    }

    internal void OnPrefabReplaced(GameObject previous, GameObject replacement)
    {
        replacementOrigins[replacement] = replacementOrigins.TryGetValue(previous, out var origin) ? origin : previous;
    }

    // Unknown or multiply registered pieces retain their existing provider rows.
    internal string? RegisteredRow(GameObject prefab, int mask)
    {
        if (!owners.TryGetValue(prefab, out var owner) && replacementOrigins.TryGetValue(prefab, out var origin))
            owners.TryGetValue(origin, out owner);
        return owner != null && owner.ByMask.TryGetValue(mask, out var id) ? id : null;
    }
}
