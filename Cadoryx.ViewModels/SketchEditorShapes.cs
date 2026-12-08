using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using CommunityToolkit.Mvvm.ComponentModel;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>The shape and edit tools of other sketchers, driven by canvas clicks (see <see cref="ClicksFor"/>).</summary>
public partial class SketchEditorViewModel
{
    [ObservableProperty] private int polygonSides=6;
    [ObservableProperty] private int patternCount=3;
    [ObservableProperty] private string sketchText="Text";
    [ObservableProperty] private double textHeight=5;
    /// <summary>Glyph outlines of a text at a height (closed polylines, sketch millimetres); the window provides the font.</summary>
    public Func<string,double,IReadOnlyList<IReadOnlyList<Point2d>>>? TextOutlines {get;set;}
    /// <summary>Most line segments one text may add.</summary>
    public const int MaximumTextSegments=4000;

    /// <summary>Move, rotate and scale copy the selected geometry instead of moving it (the original stays).</summary>
    [ObservableProperty] private bool keepOriginal;

    /// <summary>How many canvas clicks a shape tool takes; 0 for tools that are not click-built shapes.</summary>
    public static int ClicksFor(string tool)=>tool switch
    {
        "CenterRectangle" or "Polygon" or "TangentArc" or "LinearPattern" or "MoveEntities"=>2,
        "ThreePointRectangle" or "Slot" or "CenterArc" or "ThreePointCircle" or "Ellipse" or "RotateEntities" or "ScaleEntities"=>3,
        "CircularPattern" or "Text"=>1,
        _=>0
    };
    /// <summary>The tools that move, turn or scale the selected geometry (2026-12-08).</summary>
    public static bool IsTransformTool(string tool)=>tool is "MoveEntities" or "RotateEntities" or "ScaleEntities";

    /// <summary>
    /// The move, turn or scale a transform tool makes from its clicks (the last may be where the pointer is while it is not yet
    /// clicked); null while too few are given or they do not make one.
    /// </summary>
    public static SketchSimilarity? TransformFor(string tool,IReadOnlyList<Point2d> clicks)
    {
        try
        {
            SketchSimilarity? map=(tool,clicks.Count) switch
            {
                ("MoveEntities",2)=>SketchSimilarity.Translation(clicks[0],clicks[1]),
                ("RotateEntities",3)=>SketchSimilarity.Rotation(clicks[0],clicks[1],clicks[2]),
                ("ScaleEntities",3)=>SketchSimilarity.Scaling(clicks[0],clicks[1],clicks[2]),
                _=>null
            };
            map?.Validate();return map;
        }
        catch(CadValidationException){return null;}
    }

    /// <summary>
    /// Builds the current tool's shape from its clicks (sketch positions, with the existing point each snapped to).
    /// Patterns copy the selected geometry: linear by the first-to-second click step, circular around the click.
    /// </summary>
    public void ApplyShape(IReadOnlyList<Point2d> clicks,IReadOnlyList<SketchEntityId?> snapped)
    {
        if(clicks.Count!=ClicksFor(Tool))return;
        var selection=SelectedEntities.ToArray();
        if(IsTransformTool(Tool))
        {
            string tool=Tool;
            TransformSelection(()=>tool switch
            {
                "MoveEntities"=>SketchSimilarity.Translation(clicks[0],clicks[1]),
                "RotateEntities"=>SketchSimilarity.Rotation(clicks[0],clicks[1],clicks[2]),
                _=>SketchSimilarity.Scaling(clicks[0],clicks[1],clicks[2]),
            });
            return;
        }
        Mutate(d=>
        {
            switch(Tool)
            {
                case "ThreePointCircle":d.AddThreePointCircle(clicks[0],clicks[1],clicks[2],snapped,Construction);break;
                case "Ellipse":d.AddCenterEllipse(clicks[0],clicks[1],clicks[2],Construction);break;
                case "CenterRectangle":d.AddCenterRectangle(clicks[0],clicks[1],Construction);break;
                case "ThreePointRectangle":d.AddThreePointRectangle(clicks[0],clicks[1],clicks[2],Construction);break;
                case "Polygon":d.AddPolygon(clicks[0],clicks[1],PolygonSides,Construction);break;
                case "Slot":
                {
                    // The third click sets the half width: its distance from the line through the two centres.
                    double ux=clicks[1].X-clicks[0].X,uy=clicks[1].Y-clicks[0].Y,length=double.Hypot(ux,uy);
                    double radius=length<1e-9?0:Math.Abs((clicks[2].X-clicks[0].X)*-uy+(clicks[2].Y-clicks[0].Y)*ux)/length;
                    d.AddSlot(clicks[0],clicks[1],radius,Construction);break;
                }
                case "CenterArc":d.AddCenterArc(clicks[0],clicks[1],clicks[2],snapped[1],Construction);break;
                case "TangentArc":
                {
                    var from=snapped[0]??throw new CadValidationException(Strings.ResourceManager.GetString("TangentArcHint",Strings.Culture)??"Start a tangent arc on the end of a line.");
                    var line=d.Value.Lines.FirstOrDefault(l=>l.Start==from||l.End==from)??throw CadMessage.Failure("Ui.TangentArcStartOnLine","Start a tangent arc on the end of a line.");
                    d.AddTangentArc(line.Id,from,clicks[1],Construction);break;
                }
                case "LinearPattern":d.Pattern(selection,PatternCount,new Point2d(clicks[1].X-clicks[0].X,clicks[1].Y-clicks[0].Y),null,0);break;
                case "CircularPattern":d.Pattern(selection,PatternCount,null,clicks[0],2*Math.PI/PatternCount);break;
                case "Text":AddText(d,clicks[0]);break;
            }
        });
    }

    /// <summary>
    /// Moves, turns or scales the selected geometry, or a copy of it with <see cref="KeepOriginal"/>, as one undo step; the status bar
    /// says how many relations of the selection were not kept.
    /// </summary>
    public void TransformSelection(Func<SketchSimilarity> map)
    {
        var selection=SelectedEntities.ToArray();int dropped=0;
        Mutate(d=>dropped=d.Transform(selection,map(),KeepOriginal));
        if(dropped>0&&Status==Strings.DraftChanged)Status=string.Format(Strings.SketchTransformDroppedRelationsFormat,dropped);
    }

    /// <summary>Mirrors the selected geometry across the clicked line.</summary>
    public void MirrorSelection(SketchEntityId? axis)
    {
        if(axis is not {} line){Status=Strings.ResourceManager.GetString("MirrorHint",Strings.Culture)??"Select geometry, then click the mirror line.";return;}
        var selection=SelectedEntities.Where(id=>id!=line).ToArray();
        Mutate(d=>d.Mirror(selection,line));
    }
    /// <summary>Splits the clicked line at the click.</summary>
    public void SplitAt(SketchEntityId? line,Point2d at){if(line is {} id)Mutate(d=>d.SplitLine(id,at));}

    private void AddText(SketchDraft draft,Point2d at)
    {
        if(TextOutlines is null)throw CadMessage.Failure("Ui.TextOutlinesUnavailable","Text outlines are not available here.");
        if(string.IsNullOrWhiteSpace(SketchText))throw CadMessage.Failure("Ui.TypeTextFirst","Type the text first.");
        if(!double.IsFinite(TextHeight)||TextHeight<=0)throw CadMessage.Failure("Ui.TextHeightPositive","The text height must be positive.");
        var outlines=TextOutlines(SketchText,TextHeight);
        if(outlines.Sum(o=>o.Count)>MaximumTextSegments)throw CadMessage.Failure("Ui.TextTooLongForSketch","The text is too long for one sketch; split it.");
        draft.Change(s=>
        {
            var points=s.Points;var lines=s.Lines;
            foreach(var outline in outlines)
            {
                var corners=outline.Select(p=>new Point2d(p.X+at.X,p.Y+at.Y)).Where((p,i)=>i==0||double.Hypot(p.X-outline[i-1].X-at.X,p.Y-outline[i-1].Y-at.Y)>1e-6).ToList();
                if(corners.Count>2&&double.Hypot(corners[0].X-corners[^1].X,corners[0].Y-corners[^1].Y)<1e-6)corners.RemoveAt(corners.Count-1);
                if(corners.Count<3)continue;
                var ids=corners.Select(p=>new SketchPoint(SketchEntityId.New(),p){Origin=SketchPointOrigin.CurveGenerated}).ToArray();
                points=points.AddRange(ids);
                for(int i=0;i<ids.Length;i++)lines=lines.Add(new SketchLine(SketchEntityId.New(),ids[i].Id,ids[(i+1)%ids.Length].Id,Construction));
            }
            return s with{Points=points,Lines=lines};
        });
    }
}
