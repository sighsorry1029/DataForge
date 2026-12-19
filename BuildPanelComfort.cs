using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DataForge;

internal sealed partial class BuildPanel
{
    private static readonly AccessTools.FieldRef<BuildUi, int> SelectedTag =
        AccessTools.FieldRefAccess<BuildUi, int>("m_currentTagId");
    private static readonly AccessTools.FieldRef<BuildUi, int> SelectedList =
        AccessTools.FieldRefAccess<BuildUi, int>("m_currentPieceList");
    private const float ComfortWidth = 258f, ComfortGap = 14f, RowHeight = 40f;
    private const float ListTop = 62f, ListBottom = 36f;
    private static readonly Color Gold = new(1f, .74f, .24f);
    private static readonly Color Paper = new(1f, .94f, .82f);
    private static readonly Color RowShade = new(0f, 0f, 0f, .36f);
    private static readonly Color OutsideShade = new(.065f, .055f, .05f, .78f);
    private RectTransform pieceView = null!, comfortRoot = null!, rowContent = null!;
    private RectTransform titleBand = null!, headerRule = null!, footerRule = null!;
    private RectTransform? tabBorder;
    private float? comfortRight;
    private RectTransform barTrack = null!, barThumb = null!;
    private ScrollRect comfortScroll = null!;
    private TMP_Text totalLabel = null!, totalValue = null!, shelterLabel = null!, piecesLabel = null!, piecesValue = null!;
    private float nextSample;
    private bool comfortVisible, sheltered;
    private readonly List<Piece> nearby = new();
    private List<ComfortScore> scores = new(), scratch = new();
    private readonly List<ComfortScore> contributions = new();
    private readonly List<ContributionRow> comfortRows = new();

    private sealed class ContributionRow
    {
        internal Image Background = null!, Icon = null!, Accent = null!;
        internal TMP_Text Name = null!, Points = null!;
        internal bool Masked;
    }

    internal static BuildPanel? ComfortView => current && current!.comfortVisible ? current : null;

    private void UpdateComfort()
    {
        // Search, controller navigation and other menu providers can change the selection
        // without a tag click. Observe the final selection after the menu has been built.
        var player = Player.m_localPlayer;
        bool selected = player && DataForgePlugin.ComfortTab != DataForgePlugin.ComfortTabPosition.Off &&
            SelectedList(ui) == 0 && SelectedTag(ui) == HammerLayoutView.ComfortTagId;
        if (!selected && !comfortVisible) return;
        bool changed = selected != comfortVisible;
        if (changed)
        {
            if (selected)
            {
                if (!comfortRoot) CreateComfortPanel();
                comfortVisible = true;
                comfortRoot!.gameObject.SetActive(true);
                rowContent.anchoredPosition = Vector2.zero;
                comfortScroll.StopMovement();
                PlaceComfortPanel();
            }
            else HideComfort();
        }
        if (selected && (changed || Time.unscaledTime >= nextSample))
        {
            nextSample = Time.unscaledTime + .5f;
            changed = SampleComfort(player!) || changed;
        }
        if (changed) PieceComfortHudBadges.RefreshBuildUi(ui);
    }

    private void HideComfort()
    {
        if (!comfortVisible) return;
        comfortVisible = false;
        if (comfortRoot) comfortRoot.gameObject.SetActive(false);
        if (RestorePieceWidth() && opened) Reflow(true, true);
        foreach (var row in comfortRows)
            if (row.Icon) row.Icon.sprite = null;
        nearby.Clear();
        scores.Clear();
        scratch.Clear();
        contributions.Clear();
    }

    private bool SampleComfort(Player player)
    {
        bool wasSheltered = sheltered;
        sheltered = player.InShelter();
        nearby.Clear();
        scratch.Clear();
        if (sheltered)
        {
            Piece.GetAllComfortPiecesInRadius(player.transform.position, 10f, nearby);
            for (int i = 0; i < nearby.Count; ++i)
            {
                var p = nearby[i];
                if (p) scratch.Add(new ComfortScore((int)p.m_comfortGroup, p.GetComfort(), p.m_name, i));
            }
        }
        int subtotal = ComfortScore.Sum(scratch, contributions);
        bool changed = wasSheltered != sheltered || scores.Count != scratch.Count;
        for (int i = 0; !changed && i < scores.Count; ++i)
            changed = scores[i].Group != scratch[i].Group || scores[i].Points != scratch[i].Points ||
                scores[i].Name != scratch[i].Name;
        (scores, scratch) = (scratch, scores);

        var loc = Localization.instance;
        totalLabel.text = loc.Localize("$se_rested_comfort");
        totalValue.SetText("{0}", (sheltered ? 2 : 1) + subtotal);
        string line = sheltered ? Local("$df_comfort_shelter", LocalizationOverrideManager.ComfortShelter) :
            Local("$df_comfort_outside", LocalizationOverrideManager.ComfortOutside);
        shelterLabel.text = LocalizationOverrideManager.FormatComfortLine(line, Local("$se_shelter_name", "Shelter"));
        piecesLabel.text = Local("$df_comfort_pieces", "Pieces");
        piecesValue.SetText("+{0}", subtotal);
        for (int i = 0; i < contributions.Count; ++i)
        {
            var score = contributions[i];
            var piece = nearby[score.Source];
            if (i == comfortRows.Count) comfortRows.Add(CreateRow(i));
            var row = comfortRows[i];
            row.Masked = VeiledRecipesSoftCompat.ShouldMaskPiece(player, piece);
            row.Icon.sprite = row.Masked ? null : piece.m_icon;
            row.Icon.enabled = row.Icon.sprite;
            row.Name.text = row.Masked ? "???" : loc.Localize(score.Name);
            row.Points.text = "+" + score.Points;
            row.Background.gameObject.SetActive(true);
        }
        for (int i = contributions.Count; i < comfortRows.Count; ++i)
            comfortRows[i].Background.gameObject.SetActive(false);
        rowContent.sizeDelta = new Vector2(0f, contributions.Count * RowHeight);
        nearby.Clear();
        return changed;

        string Local(string token, string fallback)
        {
            string text = loc.Localize(token);
            return string.IsNullOrEmpty(text) || text == token || (text[0] == '[' && text == "[" + token.Substring(1) + "]")
                ? fallback : text;
        }
    }

    internal int EstimatedGain(Piece piece) => sheltered && !piece.m_repairPiece && !piece.m_removePiece
        ? new ComfortScore((int)piece.m_comfortGroup, piece.m_comfort, piece.m_name).Gain(scores) : 0;

    internal void HighlightContributor(Piece? hovered)
    {
        bool show = hovered && hovered!.m_comfort > 0 && !VeiledRecipesSoftCompat.ShouldMaskPiece(Player.m_localPlayer, hovered);
        for (int i = 0; i < contributions.Count; ++i)
        {
            var score = contributions[i];
            var row = comfortRows[i];
            bool match = show && !row.Masked && score.Group == (int)hovered!.m_comfortGroup &&
                (score.Group != 0 || score.Name == hovered.m_name);
            row.Background.color = match ? new Color(.94f, .44f, .06f, .24f) : RowShade;
            row.Accent.enabled = match;
            row.Name.color = row.Points.color = match ? Gold : Paper;
        }
    }

    private void UpdateComfortScroll(float perTick)
    {
        comfortScroll.scrollSensitivity = RowHeight * perTick;
        // The visible strip is two screen pixels. The wider transparent handle remains draggable.
        float width = 2f / Mathf.Max(.01f, rootCanvas.scaleFactor * comfortRoot.localScale.x);
        barTrack.sizeDelta = barThumb.sizeDelta = new Vector2(width, 0f);
    }

    private void PlaceComfortPanel()
    {
        var frame = comfortRoot.GetComponent<Image>();
        if (pieceView && DataForgePlugin.ComfortPanel.Value == DataForgePlugin.ComfortPanelPosition.Inside)
        {
            comfortRight ??= pieceView!.offsetMax.x;
            comfortRoot.SetParent(pieceView.parent, false);
            comfortRoot.anchorMin = Vector2.one;
            frame.color = RowShade;
            FitComfortBands(true);
            Reflow(true, true);
            return;
        }

        comfortRoot.SetParent(window, false);
        comfortRoot.anchorMin = Vector2.right;
        comfortRoot.localScale = Vector3.one;
        // The wooden frame has transparent margins inside SelectionWindow.
        comfortRoot.offsetMin = new Vector2(ComfortGap, 5f);
        comfortRoot.offsetMax = new Vector2(ComfortGap + ComfortWidth, -6f);
        tabBorder = window.Find("TabContainer/TabBorder") as RectTransform;
        frame.color = OutsideShade;
        if (RestorePieceWidth()) Reflow(true, true);
        else
        {
            FitComfortBands(false);
            UpdateScrollDistance();
        }
    }

    private void FitComfortBands(bool inside)
    {
        const RectTransform.Edge top = RectTransform.Edge.Top, bottom = RectTransform.Edge.Bottom;
        float header = 34.5f;
        if (!inside)
        {
            // Only the header follows the Hammer tab underline.
            header = tabBorder && tabBorder!.gameObject.activeInHierarchy
                ? comfortRoot.rect.yMax - comfortRoot.InverseTransformPoint(tabBorder.TransformPoint(tabBorder.rect.center)).y
                : 48f;
            header = Mathf.Clamp(header, 46f, ListTop - 2f);
        }

        float titleTop = inside ? 6f : 2f, titleHeight = inside ? 28f : 25f;
        titleBand.SetInsetAndSizeFromParentEdge(top, titleTop, titleHeight);
        totalLabel.rectTransform.SetInsetAndSizeFromParentEdge(top, titleTop, titleHeight);
        totalValue.rectTransform.SetInsetAndSizeFromParentEdge(top, titleTop, titleHeight);
        shelterLabel.rectTransform.SetInsetAndSizeFromParentEdge(top, inside ? 36f : 27f, inside ? 24f : header - 29f);
        // At small GUI scales a one-unit rule can fall between two screen pixels.
        float stroke = inside ? 1f : Mathf.Max(1f, 1f / Mathf.Max(.01f, rootCanvas.scaleFactor));
        headerRule.SetInsetAndSizeFromParentEdge(top, header - stroke * .5f, stroke);

        // Keep the subtotal anchored to the panel even when hiding the Hammer buttons expands the grid.
        float footer = inside ? 32.5f : 38f;
        footerRule.SetInsetAndSizeFromParentEdge(bottom, footer - stroke * .5f, stroke);
        float inset = inside ? 6f : 1f;
        float height = inside ? 25f : footer - 2f;
        piecesLabel.rectTransform.SetInsetAndSizeFromParentEdge(bottom, inset, height);
        piecesValue.rectTransform.SetInsetAndSizeFromParentEdge(bottom, inset, height);
        float listBottom = inside ? ListBottom : footer + 2f;
        var viewport = comfortScroll.viewport;
        var bar = (RectTransform)comfortScroll.verticalScrollbar.transform;
        viewport.offsetMin = new Vector2(viewport.offsetMin.x, listBottom);
        bar.offsetMin = new Vector2(bar.offsetMin.x, listBottom);
    }

    private bool FitComfortPanel()
    {
        if (comfortVisible && comfortRight == null) FitComfortBands(false);
        if (comfortRight is not float right || !pieceView) return false;
        // Measure the full span before reserving space, including during repeated resize events.
        var edge = pieceView.offsetMax;
        float span = pieceView.rect.width + right - edge.x;
        float height = pieceView.rect.height;
        if (span <= 0f || height <= 0f) return false;
        float width = Mathf.Clamp(span * .3f, 132f, 230f);
        float gridRight = right - width - 6f;
        bool changed = !Mathf.Approximately(edge.x, gridRight);
        if (changed) pieceView.offsetMax = new Vector2(gridRight, edge.y);

        // Keep the header, footer and at least two rows visible in short windows.
        float scale = Mathf.Min(1f, Mathf.Min(width / 200f, height / (ListTop + ListBottom + 2f * RowHeight)));
        comfortRoot.localScale = new Vector3(scale, scale, 1f);
        comfortRoot.sizeDelta = new Vector2(width, height) / scale;
        comfortRoot.anchoredPosition = new Vector2(right, edge.y);
        return changed;
    }

    private bool RestorePieceWidth()
    {
        if (comfortRight is not float right) return false;
        comfortRight = null;
        if (!pieceView) return false;
        pieceView.offsetMax = new Vector2(right, pieceView.offsetMax.y);
        return true;
    }

    private void CreateComfortPanel()
    {
        // Let TMP initialize before setting the labels' auto-size limits.
        comfortRoot = Child(window, "DataForgeComfort", Vector2.one, Vector2.one, Vector2.zero, Vector2.zero);
        comfortRoot.pivot = Vector2.one;
        Paint(comfortRoot, RowShade, true);

        titleBand = Child(comfortRoot, "Title", Vector2.up, Vector2.one, new(10,0), new(-10,0));
        Paint(titleBand, new Color(0, 0, 0, .42f));
        headerRule = Child(comfortRoot, "Rule", Vector2.up, Vector2.one, new(10,0), new(-10,0));
        Paint(headerRule, new Color(.93f,.54f,.07f,.95f));
        totalLabel = ComfortLabel(Child(comfortRoot, "Total", Vector2.up, Vector2.one, new(16,0), new(-68,0)), 18, TextAlignmentOptions.Left);
        totalValue = ComfortLabel(Child(comfortRoot, "Level", Vector2.one, Vector2.one, new(-68,0), new(-16,0)), 20, TextAlignmentOptions.Right);
        totalLabel.color = totalValue.color = Gold;
        shelterLabel = ComfortLabel(Child(comfortRoot, "Shelter", Vector2.up, Vector2.one, new(12,0), new(-12,0)), 14, TextAlignmentOptions.Center);
        shelterLabel.color = new Color(.87f, .83f, .75f);
        footerRule = Child(comfortRoot, "Rule", Vector2.zero, Vector2.right, new(14,0), new(-14,0));
        Paint(footerRule, new Color(1,.72f,.32f,.55f));
        piecesLabel = ComfortLabel(Child(comfortRoot, "Pieces", Vector2.zero, Vector2.right, new(16,0), new(-68,0)), 15, TextAlignmentOptions.Left);
        piecesValue = ComfortLabel(Child(comfortRoot, "Subtotal", Vector2.right, Vector2.right, new(-68,0), new(-16,0)), 17, TextAlignmentOptions.Right);
        piecesValue.color = Gold;

        var viewport = Child(comfortRoot, "Contributions", Vector2.zero, Vector2.one, new(10, ListBottom), new(-17, -ListTop));
        Paint(viewport, Color.clear, true);
        viewport.gameObject.AddComponent<RectMask2D>();
        rowContent = Child(viewport, "Rows", Vector2.up, Vector2.one, Vector2.zero, Vector2.zero);
        rowContent.pivot = Vector2.up;
        comfortScroll = comfortRoot.gameObject.AddComponent<ScrollRect>();
        comfortScroll.viewport = viewport;
        comfortScroll.content = rowContent;
        comfortScroll.horizontal = false;
        comfortScroll.inertia = false;
        comfortScroll.movementType = ScrollRect.MovementType.Clamped;
        comfortScroll.verticalScrollbar = CreateComfortScrollbar();
        comfortScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
    }

    private Scrollbar CreateComfortScrollbar()
    {
        var area = Child(comfortRoot, "Scrollbar", Vector2.right, Vector2.one, new(-17, ListBottom), new(-5, -ListTop));
        Paint(area, Color.clear, true);
        barTrack = Child(area, "Track", new(.5f, 0), new(.5f, 1), Vector2.zero, Vector2.zero);
        Paint(barTrack, new Color(0, 0, 0, .58f));
        var handle = Child(area, "Handle", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        barThumb = Child(handle, "Thumb", new(.5f, 0), new(.5f, 1), Vector2.zero, Vector2.zero);
        Paint(barThumb, Gold);
        var bar = area.gameObject.AddComponent<Scrollbar>();
        bar.transition = Selectable.Transition.None;
        bar.navigation = new Navigation { mode = Navigation.Mode.None };
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.handleRect = handle;
        return bar;
    }

    private ContributionRow CreateRow(int index)
    {
        float y = -index * RowHeight;
        var root = Child(rowContent, "Piece", Vector2.up, Vector2.one, new(0, y - RowHeight + 3), new(0, y));
        var row = new ContributionRow
        {
            Background = Paint(root, RowShade),
            Accent = Paint(Child(root, "Accent", Vector2.zero, Vector2.up, Vector2.zero, new(3, 0)), Gold),
            Icon = Paint(Child(root, "Icon", Vector2.zero, Vector2.up, new(7, 1), new(43, -1)), Color.white),
            Name = ComfortLabel(Child(root, "Name", Vector2.zero, Vector2.one, new(50, 0), new(-46, 0)), 17, TextAlignmentOptions.Left),
            Points = ComfortLabel(Child(root, "Points", Vector2.right, Vector2.one, new(-44, 0), new(-6, 0)), 19, TextAlignmentOptions.Right)
        };
        row.Accent.enabled = false;
        row.Icon.preserveAspect = true;
        return row;
    }

    private TMP_Text ComfortLabel(RectTransform rect, float size, TextAlignmentOptions alignment)
    {
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = valueLabel.font;
        text.fontStyle = FontStyles.Bold;
        text.color = Paper;
        var shadow = rect.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0, 0, 0, .92f);
        shadow.effectDistance = new Vector2(1, -1);
        text.alignment = alignment;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.enableAutoSizing = true;
        text.fontSizeMax = size;
        text.fontSizeMin = 10;
        return text;
    }
}
