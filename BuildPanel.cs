using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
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
internal sealed partial class BuildPanel : MonoBehaviour
{
    internal const int MinColumns = 5;
    internal const int MaxColumns = 20;
    private const float GripSize = 38f, ColumnButtonWidth = 72f, ButtonGap = 4f;
    private const float FooterInset = 3f, RevealMargin = 12f;
    private const float PieceListGapPixels = 2f;
    private static readonly Action<BuildUi> ConfigureNavigation = AccessTools.MethodDelegate<Action<BuildUi>>(
        AccessTools.DeclaredMethod(typeof(BuildUi), "ConfigureButtonNavigation", Type.EmptyTypes));
    private static BuildPanel? current;
    private RectTransform window = null!, canvas = null!;
    private CanvasGroup leftButtons = null!, rightButtons = null!;
    private Canvas rootCanvas = null!;
    private BuildUi ui = null!;
    private GridLayoutGroup grid = null!;
    private ScrollRect pieceScroll = null!;
    private float originalScrollSensitivity;
    private ContentSizeFitter? fitter;
    private SearsCatalogCompatibility.PanelGrid? pool;
    private GraphicRaycaster? raycaster;
    private RectTransform? mainView;
    private float baseViewBottom;
    private Mask? viewportMask;
    private float measuredCanvasScale;
    private BuildPanelViewport viewportObserver = null!;
    private Vector2 measuredViewport;
    private readonly List<(RectTransform rect, float inset, float width)> resizedScrollbars = new(2);
    private bool reservedScrollbar;
    private Vector2 originalViewportOffset;
    private TextMeshProUGUI valueLabel = null!;
    private BuildPanelColumnWheel columnWheel = null!;
    private readonly List<GameObject> moveSurfaces = new(3);
    private Button resetButton = null!;
    private Selectable resizeHandle = null!;
    private BuildPanelLockIcon lockIcon = null!;
    private bool opened, saving, gridEnabled, fitterEnabled, geometryBusy;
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
        RectTransform ___m_tagListContainer, RectTransform ___m_pieceView)
    {
        if (!__instance.isActiveAndEnabled || !Player.m_localPlayer) return;
        var panel = __instance.transform.Find("bar/SelectionWindow") as RectTransform;
        if (!panel || !___m_pieceScrollRect || !___m_pieceScrollRect.viewport || !___m_pieceScrollRect.content ||
            !___m_pieceScrollRect.content.TryGetComponent(out GridLayoutGroup layout)) return;

        if (!panel!.TryGetComponent(out BuildPanel owner)) owner = panel.gameObject.AddComponent<BuildPanel>();
        try
        {
            owner.pieceView = ___m_pieceView;
            owner.Open(__instance, panel, ___m_pieceScrollRect, layout, ___m_tagListScrollRect, ___m_tagListContainer);
        }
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
        rootCanvas = parentCanvas.rootCanvas;
        canvas = (RectTransform)rootCanvas.transform;
        viewportMask = scroll.viewport.GetComponent<Mask>();
        raycaster = panel.GetComponentInParent<GraphicRaycaster>();
        mainView = panel.Find("Main View") as RectTransform;
        if (mainView) baseViewBottom = mainView!.offsetMin.y;
        basePosition = window.anchoredPosition;
        baseSize = window.sizeDelta;
        baseCell = pool?.OriginalSize ?? grid.cellSize;
        gridEnabled = grid.enabled;
        fitter = grid.GetComponent<ContentSizeFitter>();
        fitterEnabled = fitter && fitter.enabled;
        current = this;
        opened = true;
        PinTagList(tagList);
        if (!rightButtons) CreateControls(scroll, tagScroll);
        // SearsCatalog disables these vanilla components even when its piece renderer is switched off.
        if (pool == null && SearsCatalogCompatibility.Installed)
        {
            grid.enabled = true;
            if (fitter) fitter!.enabled = true;
        }
        // ZenUI owns both bars even when its Thin Scroll Bars option is off.
        if (!Chainloader.PluginInfos.TryGetValue("ZenDragon.ZenUI", out var zen) || !zen.Instance)
        {
            NarrowScrollbar(tagScroll);
            NarrowScrollbar(pieceScroll);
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

    private void NarrowScrollbar(ScrollRect scroll)
    {
        const float width = 4f;
        if (!scroll || !scroll.verticalScrollbar) return;
        var rect = (RectTransform)scroll.verticalScrollbar.transform;
        if (rect.parent != scroll.transform || rect.anchorMin.x != 1f || rect.anchorMax.x != 1f ||
            rect.rect.width <= width) return;

        resizedScrollbars.Add((rect, -rect.offsetMax.x, rect.rect.width));
        rect.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Right, -width / 2f, width);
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
        if (!opened || saving) return;
        var setting = args.ChangedSetting;
        if (setting == ComfortPanel)
        {
            if (comfortVisible) PlaceComfortPanel();
        }
        else if (setting == MovePanel || setting == PanelLocked) UpdateHandles();
        else if (setting == PanelButtons)
        {
            UpdateHandles();
            Reflow(true, true);
        }
        else if (setting == PieceColumns || setting == InsideComfortColumns)
        {
            if (columns != columnWheel.Value) Reflow(false, true);
        }
        else if (setting == PieceScroll) UpdateScrollDistance();
        else if (setting == PanelPosition || setting == PanelSizeOffset) ReadSettings();
    }

    private void UpdateHandles()
    {
        bool locked = PanelLocked.Value.IsOn();
        bool shown = PanelButtons.Value != PanelButtonMode.Off;
        bool canMove = !locked && MovePanel.Value.IsOn();
        if (dragSource && (dragSource!.Resize ? locked || !shown : !canMove)) EndDrag(dragSource);
        foreach (var surface in moveSurfaces) surface.SetActive(canMove);
        resetButton.interactable = resizeHandle.interactable = !locked;
        lockIcon.SetLocked(locked);
        leftButtons.gameObject.SetActive(shown);
        rightButtons.gameObject.SetActive(shown);
        UpdateButtonVisibility(immediate: true);
    }

    private bool FitFooterToViewport()
    {
        if (!mainView || mainView!.anchorMin.y != 0f) return false;
        Vector2 offset = mainView.offsetMin;
        float bottom = baseViewBottom;
        if (PanelButtons.Value != PanelButtonMode.Off)
        {
            // The visible list sits inside Main View's own padding. Measure its laid-out edge.
            var viewport = pieceScroll.viewport;
            var camera = raycaster ? raycaster!.eventCamera : null;
            float clipBottom = viewport.rect.yMin;
            // The sliced stencil sprite trims its mesh slightly inside the viewport rectangle.
            if (viewportMask && viewportMask!.isActiveAndEnabled && viewportMask.graphic is Image mask &&
                mask.type == Image.Type.Sliced && mask.hasBorder)
                clipBottom = mask.GetPixelAdjustedRect().yMin + UnityEngine.Sprites.DataUtility.GetPadding(mask.overrideSprite).y /
                    (mask.pixelsPerUnit * mask.pixelsPerUnitMultiplier);
            Vector2 edge = RectTransformUtility.WorldToScreenPoint(camera,
                viewport.TransformPoint(new Vector2(viewport.rect.center.x, clipBottom)));
            edge.y -= PieceListGapPixels;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(window, edge, camera, out var belowList)) return false;
            float buttonTop = window.rect.yMin + ((RectTransform)rightButtons.transform).offsetMax.y;
            bottom = Mathf.Max(baseViewBottom, offset.y + (buttonTop - belowList.y));
        }
        if (Mathf.Abs(offset.y - bottom) < .01f) return false;
        mainView.offsetMin = new Vector2(offset.x, bottom);
        return true;
    }

    private void Update()
    {
        if (!opened) return;
        UpdateComfort();
        if (rootCanvas.scaleFactor != measuredCanvasScale) Reflow(true, true);
        if (PanelButtons.Value == PanelButtonMode.Auto)
            UpdateButtonVisibility(immediate: false);
    }

    private void UpdateButtonVisibility(bool immediate)
    {
        var mode = PanelButtons.Value;
        bool usePointer = mode == PanelButtonMode.Auto && !ZInput.IsExclusiveGamepadActive();
        Vector2 pointer = usePointer ? ZInput.pointerPosition : Vector2.zero;
        var camera = usePointer && raycaster ? raycaster!.eventCamera : null;
        SetVisibility(leftButtons, false);
        SetVisibility(rightButtons, dragSource && dragSource!.Resize);

        void SetVisibility(CanvasGroup group, bool dragging)
        {
            var rect = (RectTransform)group.transform;
            bool near = usePointer && RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, pointer, camera, out var point) &&
                point.x >= rect.rect.xMin - RevealMargin && point.x <= rect.rect.xMax + RevealMargin &&
                point.y >= rect.rect.yMin - RevealMargin && point.y <= rect.rect.yMax + RevealMargin;
            bool visible = mode == PanelButtonMode.On || (mode == PanelButtonMode.Auto && (near || dragging));
            float target = visible ? 1f : 0f;
            if (group.alpha != target)
                group.alpha = immediate ? target : Mathf.MoveTowards(group.alpha, target, Time.unscaledDeltaTime / .15f);
            if (group.blocksRaycasts != visible) group.blocksRaycasts = visible;
        }
    }

    private void ReadSettings()
    {
        ApplyGeometry(basePosition + PanelPosition.Value, baseSize + PanelSizeOffset.Value);
        UpdateHandles();
        Reflow(true, true);
    }

    internal void BeginDrag(PointerEventData e, BuildPanelDrag source)
    {
        if (!opened || dragSource || PanelLocked.Value.IsOn() || e.button != PointerEventData.InputButton.Left ||
            (source.Resize ? PanelButtons.Value == PanelButtonMode.Off : !MovePanel.Value.IsOn()) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)window.parent,
                source.Resize ? e.pressPosition : e.position, e.pressEventCamera, out startPoint)) return;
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
        SaveGeometryOffsets(window.anchoredPosition - basePosition, window.sizeDelta - baseSize);
    }

    private void ResetGeometry()
    {
        if (!opened || PanelLocked.Value.IsOn()) return;
        dragSource = null;
        SaveGeometryOffsets(Vector2.zero, Vector2.zero);
        ApplyGeometry(basePosition, baseSize);
        Reflow(true, true);
    }

    private void SaveGeometryOffsets(Vector2 position, Vector2 size)
    {
        saving = true;
        try
        {
            PanelPosition.Value = position;
            PanelSizeOffset.Value = size;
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
        if (!opened || geometryBusy || !canvas || canvasSize == canvas.rect.size || !rightButtons) return;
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
        // Only the embedded breakdown reserves part of the grid's width.
        columnWheel.Select(comfortRight.HasValue ? InsideComfortColumns : PieceColumns);
        if (columns != columnWheel.Value)
        {
            columns = columnWheel.Value;
            valueLabel.SetText("{0}", columns);
        }
        if (viewportChanged)
        {
            Canvas.ForceUpdateCanvases();
            measuredCanvasScale = rootCanvas.scaleFactor;
            bool footerChanged = FitFooterToViewport();
            bool gridWidthChanged = FitComfortPanel();
            if (footerChanged || gridWidthChanged) Canvas.ForceUpdateCanvases();
        }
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
        float perTick = module ? module!.ConvertPointerEventScrollDeltaToTicks(Vector2.up).y : 1f;
        if (comfortVisible) UpdateComfortScroll(perTick);
        if (mode == PieceScrollMode.Vanilla || !module)
        {
            pieceScroll.scrollSensitivity = originalScrollSensitivity;
            return;
        }

        float distance = mode == PieceScrollMode.Page
            ? (pieceScroll.viewport ? pieceScroll.viewport : (RectTransform)pieceScroll.transform).rect.height
            : pool?.RowHeight ?? (grid.cellSize.y + grid.spacing.y);
        // ScrollRect multiplies the raw event delta. Input modules may send several units per wheel notch.
        pieceScroll.scrollSensitivity = distance * perTick;
    }

    private void OnDisable() => Release();

    private void Release()
    {
        if (!opened) return;
        opened = false;
        HideComfort();
        CancelInvoke(nameof(RefreshResolution));
        CancelInvoke(nameof(RefreshViewport));
        PanelPosition.ConfigFile.SettingChanged -= SettingsChanged;
        if (pieceScroll) pieceScroll.scrollSensitivity = originalScrollSensitivity;
        if (dragSource) EndDrag(dragSource!);
        if (mainView) mainView!.offsetMin = new Vector2(mainView.offsetMin.x, baseViewBottom);
        if (leftButtons) leftButtons.gameObject.SetActive(false);
        if (rightButtons) rightButtons.gameObject.SetActive(false);
        foreach (var surface in moveSurfaces) if (surface) surface.SetActive(false);
        if (window) { window.sizeDelta = baseSize; window.anchoredPosition = basePosition; }
        foreach (var a in anchors)
            if (a.rect) { a.rect.anchorMin = a.min; a.rect.anchorMax = a.max; a.rect.anchoredPosition = a.position; }
        anchors.Clear();
        if (foreignMover) foreignMover!.enabled = true;
        foreignMover = null;
        foreach (var grip in hiddenGrips) if (grip) grip.SetActive(true);
        hiddenGrips.Clear();
        foreach (var bar in resizedScrollbars)
            if (bar.rect) bar.rect.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Right, bar.inset, bar.width);
        resizedScrollbars.Clear();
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
            // Restoring a Sears grid renders pieces again. Closing a live menu needs that work;
            // quitting can leave the scene loaded after the player and piece prefabs are gone.
            var hud = Hud.instance;
            if (pool != null && ui && hud && hud.isActiveAndEnabled && hud.m_buildUi == ui &&
                Game.instance && !Game.instance.IsShuttingDown() && Player.m_localPlayer && grid.gameObject.scene.isLoaded)
                pool.Reflow(baseCell, false, restore: true);
        }
        pool = null;
    }

    internal static void Dispose()
    {
        if (!current) return;
        current!.Release();
        if (current.comfortRoot) Destroy(current.comfortRoot.gameObject);
        if (current.leftButtons) Destroy(current.leftButtons.gameObject);
        if (current.rightButtons) Destroy(current.rightButtons.gameObject);
        if (current.viewportObserver) Destroy(current.viewportObserver);
        foreach (var surface in current.moveSurfaces) if (surface) Destroy(surface);
        Destroy(current);
        current = null;
    }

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
        var left = Child(window, "DataForgePanelControlsLeft", Vector2.zero, Vector2.zero,
            new(FooterInset, FooterInset), new(FooterInset + 2f * GripSize + ButtonGap, FooterInset + GripSize));
        var right = Child(window, "DataForgePanelControls", Vector2.right, Vector2.right,
            new(-FooterInset - ColumnButtonWidth - ButtonGap - GripSize, FooterInset), new(-FooterInset, FooterInset + GripSize));
        leftButtons = left.gameObject.AddComponent<CanvasGroup>();
        rightButtons = right.gameObject.AddComponent<CanvasGroup>();
        viewportObserver = pieces.viewport.gameObject.AddComponent<BuildPanelViewport>();
        viewportObserver.Owner = this;
        AddMoveSurface(window.Find("Background") as RectTransform ?? window, "DataForgePanelMove");
        if (pieces.viewport) AddMoveSurface(pieces.viewport, "DataForgePieceGridMove");
        if (tags && tags.viewport) AddMoveSurface(tags.viewport, "DataForgeTagListMove");
        var inv = InventoryGui.instance;
        var craft = inv ? inv.m_craftButton : null;
        var skin = craft && craft.image ? craft.image.sprite : null;
        var hints = KeyHints.instance;
        var rotateHints = hints && hints.m_buildHints ? hints.m_buildHints.transform.Find("Keyboard/rotate") : null;
        var sample = ui.GetComponentInChildren<TMP_Text>(true);

        var reset = Child(left, "DataForgePanelReset", Vector2.zero, Vector2.up, Vector2.zero, new(GripSize,0));
        resetButton = StyleButton<Button>(reset);
        resetButton.onClick.AddListener(ResetGeometry);
        if (!AddHintIcon(reset, "rotate_left", "Icon", new(7,7), new(-7,-7)))
            Label(reset, "Icon", Vector2.zero, Vector2.zero, 20f).text = "↺";

        var padlock = Child(left, "DataForgePanelLock", Vector2.right, Vector2.one, new(-GripSize,0), Vector2.zero);
        var lockButton = StyleButton<Button>(padlock);
        lockButton.onClick.AddListener(() => PanelLocked.Value = PanelLocked.Value.IsOn()
            ? DataForgePlugin.Toggle.Off : DataForgePlugin.Toggle.On);
        lockIcon = Child(padlock, "Icon", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero)
            .gameObject.AddComponent<BuildPanelLockIcon>();
        lockIcon.raycastTarget = false;

        var grip = Child(right, "DataForgePanelResize", Vector2.right, Vector2.one, new(-GripSize,0), Vector2.zero);
        resizeHandle = StyleButton<Selectable>(grip);
        var drag = grip.gameObject.AddComponent<BuildPanelDrag>();
        drag.Owner = this;
        drag.Resize = true;
        Label(grip, "Icon", Vector2.zero, Vector2.zero, 23f).text = "<rotate=-45>↔</rotate>";

        var wheel = Child(right, "DataForgePieceColumns", Vector2.zero, Vector2.up, Vector2.zero, new(ColumnButtonWidth,0));
        StyleButton<Selectable>(wheel);
        columnWheel = wheel.gameObject.AddComponent<BuildPanelColumnWheel>();
        columnWheel.Appearance = rightButtons;
        if (!AddHintIcon(wheel, "mousew_icon", "Wheel", new(7,6), new(29-ColumnButtonWidth,-6)))
            Label(wheel, "Wheel", Vector2.zero, new(-37,0), 19f).text = "↕";
        valueLabel = Label(wheel, "Columns", new(28,0), new(-5,0), 20f);

        bool AddHintIcon(RectTransform parent, string spriteName, string name, Vector2 low, Vector2 high)
        {
            var source = rotateHints ? rotateHints.Find(spriteName) : null;
            if (!source || !source.TryGetComponent(out Image hint) || !hint.sprite) return false;
            var image = Paint(Child(parent, name, Vector2.zero, Vector2.one, low, high), Color.white);
            image.sprite = hint.sprite;
            image.preserveAspect = true;
            return true;
        }

        T StyleButton<T>(RectTransform rect) where T : Selectable
        {
            var background = Paint(rect, skin ? Color.white : new Color(.25f, .2f, .15f, .97f), true);
            background.sprite = skin;
            if (skin) background.type = Image.Type.Sliced;
            var selectable = rect.gameObject.AddComponent<T>();
            selectable.navigation = new Navigation { mode = Navigation.Mode.None };
            selectable.targetGraphic = background;
            var colors = selectable.colors;
            colors.normalColor = new Color(.88f, .88f, .88f);
            colors.highlightedColor = Color.white;
            selectable.colors = colors;
            return selectable;
        }

        TextMeshProUGUI Label(RectTransform parent, string name, Vector2 low, Vector2 high, float size)
        {
            var label = Child(parent, name, Vector2.zero, Vector2.one, low, high).gameObject.AddComponent<TextMeshProUGUI>();
            if (sample) label.font = sample.font;
            label.fontSize = size;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }
    }
}

// BuildUi detaches pooled tags with their world scale intact. If the HUD scale changes
// while detached, reparenting leaves them at the old size next to the fixed Show All row.
[HarmonyPatch(typeof(BuildUi), "CreateTagButtonFromPool", typeof(string), typeof(int), typeof(bool))]
internal static class BuildPanelTagScale
{
    private static void Prefix(Stack<BuildUiTagButton> ___m_tagButtonPool, out BuildUiTagButton? __state) =>
        __state = ___m_tagButtonPool.Count > 0 ? ___m_tagButtonPool.Peek() : null;

    private static void Postfix(BuildUiTagButton? __state, RectTransform ___m_tagListScrollContent, GameObject ___m_tagButtonPrefab)
    {
        if (!__state || !___m_tagButtonPrefab) return;
        var button = __state!.transform;
        if (button.parent != ___m_tagListScrollContent) return;
        var scale = ___m_tagButtonPrefab.transform.localScale;
        if (button.localScale != scale) button.localScale = scale;
    }
}

internal sealed class BuildPanelDrag : MonoBehaviour, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    internal BuildPanel Owner = null!;
    internal bool Resize;
    public void OnInitializePotentialDrag(PointerEventData e)
    {
        if (Resize && e.button == PointerEventData.InputButton.Left) e.useDragThreshold = false;
    }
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

internal sealed class BuildPanelLockIcon : MaskableGraphic
{
    private bool locked;

    internal void SetLocked(bool value)
    {
        if (locked == value) return;
        locked = value;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Color32 ink = locked ? new Color32(255, 200, 100, 255) : new Color32(245, 245, 245, 255);
        float shoulder = locked ? 4f : 6.5f;
        Vector2 last = new(-5f, shoulder);
        Stroke(new Vector2(-5f, -1f), last, 2.5f, ink);
        for (int i = 1; i <= 10; i++)
        {
            float angle = Mathf.PI * (1f - i / 10f);
            Vector2 next = new(5f * Mathf.Cos(angle), shoulder + 5f * Mathf.Sin(angle));
            Stroke(last, next, 2.5f, ink);
            last = next;
        }
        Stroke(last, new Vector2(5f, locked ? -1f : 4f), 2.5f, ink);
        Stroke(new Vector2(-8f, -5f), new Vector2(8f, -5f), 11f, ink);
        Stroke(new Vector2(0f, -3f), new Vector2(0f, -7f), 2f, new Color32(52, 42, 35, 255));

        void Stroke(Vector2 from, Vector2 to, float width, Color32 tint)
        {
            Vector2 side = Vector2.Perpendicular(to - from).normalized * (width * .5f);
            int first = mesh.currentVertCount;
            mesh.AddVert(from - side, tint, Vector2.zero);
            mesh.AddVert(from + side, tint, Vector2.zero);
            mesh.AddVert(to + side, tint, Vector2.zero);
            mesh.AddVert(to - side, tint, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}

internal sealed class BuildPanelColumnWheel : MonoBehaviour, IScrollHandler, IPointerExitHandler
{
    internal CanvasGroup Appearance = null!;
    private ConfigEntry<int> target = PieceColumns;
    private float remainder;

    internal int Value => target.Value >= BuildPanel.MinColumns ? target.Value : PieceColumns.Value;

    internal void Select(ConfigEntry<int> setting)
    {
        if (target == setting) return;
        target = setting;
        remainder = 0f;
    }

    public void OnScroll(PointerEventData e)
    {
        if (e.used || !Appearance.blocksRaycasts || e.scrollDelta.y == 0f) return;
        var module = e.currentInputModule;
        float ticks = module ? module.ConvertPointerEventScrollDeltaToTicks(e.scrollDelta).y : e.scrollDelta.y;
        e.Use();
        if (float.IsNaN(ticks) || float.IsInfinity(ticks)) return;
        int current = Value;
        if ((ticks > 0f && current == BuildPanel.MaxColumns) || (ticks < 0f && current == BuildPanel.MinColumns))
        {
            remainder = 0f;
            return;
        }
        remainder += Mathf.Clamp(ticks, -BuildPanel.MaxColumns, BuildPanel.MaxColumns);
        int steps = (int)remainder;
        if (steps == 0) return;
        int next = Mathf.Clamp(current + steps, BuildPanel.MinColumns, BuildPanel.MaxColumns);
        remainder = next == BuildPanel.MinColumns || next == BuildPanel.MaxColumns ? 0f : remainder - steps;
        target.Value = next;
    }

    public void OnPointerExit(PointerEventData e) => remainder = 0f;
    private void OnDisable() => remainder = 0f;
}
