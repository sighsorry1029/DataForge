using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static DataForge.DataForgePlugin;

namespace DataForge;

// One controller per modern build window. Capture other mods' geometry on open and release it on close.
[HarmonyPatch(typeof(BuildUi), nameof(BuildUi.OpenBuildMenu))]
internal sealed class BuildPanel : MonoBehaviour
{
    internal const int MinColumns = 5;
    internal const int MaxColumns = 20;
    private static readonly Action<BuildUi> ConfigureNavigation = AccessTools.MethodDelegate<Action<BuildUi>>(
        AccessTools.DeclaredMethod(typeof(BuildUi), "ConfigureButtonNavigation", Type.EmptyTypes));
    private static BuildPanel? current;
    private RectTransform window = null!, canvas = null!, controls = null!;
    private BuildUi ui = null!;
    private GridLayoutGroup grid = null!;
    private ScrollRect pieceScroll = null!;
    private float originalScrollSensitivity;
    private ContentSizeFitter? fitter;
    private SearsCatalogCompatibility.PanelGrid? pool;
    private BuildPanelColumnSlider slider = null!;
    private BuildPanelViewport viewportObserver = null!;
    private Vector2 measuredViewport;
    private bool reservedScrollbar;
    private Vector2 originalViewportOffset;
    private TextMeshProUGUI valueLabel = null!;
    private readonly List<GameObject> moveSurfaces = new(3);
    private CanvasGroup resizeAppearance = null!;
    private bool opened, saving, gridEnabled, fitterEnabled, geometryBusy, columnsDirty;
    private Vector2 basePosition, baseSize, baseCell, canvasSize;
    private readonly Vector3[] corners = new Vector3[4];
    private readonly List<GameObject> hiddenGrips = new();
    private Behaviour? foreignMover;
    private int columns;
    private BuildPanelDrag? dragSource;
    private int dragPointer;
    private Vector2 startPoint, startPosition, startSize, resizeRoom;

    [HarmonyPrefix, HarmonyBefore(SearsCatalogCompatibility.PluginGuid, "Azumatt.AAABuildMenu")]
    private static void Prefix(BuildUi __instance)
    {
        if (current && current!.ui == __instance) current.Release();
    }

    [HarmonyPostfix, HarmonyPriority(Priority.Last), HarmonyAfter(SearsCatalogCompatibility.PluginGuid, "Azumatt.AAABuildMenu")]
    private static void Postfix(BuildUi __instance, ScrollRect ___m_pieceScrollRect, ScrollRect ___m_tagListScrollRect,
        RectTransform ___m_tagListContainer)
    {
        if (!__instance.isActiveAndEnabled || !Player.m_localPlayer) return;
        var panel = __instance.transform.Find("bar/SelectionWindow") as RectTransform;
        if (!panel || !___m_pieceScrollRect || !___m_pieceScrollRect.viewport || !___m_pieceScrollRect.content ||
            !___m_pieceScrollRect.content.TryGetComponent(out GridLayoutGroup layout)) return;

        if (!panel!.TryGetComponent(out BuildPanel owner)) owner = panel.gameObject.AddComponent<BuildPanel>();
        try { owner.Open(__instance, panel, ___m_pieceScrollRect, layout, ___m_tagListScrollRect, ___m_tagListContainer); }
        catch (Exception ex)
        {
            owner.Release();
            Log.LogWarning($"Build panel controls could not open: {ex.GetBaseException().Message}");
        }
    }

    private void Open(BuildUi buildUi, RectTransform panel, ScrollRect scroll, GridLayoutGroup layout,
        ScrollRect tagScroll, RectTransform tagList)
    {
        if (!SearsCatalogCompatibility.PanelGrid.TryBind(scroll, out pool)) return;
        var parentCanvas = panel.GetComponentInParent<Canvas>();
        if (!parentCanvas) return;
        ui = buildUi;
        window = panel;
        grid = layout;
        pieceScroll = scroll;
        originalScrollSensitivity = scroll.scrollSensitivity;
        canvas = (RectTransform)parentCanvas.rootCanvas.transform;
        basePosition = window.anchoredPosition;
        baseSize = window.sizeDelta;
        baseCell = pool?.OriginalSize ?? grid.cellSize;
        gridEnabled = grid.enabled;
        fitter = grid.GetComponent<ContentSizeFitter>();
        fitterEnabled = fitter && fitter.enabled;
        current = this;
        opened = true;
        PinTagList(tagList);
        if (!controls) CreateControls(scroll, tagScroll);
        controls!.gameObject.SetActive(true);
        // SearsCatalog disables these vanilla components even when its piece renderer is switched off.
        if (pool == null && SearsCatalogCompatibility.Installed)
        {
            grid.enabled = true;
            if (fitter) fitter!.enabled = true;
        }
        ReserveScrollbarSpace();
        if (SearsCatalogCompatibility.Installed)
        {
            var mover = window.GetComponent("ComfyLib.PanelDragger") as Behaviour;
            if (mover && mover!.enabled) { foreignMover = mover; mover.enabled = false; }
            HideGrip(window, "Resizer", "ComfyLib.PanelResizer");
        }
        HideGrip(window.parent, "AAABuildMenu_Resize", "AAABuildMenu.DelegateGripHandle");
        HideGrip(window.parent, "AAABuildMenu_Move", "AAABuildMenu.DelegateGripHandle");
        PanelPosition.ConfigFile.SettingChanged += SettingsChanged;
        ReadSettings();
    }

    private void ReserveScrollbarSpace()
    {
        var viewport = pieceScroll.viewport;
        var bar = pieceScroll.verticalScrollbar;
        if (!bar || pieceScroll.verticalScrollbarVisibility != ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport ||
            viewport.parent != pieceScroll.transform || bar.transform.parent != pieceScroll.transform) return;
        // Let Unity establish its stretched viewport first. Keep the same lane whether the scrollbar is visible or hidden.
        // Otherwise a barely fitting row can alternately show the bar, shrink the cells and hide the bar again.
        Canvas.ForceUpdateCanvases();
        originalViewportOffset = viewport.offsetMax;
        reservedScrollbar = true;
        pieceScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        viewport.offsetMax = new Vector2(-((RectTransform)bar.transform).rect.width - pieceScroll.verticalScrollbarSpacing, originalViewportOffset.y);
    }

    // The stock search row is centred on the original panel height, the sidebar on its original width.
    private void PinTagList(RectTransform tags)
    {
        PinEdge(tags, 0, 0f);
        if (tags.Find("LayoutGroup") is RectTransform row) PinEdge(row, 1, 1f);
    }

    private readonly List<(RectTransform rect, Vector2 min, Vector2 max, Vector2 position)> anchors = new();
    private void PinEdge(RectTransform rect, int axis, float edge)
    {
        if (rect.anchorMin[axis] != 0.5f || rect.anchorMax[axis] != 0.5f) return;
        var min = rect.anchorMin;
        var max = rect.anchorMax;
        var pos = rect.anchoredPosition;
        anchors.Add((rect, min, max, pos));
        min[axis] = max[axis] = edge;
        rect.anchorMin = min;
        rect.anchorMax = max;
        pos[axis] = (rect.pivot[axis] - edge) * rect.rect.size[axis];
        rect.anchoredPosition = pos;
    }

    private void HideGrip(Transform parent, string name, string behaviour)
    {
        var grip = parent.Find(name);
        if (!grip || !grip.gameObject.activeSelf || !grip.GetComponent(behaviour)) return;
        hiddenGrips.Add(grip.gameObject);
        grip.gameObject.SetActive(false);
    }

    private void SettingsChanged(object sender, SettingChangedEventArgs args)
    {
        if (!opened || saving || args.ChangedSetting.Definition.Section != PanelSection) return;
        if (args.ChangedSetting == MovePanel || args.ChangedSetting == ResizePanel) UpdateHandles();
        else if (args.ChangedSetting == PieceScroll) UpdateScrollDistance();
        else ReadSettings();
    }

    private void UpdateHandles()
    {
        foreach (var surface in moveSurfaces) surface.SetActive(MovePanel.Value.IsOn());
        resizeAppearance.alpha = ResizePanel.Value.IsOn() ? 1f : .45f;
    }

    private void ReadSettings()
    {
        UpdateHandles();
        ApplyGeometry(basePosition + PanelPosition.Value, baseSize + PanelSizeOffset.Value);
        SetColumns(PieceColumns.Value);
        columnsDirty = false;
        Reflow(true, true);
    }

    private void SetColumns(int value)
    {
        columns = value;
        slider.SetValueWithoutNotify(columns);
        valueLabel.text = $"{columns} cols";
    }

    internal void PreviewColumns(float value)
    {
        if (!opened) return;
        int next = Mathf.RoundToInt(value);
        if (columns == next) return;
        SetColumns(next);
        columnsDirty = true;
        Reflow(false, !slider.Pressed);
        if (!slider.Pressed) CommitColumns();
    }

    internal void FinishColumns()
    {
        if (!opened) return;
        ConfigureNavigation(ui);
        CommitColumns();
    }

    private void CommitColumns()
    {
        if (!columnsDirty) return;
        columnsDirty = false;
        saving = true;
        try { PieceColumns.Value = columns; }
        finally { saving = false; }
    }

    internal void BeginDrag(PointerEventData e, BuildPanelDrag source)
    {
        if (!opened || dragSource || e.button != PointerEventData.InputButton.Left ||
            !(source.Resize ? ResizePanel : MovePanel).Value.IsOn() ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)window.parent, e.position, e.pressEventCamera, out startPoint)) return;
        dragSource = source;
        dragPointer = e.pointerId;
        startPosition = window.anchoredPosition;
        startSize = window.sizeDelta;
        if (source.Resize)
        {
            Rect screen = ScreenBounds();
            Vector2 topLeft = (Vector2)window.localPosition + new Vector2(window.rect.xMin, window.rect.yMax);
            resizeRoom = new Vector2(screen.xMax - topLeft.x, topLeft.y - screen.yMin);
        }
    }

    internal void Drag(PointerEventData e, BuildPanelDrag source)
    {
        if (dragSource != source || e.pointerId != dragPointer || e.button != PointerEventData.InputButton.Left ||
            !(source.Resize ? ResizePanel : MovePanel).Value.IsOn() ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)window.parent, e.position, e.pressEventCamera, out var point)) return;
        Vector2 delta = point - startPoint;
        if (!source.Resize) { ApplyGeometry(startPosition + delta, startSize); return; }
        Vector2 size = LimitSize(startSize + new Vector2(delta.x, -delta.y), resizeRoom);
        Vector2 position = startPosition + Vector2.Scale(size - startSize, new Vector2(window.pivot.x, window.pivot.y - 1));
        if (window.sizeDelta == size) return;
        ApplyGeometry(position, size);
        Reflow(true, false);
    }

    internal void EndDrag(BuildPanelDrag source, PointerEventData? e = null)
    {
        if (dragSource != source || (e != null && (e.pointerId != dragPointer || e.button != PointerEventData.InputButton.Left))) return;
        dragSource = null;
        if (source.Resize && opened && ui.isActiveAndEnabled) ConfigureNavigation(ui);
        CommitGeometry();
    }

    private void CommitGeometry()
    {
        saving = true;
        try
        {
            PanelPosition.Value = window.anchoredPosition - basePosition;
            PanelSizeOffset.Value = window.sizeDelta - baseSize;
        }
        finally { saving = false; }
    }

    private Rect ScreenBounds()
    {
        canvas.GetWorldCorners(corners);
        var parent = window.parent;
        Vector2 lo = parent.InverseTransformPoint(corners[0]);
        Vector2 hi = parent.InverseTransformPoint(corners[2]);
        return Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y);
    }

    private Vector2 LimitSize(Vector2 offset, Vector2 room)
    {
        Vector2 stretch = window.rect.size - window.sizeDelta;
        Vector2 size = stretch + offset;
        return new Vector2(Mathf.Clamp(size.x, Mathf.Min(560f, room.x), room.x),
            Mathf.Clamp(size.y, Mathf.Min(300f, room.y), room.y)) - stretch;
    }

    private void ApplyGeometry(Vector2 position, Vector2 size)
    {
        geometryBusy = true;
        try
        {
            canvasSize = canvas.rect.size;
            if (canvasSize.x <= 0 || canvasSize.y <= 0) return;
            Rect screen = ScreenBounds();
            window.sizeDelta = LimitSize(size, screen.size);
            window.anchoredPosition = position;
            Rect rect = window.rect;
            Vector2 lo = (Vector2)window.localPosition + rect.min;
            Vector2 hi = (Vector2)window.localPosition + rect.max;
            window.anchoredPosition += Vector2.Max(Vector2.zero, screen.min - lo) - Vector2.Max(Vector2.zero, hi - screen.max);
        }
        finally { geometryBusy = false; }
    }

    private void OnRectTransformDimensionsChange()
    {
        if (!opened || geometryBusy || !canvas || canvasSize == canvas.rect.size || !controls) return;
        // Canvas callbacks can run inside a layout rebuild. Apply the new bounds once it has finished.
        if (!IsInvoking(nameof(RefreshResolution))) Invoke(nameof(RefreshResolution), 0f);
    }

    private void RefreshResolution() { if (opened) ReadSettings(); }

    internal void ViewportChanged()
    {
        if (opened && !geometryBusy && columns > 0 && pieceScroll.viewport.rect.size != measuredViewport &&
            !IsInvoking(nameof(RefreshViewport))) Invoke(nameof(RefreshViewport), 0f);
    }

    private void RefreshViewport()
    {
        if (opened && pieceScroll.viewport.rect.size != measuredViewport) Reflow(true, true);
    }

    private void Reflow(bool viewportChanged, bool navigation)
    {
        if (viewportChanged) Canvas.ForceUpdateCanvases();
        measuredViewport = pieceScroll.viewport.rect.size;
        float width = pool != null ? measuredViewport.x : pieceScroll.content.rect.width;
        float spacing = pool?.ColumnSpacing ?? grid.spacing.x;
        float span = width - (pool?.HorizontalPadding ?? grid.padding.horizontal) + spacing;
        float side = span / columns - spacing;
        if (side <= 0f) return;
        // The pooled renderer floors span / pitch. A rounded-up pitch would wrap the last cell.
        if (span / (side + spacing) < columns) side -= (side + spacing) * 0.000001f;
        Vector2 cell = new(side, side);
        if (pool != null) pool.Reflow(cell, viewportChanged);
        else if (grid.cellSize != cell) grid.cellSize = cell;
        UpdateScrollDistance();
        if (navigation) ConfigureNavigation(ui);
    }

    private void UpdateScrollDistance()
    {
        var mode = PieceScroll.Value;
        var module = EventSystem.current ? EventSystem.current.currentInputModule : null;
        if (mode == PieceScrollMode.Vanilla || !module)
        {
            pieceScroll.scrollSensitivity = originalScrollSensitivity;
            return;
        }

        float distance = mode == PieceScrollMode.Page
            ? (pieceScroll.viewport ? pieceScroll.viewport : (RectTransform)pieceScroll.transform).rect.height
            : pool?.RowHeight ?? (grid.cellSize.y + grid.spacing.y);
        // ScrollRect multiplies the raw event delta. Input modules may send several units per wheel notch.
        pieceScroll.scrollSensitivity = distance * module!.ConvertPointerEventScrollDeltaToTicks(Vector2.up).y;
    }

    private void OnDisable() => Release();

    private void Release()
    {
        if (!opened) return;
        opened = false;
        CancelInvoke(nameof(RefreshResolution));
        CancelInvoke(nameof(RefreshViewport));
        PanelPosition.ConfigFile.SettingChanged -= SettingsChanged;
        if (pieceScroll) pieceScroll.scrollSensitivity = originalScrollSensitivity;
        if (dragSource) EndDrag(dragSource!);
        CommitColumns();
        if (controls) controls.gameObject.SetActive(false);
        foreach (var surface in moveSurfaces) if (surface) surface.SetActive(false);
        if (window) { window.sizeDelta = baseSize; window.anchoredPosition = basePosition; }
        foreach (var a in anchors)
            if (a.rect) { a.rect.anchorMin = a.min; a.rect.anchorMax = a.max; a.rect.anchoredPosition = a.position; }
        anchors.Clear();
        if (foreignMover) foreignMover!.enabled = true;
        foreignMover = null;
        foreach (var grip in hiddenGrips) if (grip) grip.SetActive(true);
        hiddenGrips.Clear();
        if (reservedScrollbar)
        {
            if (pieceScroll && pieceScroll.viewport)
            {
                pieceScroll.viewport.offsetMax = originalViewportOffset;
                pieceScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            }
            reservedScrollbar = false;
        }
        if (grid)
        {
            grid.cellSize = baseCell;
            grid.enabled = gridEnabled;
            if (fitter) fitter!.enabled = fitterEnabled;
            if (pool != null && ui && grid.gameObject.scene.isLoaded)
                pool.Reflow(baseCell, false, restore: true);
        }
        pool = null;
    }

    internal static void Dispose()
    {
        if (!current) return;
        current!.Release();
        if (current.controls) Destroy(current.controls.gameObject);
        if (current.viewportObserver) Destroy(current.viewportObserver);
        foreach (var surface in current.moveSurfaces) if (surface) Destroy(surface);
        Destroy(current);
        current = null;
    }

    private static readonly Color GripOn = new(.38f, .26f, .14f, .98f);
    private static readonly Color Gold = new(.96f, .70f, .30f, 1f);

    private static RectTransform Child(Transform parent, string name, Vector2 min, Vector2 max, Vector2 low, Vector2 high)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = min; rect.anchorMax = max;
        rect.offsetMin = low; rect.offsetMax = high;
        return rect;
    }

    private static Image Paint(RectTransform rect, Color color, bool hit = false)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = hit;
        return image;
    }

    private void AddMoveSurface(RectTransform parent, string name)
    {
        var surface = Child(parent, name, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        // A sibling behind the content receives empty-space presses only. Wheel input bubbles to the ScrollRect.
        surface.SetAsFirstSibling();
        Paint(surface, Color.clear, true);
        surface.gameObject.AddComponent<BuildPanelDrag>().Owner = this;
        moveSurfaces.Add(surface.gameObject);
    }

    private void CreateControls(ScrollRect pieces, ScrollRect tags)
    {
        controls = Child(window, "DataForgePanelControls", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        viewportObserver = pieces.viewport.gameObject.AddComponent<BuildPanelViewport>();
        viewportObserver.Owner = this;
        AddMoveSurface(window.Find("Background") as RectTransform ?? window, "DataForgePanelMove");
        if (pieces.viewport) AddMoveSurface(pieces.viewport, "DataForgePieceGridMove");
        if (tags && tags.viewport) AddMoveSurface(tags.viewport, "DataForgeTagListMove");
        var right = Vector2.right;
        var grip = Child(controls, "DataForgePanelResize", right, right, new(-31,1), new(-3,25));
        Paint(grip, GripOn, true);
        resizeAppearance = grip.gameObject.AddComponent<CanvasGroup>();
        var drag = grip.gameObject.AddComponent<BuildPanelDrag>();
        drag.Owner = this; drag.Resize = true;
        for (int i = 0; i < 3; i++)
        {
            float length = 5 + i * 5;
            var line = Child(grip, "Grip line", right, right, new(-4-length,4+i*3), new(-4,6+i*3));
            Paint(line, Gold);
            line.localRotation = Quaternion.Euler(0, 0, 45);
        }

        var columnControl = Child(controls, "DataForgePieceColumns", right, right, new(-252,2), new(-49,23));
        Paint(columnControl, new Color(.10f,.075f,.055f,.9f), true);
        slider = columnControl.gameObject.AddComponent<BuildPanelColumnSlider>();
        slider.Owner = this;
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        slider.transition = Selectable.Transition.None;
        slider.minValue = MinColumns;
        slider.maxValue = MaxColumns;
        slider.wholeNumbers = true;
        var track = Child(columnControl, "Track", new(0,.5f), new(1,.5f), new(10,-2), new(-57,2));
        Paint(track, new Color(.51f,.40f,.26f,1));
        var rail = Child(columnControl, "Handle area", Vector2.zero, Vector2.one, new(10,0), new(-57,0));
        var handle = Child(rail, "Handle", Vector2.zero, Vector2.up, new(-4,4), new(4,-4));
        slider.targetGraphic = Paint(handle, Gold);
        slider.handleRect = handle;
        var labelRect = Child(columnControl, "Columns", Vector2.right, Vector2.one, new(-51,0), new(-5,0));
        valueLabel = labelRect.gameObject.AddComponent<TextMeshProUGUI>();
        var sample = ui.GetComponentInChildren<TMP_Text>(true);
        if (sample) valueLabel.font = sample.font;
        valueLabel.fontSize = 13;
        valueLabel.alignment = TextAlignmentOptions.MidlineRight;
        valueLabel.color = new Color(.97f, .89f, .73f);
        valueLabel.raycastTarget = false;
        slider.onValueChanged.AddListener(PreviewColumns);
    }
}

internal sealed class BuildPanelDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    internal BuildPanel Owner = null!;
    internal bool Resize;
    public void OnBeginDrag(PointerEventData e) => Owner.BeginDrag(e, this);
    public void OnDrag(PointerEventData e) => Owner.Drag(e, this);
    public void OnEndDrag(PointerEventData e) => Owner.EndDrag(this, e);
    private void OnDisable() { if (Owner) Owner.EndDrag(this); }
}

internal sealed class BuildPanelViewport : MonoBehaviour
{
    internal BuildPanel? Owner;
    private void OnRectTransformDimensionsChange() { if (Owner) Owner!.ViewportChanged(); }
}

internal sealed class BuildPanelColumnSlider : Slider
{
    internal BuildPanel Owner = null!;
    internal bool Pressed { get; private set; }
    public override void OnPointerDown(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        Pressed = true;
        base.OnPointerDown(e);
    }
    public override void OnPointerUp(PointerEventData e)
    {
        base.OnPointerUp(e);
        if (!Pressed) return;
        Pressed = false;
        Owner.FinishColumns();
    }
    protected override void OnDisable()
    {
        base.OnDisable();
        Pressed = false;
    }
}
