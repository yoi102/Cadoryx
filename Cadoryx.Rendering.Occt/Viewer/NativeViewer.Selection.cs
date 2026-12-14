using OCCT;

namespace Cadoryx.Rendering.Occt;

public sealed partial class NativeViewer
{
    private static AIS_SelectionScheme ToScheme(ViewerSelectionMode mode) => mode switch
    {
        ViewerSelectionMode.Replace => AIS_SelectionScheme.AIS_SelectionScheme_Replace,
        ViewerSelectionMode.Add => AIS_SelectionScheme.AIS_SelectionScheme_Add,
        ViewerSelectionMode.Remove => AIS_SelectionScheme.AIS_SelectionScheme_Remove,
        ViewerSelectionMode.Toggle => AIS_SelectionScheme.AIS_SelectionScheme_XOR,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), "The viewer selection mode is outside the supported range.")
    };

    /// <summary>
    /// Whether what is under the pointer lights up. Off, finding what is under a pixel draws nothing (2026-12-04, "取消悬停高亮后、
    /// 怎么鼠标松开时候碰到实体时会有悬停高亮的那种效果"): the view asks what is under the pointer on every press, release and turn
    /// of the wheel, and with the hover highlight off it then took the pointer away again; in between the body was drawn lit.
    /// </summary>
    public bool HighlightsDetected { get; set; } = true;

    /// <summary>How often a body or sub-shape under the pointer was lit up by <see cref="MoveTo(int,int)"/>.</summary>
    public int DetectedHighlightCount { get; private set; }

    /// <summary>Finds what is under a client pixel; lights it up and redraws when <see cref="HighlightsDetected"/> is on.</summary>
    public bool MoveTo(int x, int y) => MoveTo(x, y, HighlightsDetected);

    /// <summary>
    /// Finds what is under a client pixel. With <paramref name="highlight"/> it is lit up and the view redrawn, whatever
    /// <see cref="HighlightsDetected"/> says: a tool that shows what a click would take asks for that.
    /// </summary>
    public bool MoveTo(int x, int y, bool highlight)
    {
        EnsureThread();
        if (highlight)
        {
            context.MoveTo(x, y, view, true);
            bool lit = context.HasDetected();
            if (lit) DetectedHighlightCount++;
            return lit;
        }
        Detect(x, y);
        return context.HasDetected();
    }

    // Detection without AIS drawing the detected owner: its automatic highlight is off for the one call.
    private void Detect(int x, int y)
    {
        bool automatic = context.AutomaticHilight();
        if (automatic) context.SetAutomaticHilight(false);
        try { context.MoveTo(x, y, view, false); }
        finally { if (automatic) context.SetAutomaticHilight(true); }
    }

    public IReadOnlyList<ViewerPresentation> SelectAt(int x, int y, ViewerSelectionMode mode = ViewerSelectionMode.Replace)
    {
        var scheme = ToScheme(mode);
        EnsureThread();
        if (HighlightsDetected) context.MoveTo(x, y, view, false); else Detect(x, y);
        context.SelectDetected(scheme);
        context.UpdateCurrentViewer();
        return GetSelection();
    }

    /// <summary>
    /// Rectangle selection from the press (x1, y1) to (x2, y2). As in other CAD applications, dragging left to right
    /// selects only what lies wholly inside; dragging right to left also selects what the rectangle crosses.
    /// </summary>
    public IReadOnlyList<ViewerPresentation> SelectRectangle(int x1, int y1, int x2, int y2,
        ViewerSelectionMode mode = ViewerSelectionMode.Replace)
    {
        if (x1 == x2 || y1 == y2) throw new ArgumentException("A selection rectangle must have non-zero width and height.");
        var scheme = ToScheme(mode);
        EnsureThread();
        using var min = new NCollection_Vec2_int_(Math.Min(x1, x2), Math.Min(y1, y2));
        using var max = new NCollection_Vec2_int_(Math.Max(x1, x2), Math.Max(y1, y2));
        using var selector = context.MainSelector();
        selector.AllowOverlapDetection(x2 < x1);
        try { context.SelectRectangle(min, max, view, scheme); }
        finally { selector.AllowOverlapDetection(false); }
        context.UpdateCurrentViewer();
        return GetSelection();
    }

    /// <summary>
    /// Selection by a closed outline of client pixels (2026-12-05, for the lasso): what lies wholly inside is selected. The
    /// outline must not cross itself. The pixels are given as they are, y downwards (measured: an outline with y negated, as
    /// OCCT's own view controller is said to pass it, selects nothing here).
    /// </summary>
    public IReadOnlyList<ViewerPresentation> SelectPolygon(IReadOnlyList<(int X, int Y)> outline,
        ViewerSelectionMode mode = ViewerSelectionMode.Replace)
    {
        ArgumentNullException.ThrowIfNull(outline);
        if (outline.Count < 3) throw new ArgumentException("A selection outline needs at least three points.", nameof(outline));
        var scheme = ToScheme(mode);
        EnsureThread();
        using var points = new NCollection_Array1_gp_Pnt2d(1, outline.Count);
        for (int index = 0; index < outline.Count; index++)
        {
            using var point = new gp_Pnt2d(outline[index].X, outline[index].Y);
            points.SetValue(index + 1, point);
        }
        context.SelectPolygon(points, view, scheme);
        context.UpdateCurrentViewer();
        return GetSelection();
    }

    /// <summary>
    /// Every registered presentation detected under a client pixel, the nearest first and each once: what lies behind the one a
    /// click would select. The detection replaces the hover's; nothing is redrawn.
    /// </summary>
    public IReadOnlyList<ViewerPresentation> DetectAllAt(int x, int y)
    {
        EnsureThread();
        context.MoveTo(x, y, view, false);
        var result = new List<ViewerPresentation>();
        for (context.InitDetected(); context.MoreDetected(); context.NextDetected())
        {
            using var interactive = context.DetectedCurrentObject();
            if (interactive is null || interactive.IsNull()) continue;
            if (FindPresentation(interactive) is { } presentation && !result.Contains(presentation)) result.Add(presentation);
        }
        return result.AsReadOnly();
    }

    /// <summary>Every detected topology shape with its presentation under a client pixel, nearest first.</summary>
    public IReadOnlyList<ViewerSelectionItem> DetectAllShapesAt(int x, int y)
    {
        EnsureThread();
        context.MoveTo(x, y, view, false);
        var result = new List<ViewerSelectionItem>();
        try
        {
            for (context.InitDetected(); context.MoreDetected(); context.NextDetected())
            {
                using var interactive = context.DetectedCurrentObject();
                if (interactive is null || interactive.IsNull()) continue;
                if (FindPresentation(interactive) is not { } presentation) continue;
                var shape = context.DetectedCurrentShape();
                if (shape is null || shape.IsNull()) { shape?.Dispose(); continue; }
                result.Add(new ViewerSelectionItem(presentation, shape));
            }
            return result.AsReadOnly();
        }
        catch
        {
            foreach (var item in result) item?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Selects the <paramref name="detectedRank"/>-th detected shape owner under a client pixel (0 = nearest); with <paramref name="toggle"/>
    /// it is added to the selection or taken out of it, as Ctrl+click does, instead of replacing it.
    /// </summary>
    public bool SelectDetectedAt(int x, int y, int detectedRank, bool toggle = false)
    {
        if (detectedRank < 0) return false;
        EnsureThread();
        context.MoveTo(x, y, view, false);
        int rank = 0;
        for (context.InitDetected(); context.MoreDetected(); context.NextDetected())
        {
            using var interactive = context.DetectedCurrentObject();
            if (interactive is null || interactive.IsNull()) continue;
            if (FindPresentation(interactive) is null) continue;
            using var shape = context.DetectedCurrentShape();
            if (shape is null || shape.IsNull()) continue;
            if (rank == detectedRank)
            {
                using var owner = context.DetectedCurrentOwner();
                if (owner is null || owner.IsNull()) return false;
                if (toggle) context.AddOrRemoveSelected(owner, true);
                else
                {
                    context.ClearSelected(false);
                    context.SetSelected(owner, true);
                }
                context.UpdateCurrentViewer();
                return true;
            }
            rank++;
        }
        return false;
    }

    public void ClearSelection()
    {
        EnsureThread();
        context.ClearSelected(false);
        context.UpdateCurrentViewer();
    }

    /// <summary>Selected registered presentations in native selection order; unregistered AIS objects are omitted.</summary>
    public IReadOnlyList<ViewerPresentation> GetSelection()
    {
        EnsureThread();
        var result = new List<ViewerPresentation>();
        for (context.InitSelected(); context.MoreSelected(); context.NextSelected())
        {
            using var selected = context.SelectedInteractive();
            if (FindPresentation(selected) is { } presentation) result.Add(presentation);
        }
        return result.AsReadOnly();
    }

    /// <summary>Copies every selected owner topology with its presentation; the caller disposes the items.</summary>
    public IReadOnlyList<ViewerSelectionItem> GetSelectedItems()
    {
        EnsureThread();
        var result = new List<ViewerSelectionItem>(context.NbSelected());
        try
        {
            for (context.InitSelected(); context.MoreSelected(); context.NextSelected())
            {
                using var selected = context.SelectedInteractive();
                var presentation = FindPresentation(selected)
                    ?? throw new InvalidOperationException("A selected AIS object is outside the managed presentation registry.");
                if (!context.HasSelectedShape())
                    throw new InvalidOperationException("The selected AIS owner does not expose topology.");
                var shape = context.SelectedShape();
                if (shape.IsNull()) { shape?.Dispose(); throw new InvalidOperationException("OCCT returned a null selected topology shape."); }
                result.Add(new ViewerSelectionItem(presentation, shape));
            }
            return result.AsReadOnly();
        }
        catch
        {
            foreach (var item in result) item?.Dispose();
            throw;
        }
    }

    /// <summary>Copies the current detected topology, applying the instance owner location for source instances.</summary>
    public ViewerDetectionItem? GetDetectedItem()
    {
        EnsureThread();
        if (!context.HasDetected() || !context.HasDetectedShape()) return null;
        var detected = context.DetectedShape();
        try
        {
            if (detected.IsNull()) { detected?.Dispose(); return null; }
            using var interactive = context.DetectedInteractive();
            var presentation = FindPresentation(interactive)
                ?? throw new InvalidOperationException("The detected AIS object is outside the managed presentation registry.");
            if (presentation.IsSourceInstance)
            {
                using var owner = context.DetectedOwner();
                if (owner.IsNull()) throw new InvalidOperationException("Detected source instance has no native owner.");
                using var ownerLocation = owner.Location();
                using var current = detected.Location();
                using var combined = ownerLocation.Multiplied(current);
                detected.Location(combined);
            }
            return new ViewerDetectionItem(presentation, detected);
        }
        catch { detected?.Dispose(); throw; }
    }

    public void SetPixelTolerance(int tolerance)
    {
        if (tolerance is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(tolerance));
        EnsureThread();
        context.SetPixelTolerance(tolerance);
    }

    public void SetShapeFilter(TopAbs_ShapeEnum kind)
    {
        if (!Enum.IsDefined(kind) || kind == TopAbs_ShapeEnum.TopAbs_SHAPE) throw new ArgumentOutOfRangeException(nameof(kind));
        EnsureThread();
        context.RemoveFilters();
        activeFilter?.Dispose();
        using var filter = Handle_StdSelect_ShapeTypeFilter.Create(kind);
        activeFilter = filter.Share().AsSelectMgr_Filter();
        context.AddFilter(activeFilter);
    }

    public void ClearFilters()
    {
        EnsureThread();
        context.RemoveFilters();
        activeFilter?.Dispose();
        activeFilter = null;
    }
}
