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
    private const float ListTop = 105f, ListBottom = 65f;
    private static readonly Color Gold = new(1f, .74f, .24f);
    private static readonly Color Paper = new(1f, .94f, .82f);
    private static readonly Color RowShade = new(0f, 0f, 0f, .36f);
    private RectTransform comfortRoot = null!, rowContent = null!;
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
                ApplyComfortTheme();
                comfortVisible = true;
                comfortRoot!.gameObject.SetActive(true);
                rowContent.anchoredPosition = Vector2.zero;
                comfortScroll.StopMovement();
                UpdateScrollDistance();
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
        float width = 2f / Mathf.Max(.01f, rootCanvas.scaleFactor);
        barTrack.sizeDelta = barThumb.sizeDelta = new Vector2(width, 0f);
    }

    private void ApplyComfortTheme()
    {
        // The build window's litpanel material supplies the lighting, not just the sprite.
        var source = window.Find("Background")?.GetComponent<Image>();
        var frame = comfortRoot.GetComponent<Image>();
        frame.sprite = source ? source!.overrideSprite : null;
        frame.material = source ? source!.material : null;
        frame.color = source ? source!.color : new Color(.09f, .09f, .11f, .97f);
        if (!source) return;
        frame.type = source!.type;
        frame.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
        frame.fillCenter = source.fillCenter;
        frame.preserveAspect = source.preserveAspect;
    }

    private void CreateComfortPanel()
    {
        // Stretch along the window's outside edge without reserving any of the piece grid.
        comfortRoot = Child(window, "DataForgeComfort", Vector2.right, Vector2.one,
            new(ComfortGap, 0), new(ComfortGap + ComfortWidth, 0));
        comfortRoot.gameObject.SetActive(false);
        Paint(comfortRoot, Color.white, true);

        Paint(Child(comfortRoot, "Title", Vector2.up, Vector2.one, new(10,-58), new(-10,-11)), new Color(0, 0, 0, .42f));
        Paint(Child(comfortRoot, "Rule", Vector2.up, Vector2.one, new(10,-59), new(-10,-57)), new Color(.93f,.54f,.07f,.95f));
        totalLabel = ComfortLabel(Child(comfortRoot, "Total", Vector2.up, Vector2.one, new(20,-56), new(-72,-10)), 25, TextAlignmentOptions.Left);
        totalValue = ComfortLabel(Child(comfortRoot, "Level", Vector2.one, Vector2.one, new(-84,-56), new(-20,-8)), 31, TextAlignmentOptions.Right);
        totalLabel.color = totalValue.color = Gold;
        shelterLabel = ComfortLabel(Child(comfortRoot, "Shelter", Vector2.up, Vector2.one, new(18,-95), new(-18,-65)), 17, TextAlignmentOptions.Center);
        shelterLabel.color = new Color(.87f, .83f, .75f);
        Paint(Child(comfortRoot, "Rule", Vector2.zero, Vector2.right, new(16,52), new(-16,53)), new Color(1,.72f,.32f,.55f));
        piecesLabel = ComfortLabel(Child(comfortRoot, "Pieces", Vector2.zero, Vector2.right, new(20,11), new(-85,48)), 18, TextAlignmentOptions.Left);
        piecesValue = ComfortLabel(Child(comfortRoot, "Subtotal", Vector2.right, Vector2.right, new(-85,11), new(-20,48)), 21, TextAlignmentOptions.Right);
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
