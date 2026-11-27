using System;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;

namespace DataForge;

internal static class SearsCatalogCompatibility
{
    internal const string PluginGuid = "redseiko.valheim.searscatalog";
    private static Action? reset;
    private static ConfigEntry<bool>? modEnabled;
    private static PropertyInfo? pieceGrid;
    internal static bool SearchAvailable => reset != null;
    internal static bool Installed { get; private set; }

    internal static void Initialize()
    {
        reset = null;
        Installed = Chainloader.PluginInfos.TryGetValue(PluginGuid, out var plugin);
        if (!Installed) return;
        var instance = plugin.Instance;
        if (!instance) return;
        var assembly = instance.GetType().Assembly;
        instance.Config.TryGetEntry("_Global", "isModEnabled", out modEnabled);
        pieceGrid = assembly.GetType("SearsCatalog.BuildUiController")?
            .GetProperty("PieceGridView", BindingFlags.Static | BindingFlags.Public);
        try
        {
            var type = assembly.GetType("SearsCatalog.PieceSearchFilter");
            var method = type?.GetMethod("ResetSearch", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            if (method == null || method.ReturnType != typeof(void))
                throw new MissingMethodException("SearsCatalog.PieceSearchFilter", "ResetSearch()");
            reset = (Action)method.CreateDelegate(typeof(Action));
        }
        catch (Exception ex)
        {
            DataForgePlugin.Log.LogWarning($"Could not enable SearsCatalog search refresh: {ex.GetBaseException().Message}");
        }
    }

    // Bound once per open menu. Only the live renderer may change pooled cell geometry.
    internal sealed class PanelGrid
    {
        private readonly object renderer;
        private readonly Func<Vector2, object> setSize;
        private readonly Action updatePool;
        private readonly Func<Vector2> itemSize;
        private readonly Func<Vector2> stepSize;
        private readonly Func<Vector2> itemSpacing;
        private readonly Func<RectOffset> padding;
        private readonly Action<float> setPadding;
        private readonly RectTransform content;
        internal readonly Vector2 OriginalSize;
        internal float RowHeight => stepSize().y;
        internal float ColumnSpacing => itemSpacing().x;
        internal int HorizontalPadding => padding().horizontal;
        private readonly float originalPadding;

        private PanelGrid(object grid, ScrollRect scroll)
        {
            var type = grid.GetType();
            var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            if (!ReferenceEquals(type.GetProperty("ScrollRect", flags)?.GetValue(grid), scroll))
                throw new InvalidOperationException("Unexpected SearsCatalog scroll view");
            renderer = grid;
            T Bind<T>(MethodInfo? method) where T : Delegate =>
                (T)(method ?? throw new MissingMethodException(type.FullName, typeof(T).Name)).CreateDelegate(typeof(T), grid);
            itemSize = Bind<Func<Vector2>>(type.GetProperty("ItemSize", flags)?.GetGetMethod());
            stepSize = Bind<Func<Vector2>>(type.GetProperty("StepSize", flags)?.GetGetMethod());
            itemSpacing = Bind<Func<Vector2>>(type.GetProperty("ItemSpacing", flags)?.GetGetMethod());
            padding = Bind<Func<RectOffset>>(type.GetProperty("Padding", flags)?.GetGetMethod());
            var scrollPadding = type.GetProperty("ScrollPadding", flags);
            setPadding = Bind<Action<float>>(scrollPadding?.GetSetMethod());
            setSize = Bind<Func<Vector2, object>>(type.GetMethod("SetItemSize", flags, null, new[] { typeof(Vector2) }, null));
            updatePool = Bind<Action>(type.GetMethod("UpdatePoolSize", flags, null, Type.EmptyTypes, null));
            OriginalSize = itemSize();
            originalPadding = (float)scrollPadding!.GetValue(grid);
            content = scroll.content;
        }

        internal static bool TryBind(ScrollRect scroll, out PanelGrid? pool)
        {
            pool = null;
            if (!Installed || modEnabled?.Value == false) return true;
            try
            {
                object? grid = pieceGrid?.GetValue(null);
                if (grid == null) return false;
                pool = new PanelGrid(grid, scroll);
                return true;
            }
            catch (Exception ex)
            {
                DataForgePlugin.Log.LogWarning($"Cannot bind the SearsCatalog build panel: {ex.GetBaseException().Message}");
                return false;
            }
        }

        internal void Reflow(Vector2 size, bool viewportChanged, bool restore = false)
        {
            if (restore && !ReferenceEquals(renderer, pieceGrid?.GetValue(null))) return;
            if (itemSize() != size)
            {
                setSize(size);
                // SetItemSize updates positions and future buttons. Existing pool members keep their old rect.
                for (int i = 0; i < content.childCount; ++i)
                {
                    var child = (RectTransform)content.GetChild(i);
                    if (child.TryGetComponent<BuildUiPieceButton>(out _)) child.sizeDelta = size;
                }
            }
            else if (viewportChanged) updatePool();
            setPadding(restore ? originalPadding : RowHeight);
        }
    }

    internal static bool InvalidateSearch()
    {
        if (reset == null) return false;
        try
        {
            reset();
            return true;
        }
        catch (Exception ex)
        {
            reset = null;
            DataForgePlugin.Log.LogWarning($"Disabling SearsCatalog search refresh: {ex.GetBaseException().Message}");
            return false;
        }
    }
}
