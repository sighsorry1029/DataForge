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
    private const float RowHeight = 36f;
    private RectTransform pieceView = null!, comfortRoot = null!, rowContent = null!;
    private ScrollRect comfortScroll = null!;
    private TMP_Text totalLabel = null!, shelterLabel = null!, piecesLabel = null!;
    private float originalRight, nextSample;
    private bool comfortVisible, sheltered;
    private readonly List<Piece> nearby = new();
    private List<ComfortScore> scores = new(), scratch = new();
    private readonly List<ComfortScore> contributions = new();
    private readonly List<ContributionRow> comfortRows = new();

    private sealed class ContributionRow
    {
        internal Image Background = null!, Icon = null!;
        internal TMP_Text Name = null!, Points = null!;
        internal bool Masked;
    }

    internal static BuildPanel? ComfortView => current && current!.comfortVisible ? current : null;

    private void UpdateComfort()
    {
        // Search, controller navigation and other menu providers can change the selection
        // without a tag click. Observe the final selection after the menu has been built.
        var player = Player.m_localPlayer;
        bool selected = player && pieceView && DataForgePlugin.ShowPieceComfortInHammer &&
            SelectedList(ui) == 0 && SelectedTag(ui) == HammerLayoutView.ComfortTagId;
        if (!selected && !comfortVisible) return;
        bool changed = selected != comfortVisible;
        if (changed)
        {
            if (selected)
            {
                if (!comfortRoot) CreateComfortPanel();
                originalRight = pieceView!.offsetMax.x;
                comfortVisible = true;
                comfortRoot!.gameObject.SetActive(true);
                rowContent.anchoredPosition = Vector2.zero;
                comfortScroll.StopMovement();
            }
            else HideComfort();
            Reflow(true, true);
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
        if (pieceView) pieceView.offsetMax = new Vector2(originalRight, pieceView.offsetMax.y);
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

        int total = 1 + (sheltered ? 1 : 0) + subtotal;
        var loc = Localization.instance;
        totalLabel.text = loc.Localize("$se_rested_comfort") + "  " + total;
        shelterLabel.text = sheltered ? Local("$df_comfort_shelter", "Base 1   Shelter +1") :
            Local("$df_comfort_outside", "Base 1   No shelter");
        piecesLabel.text = Local("$df_comfort_pieces", "Pieces") + "  +" + subtotal;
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
            return string.IsNullOrEmpty(text) || text == token || text.StartsWith("[") ? fallback : text;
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
            row.Background.color = match ? new Color(1f, .48f, .08f, .38f) : new Color(0f, 0f, 0f, .22f);
        }
    }

    private void FitComfortPanel()
    {
        // Restore the unreserved span before computing the fraction, including during a drag.
        float span = pieceView.rect.width + originalRight - pieceView.offsetMax.x;
        float width = Mathf.Clamp(span * .3f, 98f, 230f);
        var edge = pieceView.offsetMax;
        pieceView.offsetMax = new Vector2(originalRight - width - 6f, edge.y);
        comfortRoot.offsetMin = new Vector2(originalRight - width, pieceView.offsetMin.y);
        comfortRoot.offsetMax = new Vector2(originalRight, edge.y);
        foreach (var row in comfortRows) row.Name.enabled = width >= 145f;
    }

    private void CreateComfortPanel()
    {
        comfortRoot = Child(pieceView.parent, "DataForgeComfort",
            new(pieceView.anchorMax.x, pieceView.anchorMin.y), pieceView.anchorMax, Vector2.zero, Vector2.zero);
        Paint(comfortRoot, new Color(.09f, .06f, .045f, .72f), true);
        totalLabel = Header("Total", 0, 30, 21);
        totalLabel.color = new Color(1f, .76f, .28f);
        shelterLabel = Header("Shelter", 30, 22, 15);
        piecesLabel = Header("Pieces", 52, 24, 17);
        piecesLabel.color = new Color(1f, .82f, .52f);
        var viewport = Child(comfortRoot, "Contributions", Vector2.zero, Vector2.one, new(4, 4), new(-4, -78));
        Paint(viewport, Color.clear, true);
        viewport.gameObject.AddComponent<RectMask2D>();
        rowContent = Child(viewport, "Rows", Vector2.up, Vector2.one, Vector2.zero, Vector2.zero);
        rowContent.pivot = Vector2.up;
        comfortScroll = viewport.gameObject.AddComponent<ScrollRect>();
        comfortScroll.viewport = viewport;
        comfortScroll.content = rowContent;
        comfortScroll.horizontal = false;
        comfortScroll.movementType = ScrollRect.MovementType.Clamped;

        TMP_Text Header(string name, float top, float height, float size) =>
            ComfortLabel(Child(comfortRoot, name, Vector2.up, Vector2.one, new(4, -top - height), new(-4, -top)),
                size, TextAlignmentOptions.Center);
    }

    private ContributionRow CreateRow(int index)
    {
        float y = -index * RowHeight;
        var root = Child(rowContent, "Piece", Vector2.up, Vector2.one, new(0, y - RowHeight + 2), new(0, y));
        var row = new ContributionRow
        {
            Background = Paint(root, new Color(0f, 0f, 0f, .22f)),
            Icon = Paint(Child(root, "Icon", Vector2.zero, Vector2.up, new(3, 2), new(33, -2)), Color.white),
            Name = ComfortLabel(Child(root, "Name", Vector2.zero, Vector2.one, new(37, 0), new(-39, 0)), 16, TextAlignmentOptions.Left),
            Points = ComfortLabel(Child(root, "Points", Vector2.right, Vector2.one, new(-38, 0), new(-4, 0)), 18, TextAlignmentOptions.Right)
        };
        row.Icon.preserveAspect = true;
        row.Name.enabled = comfortRoot.rect.width >= 145f;
        row.Points.color = piecesLabel.color;
        return row;
    }

    private TMP_Text ComfortLabel(RectTransform rect, float size, TextAlignmentOptions alignment)
    {
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = valueLabel.font;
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
