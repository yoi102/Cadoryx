using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// 2026-12-09: projected views kept in line with their parents, as in other CAD drawings. A view of a box seen from the side of
/// its parent shares the parent's row (both have the same up) and one seen from above or below shares its column (the same
/// right); every point of the model then lies at the same height, or the same distance across, in both. An aligned view has its
/// parent's scale, and only its free coordinate is its own: <see cref="Align"/> puts the other back after any move, rescale or
/// new projection (whose extent, and so its middle, may change).
/// </summary>
public static class DrawingViewAlignment
{
    /// <summary>True when <paramref name="child"/> shares its parent's column, false for its row, null when the two never line up.</summary>
    public static bool? SharedColumn(DrawingViewKind parent,DrawingViewKind child)
    {
        if(parent==child||!DrawingProjectionAxes.IsOrthographic(parent)||!DrawingProjectionAxes.IsOrthographic(child))return null;
        var p=DrawingProjectionAxes.Of(parent,null);var c=DrawingProjectionAxes.Of(child,null);
        if(p.Right.Dot(c.Right)>1-1e-9)return true;
        if(p.Up.Dot(c.Up)>1-1e-9)return false;
        return null;
    }

    /// <summary>The sheet's projection method: the template's, else first angle except under ASME.</summary>
    public static DrawingProjectionMethod Method(TechnicalDrawingSheet sheet)=>sheet.Template?.Projection??
        (sheet.Standard==DrawingStandard.ASME?DrawingProjectionMethod.ThirdAngle:DrawingProjectionMethod.FirstAngle);

    /// <summary>
    /// The view seen from one side of <paramref name="parent"/>: <paramref name="side"/> is right, up, left or down in the parent's
    /// projection (+Y up). In third-angle projection a view shows what is seen from the side it is placed on; in first-angle from
    /// the opposite side. Null when no view of a box looks that way and lines up with the parent (from beside a top view, say).
    /// </summary>
    public static DrawingViewKind? ProjectedKind(TechnicalDrawingView parent,Point2d side,DrawingProjectionMethod method)
    {
        if(!DrawingProjectionAxes.IsOrthographic(parent.Kind))return null;
        var toward=DrawingProjectionAxes.Of(parent).Unproject(side);
        var kind=DrawingProjectionAxes.Orthographic(method==DrawingProjectionMethod.ThirdAngle?toward:toward*-1);
        return kind is {} found&&SharedColumn(parent.Kind,found) is not null?found:null;
    }

    /// <summary>The side of <paramref name="parent"/> a page point lies on, as a unit step in projection coordinates.</summary>
    public static Point2d Side(TechnicalDrawingView parent,Point2d page)
    {
        double dx=page.X-parent.CenterMm.X,dy=parent.CenterMm.Y-page.Y;
        return Math.Abs(dx)>=Math.Abs(dy)?new(Math.Sign(dx)==0?1:Math.Sign(dx),0):new(0,Math.Sign(dy));
    }

    /// <summary>Puts every aligned view back in line with its parent (parents first), with the parent's scale.</summary>
    public static TechnicalDrawingSheet Align(TechnicalDrawingSheet sheet)
    {
        if(!sheet.Views.Any(v=>v.AlignedToParent))return sheet;
        var views=sheet.Views.ToBuilder();
        int Depth(TechnicalDrawingView view)
        {
            int depth=0;var seen=new HashSet<Guid>();
            for(var at=view;at.ParentView is {} parent&&seen.Add(at.Id)&&depth<views.Count;depth++)
                if(views.FirstOrDefault(v=>v.Id==parent) is {} next)at=next;else break;
            return depth;
        }
        foreach(var id in views.OrderBy(Depth).Select(v=>v.Id).ToArray())
        {
            int index=0;while(views[index].Id!=id)index++;
            var child=views[index];
            if(!child.AlignedToParent||views.FirstOrDefault(v=>v.Id==child.ParentView) is not {} parent||
               SharedColumn(parent.Kind,child.Kind) is not {} column)continue;
            var next=child with{Scale=parent.Scale};
            if(DrawingViewMap.Create(parent) is not {} parentMap||DrawingViewMap.Create(next) is not {} childMap){views[index]=next;continue;}
            var middle=new Point2d((parentMap.Minimum.X+parentMap.Maximum.X)/2,(parentMap.Minimum.Y+parentMap.Maximum.Y)/2);
            var want=parentMap.ToPage(middle);var have=childMap.ToPage(middle);
            next=column?next with{CenterMm=new(next.CenterMm.X+want.X-have.X,next.CenterMm.Y)}:
                next with{CenterMm=new(next.CenterMm.X,next.CenterMm.Y+want.Y-have.Y)};
            views[index]=next;
        }
        var aligned=views.ToImmutable();
        return aligned.SequenceEqual(sheet.Views)?sheet:sheet with{Views=aligned};
    }
}

/// <summary>
/// 2026-12-09: section views cut by a line drawn on their parent view, as in other CAD drawings, instead of a typed normal and
/// offset. The cutting plane holds the line and the parent's viewing direction; the section is seen from the side it is placed on
/// (its arrows point the other way, the way it is seen).
/// </summary>
public static class DrawingSectionLines
{
    /// <summary>
    /// The cutting plane through the line from <paramref name="a"/> to <paramref name="b"/> (projection coordinates of
    /// <paramref name="parent"/>), with its normal towards <paramref name="viewer"/>, the side the section is seen from.
    /// </summary>
    public static (Vector3d Normal,double OffsetMm) Plane(TechnicalDrawingView parent,Point2d a,Point2d b,Point2d viewer)
    {
        if(parent.Kind is DrawingViewKind.Detail or DrawingViewKind.Isometric or DrawingViewKind.FlatPattern)
            throw CadMessage.Failure("Db.SectionLineNeedsFlatView","Draw the cutting line on a flat view (front, top, side, section or auxiliary).");
        double dx=b.X-a.X,dy=b.Y-a.Y;
        if(!double.IsFinite(dx)||!double.IsFinite(dy)||double.Hypot(dx,dy)<1e-9)
            throw CadMessage.Failure("Db.SectionLineTooShort","The cutting line needs two different points.");
        var axes=DrawingProjectionAxes.Of(parent);
        var along=axes.Unproject(new(dx,dy)).Normalized();var normal=along.Cross(axes.Direction).Normalized();
        if(normal.Dot(axes.Unproject(viewer))<0)normal=normal*-1;
        // Exact zeros where the line runs along an axis of the page, so the plane is the model's own.
        normal=new(Clean(normal.X),Clean(normal.Y),Clean(normal.Z));normal=normal.Normalized();
        return(normal,normal.Dot(axes.Unproject(a)));
        static double Clean(double value)=>Math.Abs(value)<1e-12?0:Math.Abs(Math.Abs(value)-1)<1e-12?Math.Sign(value):value;
    }

    /// <summary>
    /// Where the cutting plane of <paramref name="section"/> crosses <paramref name="parent"/>, in the parent's projection
    /// coordinates, reaching a little past its drawing, and the way the section is seen (a unit step); null when the plane is not
    /// seen edge-on there.
    /// </summary>
    public static (Point2d Start,Point2d End,Point2d Sight)? Line(TechnicalDrawingView parent,TechnicalDrawingView section)
    {
        if(section.SectionNormal is not {} normal||section.SectionPath is not null||parent.Strokes.IsDefaultOrEmpty||parent.Kind is DrawingViewKind.Detail or DrawingViewKind.Isometric or DrawingViewKind.FlatPattern)return null;
        var axes=DrawingProjectionAxes.Of(parent);
        if(Math.Abs(normal.Dot(axes.Direction))>1e-9)return null;
        var across=axes.Project(normal);double length=double.Hypot(across.X,across.Y);if(length<1e-9)return null;
        across=new(across.X/length,across.Y/length);
        var origin=new Point2d(across.X*section.SectionOffsetMm/length,across.Y*section.SectionOffsetMm/length);
        var along=new Point2d(-across.Y,across.X);
        var points=parent.Strokes.SelectMany(s=>s.Points).ToArray();
        double from=points.Min(p=>(p.X-origin.X)*along.X+(p.Y-origin.Y)*along.Y),to=points.Max(p=>(p.X-origin.X)*along.X+(p.Y-origin.Y)*along.Y);
        double reach=6/Math.Max(parent.Scale,1e-9);
        return(new(origin.X+along.X*(from-reach),origin.Y+along.Y*(from-reach)),new(origin.X+along.X*(to+reach),origin.Y+along.Y*(to+reach)),
            new(-across.X,-across.Y));
    }

    /// <summary>The letter of a section named "A-A", else its whole name.</summary>
    public static string Letter(string name)
    {
        int dash=name.IndexOf('-');
        return dash>0&&name[..dash]==name[(dash+1)..].Trim()?name[..dash]:name;
    }

    /// <summary>The next free section name on a sheet: A-A, B-B, ... (I, O and Q are left out, as drawing letters are).</summary>
    public static string NextName(TechnicalDrawingSheet sheet)
    {
        var used=sheet.Views.Select(v=>Letter(v.Name)).ToHashSet(StringComparer.Ordinal);
        foreach(var letter in "ABCDEFGHJKLMNPRSTUVWXYZ")
            if(!used.Contains(letter.ToString()))return $"{letter}-{letter}";
        for(int i=1;;i++){var name=string.Create(CultureInfo.InvariantCulture,$"A{i}");if(!used.Contains(name))return $"{name}-{name}";}
    }
}
