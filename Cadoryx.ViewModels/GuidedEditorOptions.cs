using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public sealed partial class GuidedSweepStationViewModel(AuthoringSection section,int afterEdge,string label):ObservableObject
{
    public AuthoringSection Section=>section;
    public string Label=>label;
    [ObservableProperty] private int afterEdge=afterEdge;
}

/// <summary>A loft guide: a sketch that is one open curve, or the stored curve when it is no longer linked.</summary>
public sealed record GuidedLoftGuideViewModel(SketchId? Sketch,SweepPath? Frozen,string Label);

/// <summary>Scale, twist, guide and more sections of a sweep; the points and spacing of a loft.</summary>
public partial class GuidedEditorViewModel
{
    private static string Text(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public IReadOnlyList<GuidedChoice<SweepOrientation>> Orientations {get;}=
        [new(SweepOrientation.FollowPath,Text("GuidedFollowPath","Follow the path")),new(SweepOrientation.KeepParallel,Text("GuidedKeepParallel","Keep parallel"))];
    public IReadOnlyList<GuidedChoice<LoftSpacing>> Spacings {get;}=[new(LoftSpacing.ChordLength,Text("GuidedSpacingChord","By distance")),
        new(LoftSpacing.Centripetal,Text("GuidedSpacingCentripetal","Centripetal")),new(LoftSpacing.Uniform,Text("GuidedSpacingUniform","Uniform"))];
    public IReadOnlyList<GuidedChoice<LoftContinuity>> Continuities {get;}=[new(LoftContinuity.Default,Text("GuidedContinuityDefault","Standard")),
        new(LoftContinuity.Tangent,Text("GuidedContinuityTangent","Same tangent")),new(LoftContinuity.Curvature,Text("GuidedContinuityCurvature","Same curvature"))];
    public IReadOnlyList<GuidedChoice<SweepSupportKind?>> SupportKinds {get;}=[new(null,Text("GuidedSupportNone","None")),new(SweepSupportKind.Cylinder,Text("GuidedSupportCylinder","Cylinder")),
        new(SweepSupportKind.Cone,Text("GuidedSupportCone","Cone")),new(SweepSupportKind.Sphere,Text("GuidedSupportSphere","Sphere")),
        new(SweepSupportKind.Freeform,Text("GuidedSupportFreeform","Copied face"))];
    /// <summary>X, Y and Z of the tangent in the frame of the first or last section.</summary>
    public GuidedFrameViewModel StartTangent {get;}=new(){Z=10};
    public GuidedFrameViewModel EndTangent {get;}=new(){Z=10};
    public GuidedFrameViewModel SupportFrame {get;}=new();
    public ObservableCollection<GuidedLoftGuideViewModel> LoftGuides {get;}=[];
    [ObservableProperty] private bool hasStartTangent,hasEndTangent;
    [ObservableProperty] private LoftContinuity continuity;
    [ObservableProperty] private SweepSupportKind? supportKind;
    [ObservableProperty] private double supportRadius=10,supportHalfAngle;
    [ObservableProperty] private GuidedChoice<SketchId>? selectedLoftGuideSketch;
    [ObservableProperty] private GuidedLoftGuideViewModel? selectedLoftGuide;
    public ObservableCollection<GuidedSweepStationViewModel> SweepStations {get;}=[];
    public GuidedFrameViewModel StartPoint {get;}=new();
    public GuidedFrameViewModel EndPoint {get;}=new();
    [ObservableProperty] private SweepOrientation orientation;
    [ObservableProperty] private double endScale=1,twistDegrees;
    [ObservableProperty] private GuidedChoice<SketchId>? selectedGuideSketch;
    [ObservableProperty] private bool guideScales,hasStartPoint,hasEndPoint;
    [ObservableProperty] private LoftSpacing spacing;
    [ObservableProperty] private GuidedSweepStationViewModel? selectedSweepStation;
    private SweepPath? frozenGuide;
    private SweepSupport? frozenSupport;
    /// <summary>
    /// The row of <see cref="SupportKinds"/>, for a picker: "none" is a row whose value is null, while a null from a picker is one that lost
    /// its list, which is no choice and is ignored (2026-12-16).
    /// </summary>
    public GuidedChoice<SweepSupportKind?>? SupportKindChoice {get=>SupportKinds.FirstOrDefault(k=>k.Value==SupportKind);set{if(value is not null)SupportKind=value.Value;}}
    partial void OnSupportKindChanged(SweepSupportKind? value){if(!loading)FreezeSupport(null);OnPropertyChanged(nameof(SupportKindChoice));}
    partial void OnSupportRadiusChanged(double value){if(!loading&&SupportKind!=SweepSupportKind.Freeform)FreezeSupport(null);}
    partial void OnSupportHalfAngleChanged(double value){if(!loading&&SupportKind!=SweepSupportKind.Freeform)FreezeSupport(null);}
    /// <summary>Bodies whose faces can be copied as a freeform support, and the faces read from the chosen one.</summary>
    public IReadOnlyList<GuidedChoice<BodyId>> SupportBodies=>supportBodies??=baseline.Snapshot.Bodies.Values.Where(b=>!baseline.Snapshot.ExternalParts.ContainsKey(b.PartId))
        .Select(b=>new GuidedChoice<BodyId>(b.Id,baseline.Snapshot.Definitions[b.PartId].Name+" · "+b.Name)).ToArray();
    private IReadOnlyList<GuidedChoice<BodyId>>? supportBodies;
    public ObservableCollection<GuidedChoice<SweepSupportSurface>> SupportFaces {get;}=[];
    [ObservableProperty] private GuidedChoice<BodyId>? selectedSupportBody;
    [ObservableProperty] private GuidedChoice<SweepSupportSurface>? selectedSupportFace;
    /// <summary>What the freeform support is: the copied surface, or nothing yet.</summary>
    public string SupportSurfaceLabel=>frozenSupport?.Surface is {} s?string.Format(Strings.Culture,Text("GuidedSupportCopied","Copied surface: degree {0}×{1}, {2}×{3} control points"),s.UDegree,s.VDegree,s.UCount,s.VCount):"";
    private void FreezeSupport(SweepSupport? support){frozenSupport=support;OnPropertyChanged(nameof(SupportSurfaceLabel));}
    partial void OnSelectedSupportBodyChanged(GuidedChoice<BodyId>? value){SupportFaces.Clear();supportFaceNumbers.Clear();SelectedSupportFace=null;ShowSupportBody();}
    partial void OnSelectedSupportFaceChanged(GuidedChoice<SweepSupportSurface>? value)
    {
        NotifyPicks();if(loading||value is null)return;
        SupportKind=SweepSupportKind.Freeform;FreezeSupport(SweepSupport.FromSurface(value.Value,RigidTransform3d.Identity));
    }
    /// <summary>The faces of the chosen body that have an exact B-spline form; choosing one copies it.</summary>
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task ReadSupportFacesAsync()
    {
        SupportFaces.Clear();supportFaceNumbers.Clear();SelectedSupportFace=null;
        try
        {
            if(SelectedSupportBody is not {} choice||!baseline.Snapshot.Bodies.TryGetValue(choice.Value,out var body))throw new CadValidationException(Text("GuidedSupportChooseBody","Choose the body to copy a face from."));
            if(kernel is not Cadoryx.Kernel.Abstractions.ISweepSupportReader reader)throw new NotSupportedException(Strings.GuidedSupportUnsupported);
            foreach(var face in await reader.ReadSupportFacesAsync(body.Geometry,document.Session.Assets))
            {
                var entry=new GuidedChoice<SweepSupportSurface>(face.Surface,$"{Strings.Face} #{face.Face} · {SurfaceKindLabel(face.Kind)} · {face.Surface.UCount}×{face.Surface.VCount}");
                supportFaceNumbers[entry]=face.Face;SupportFaces.Add(entry);
            }
            Status=SupportFaces.Count==0?Text("GuidedSupportNoFaces","The body has no face with an exact B-spline form."):"";
        }
        catch(Exception e)when(e is CadValidationException or NotSupportedException or InvalidOperationException){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
    }

    /// <summary>The kind of a copied face in words; the kernel names it after its surface class (Plane, BSplineSurface, …).</summary>
    public static string SurfaceKindLabel(string kind)=>kind switch
    {
        "Plane"=>Strings.SurfaceKindPlane,"CylindricalSurface"=>Strings.SurfaceKindCylinder,"ConicalSurface"=>Strings.SurfaceKindCone,
        "SphericalSurface"=>Strings.SurfaceKindSphere,"ToroidalSurface"=>Strings.SurfaceKindTorus,"BSplineSurface"=>Strings.SurfaceKindBSpline,
        "BezierSurface"=>Strings.SurfaceKindBezier,"SurfaceOfLinearExtrusion"=>Strings.SurfaceKindExtrusion,"SurfaceOfRevolution"=>Strings.SurfaceKindRevolution,
        "OffsetSurface"=>Strings.SurfaceKindOffset,"RectangularTrimmedSurface"=>Strings.SurfaceKindTrimmed,_=>kind
    };
    private void LoadSweepOptions(SweepOptions? options)
    {
        if(options is null)return;
        Orientation=options.Orientation;EndScale=options.EndScale;TwistDegrees=options.TwistAngle*180/Math.PI;GuideScales=options.GuideScales;
        SelectedGuideSketch=PathSketches.FirstOrDefault(p=>p.Value==options.Guide?.Source?.Sketch);frozenGuide=options.Guide;
        if(options.Support is {} support){SupportKind=support.Kind;SupportFrame.Load(support.Frame);SupportRadius=support.Radius;SupportHalfAngle=support.HalfAngle*180/Math.PI;FreezeSupport(support);}
        foreach(var s in options.Stations)AddSweepStationRow(new(s.Section,s.AfterEdge,Text("GuidedStationSection","Section")+" "+(SweepStations.Count+1)));
    }
    private void LoadLoftOptions(LoftOptions? options)
    {
        if(options is null)return;
        HasStartPoint=options.StartPoint is not null;HasEndPoint=options.EndPoint is not null;Spacing=options.Spacing;
        if(options.StartPoint is {} a)StartPoint.Load(RigidTransform3d.Translate(a.X,a.Y,a.Z));if(options.EndPoint is {} b)EndPoint.Load(RigidTransform3d.Translate(b.X,b.Y,b.Z));
        HasStartTangent=options.StartTangent is not null;HasEndTangent=options.EndTangent is not null;Continuity=options.Continuity;
        if(options.StartTangent is {} s)StartTangent.Load(RigidTransform3d.Translate(s.X,s.Y,s.Z));if(options.EndTangent is {} e)EndTangent.Load(RigidTransform3d.Translate(e.X,e.Y,e.Z));
        foreach(var g in options.Guides)LoftGuides.Add(new(g.Source?.Sketch,g,g.Source is {} source?baseline.Snapshot.Sketches[source.Sketch].Name:Strings.GuidedFrozen));
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private void AddLoftGuide()=>Edit(()=>
    {
        if(SelectedLoftGuideSketch is not {} sketch||LoftGuides.Any(g=>g.Sketch==sketch.Value))throw new CadValidationException(Strings.GuidedChoosePath);
        var row=new GuidedLoftGuideViewModel(sketch.Value,null,sketch.Label);LoftGuides.Add(row);SelectedLoftGuide=row;
    });
    private bool CanRemoveLoftGuide=>CanEdit&&SelectedLoftGuide is not null;
    private bool CanRemoveSweepStation=>CanEdit&&SelectedSweepStation is not null;
    private bool CanClearGuide=>CanEdit&&(SelectedGuideSketch is not null||frozenGuide is not null||GuideScales);
    [RelayCommand(CanExecute=nameof(CanRemoveLoftGuide))] private void RemoveLoftGuide()=>Edit(()=>{if(SelectedLoftGuide is {} row){LoftGuides.Remove(row);SelectedLoftGuide=LoftGuides.FirstOrDefault();}});
    partial void OnSelectedGuideSketchChanged(GuidedChoice<SketchId>? value){if(!loading)frozenGuide=null;}
    private void AddSweepStationRow(GuidedSweepStationViewModel row){row.PropertyChanged+=OnRowChanged;SweepStations.Add(row);}
    /// <summary>The chosen profile becomes a section at the end of the selected path edge (the last one when none is selected).</summary>
    [RelayCommand(CanExecute=nameof(CanEdit))] private void AddSweepStation()=>Edit(()=>
    {
        if(SelectedAssignmentProfile is not {} profile||SelectedPart?.Value!=profile.Part||PathEdges.Count==0)throw new CadValidationException(Strings.GuidedChooseAssignment);
        int edge=SelectedPathEdge is {} selected?PathEdges.IndexOf(selected):PathEdges.Count-1;
        var row=new GuidedSweepStationViewModel(profile.Section,edge,profile.Label);AddSweepStationRow(row);SelectedSweepStation=row;
    });
    [RelayCommand(CanExecute=nameof(CanRemoveSweepStation))] private void RemoveSweepStation()=>Edit(()=>
    {
        if(SelectedSweepStation is not {} row)return;
        row.PropertyChanged-=OnRowChanged;SweepStations.Remove(row);SelectedSweepStation=SweepStations.FirstOrDefault();
    });
    [RelayCommand(CanExecute=nameof(CanClearGuide))] private void ClearGuide()=>Edit(()=>{SelectedGuideSketch=null;frozenGuide=null;GuideScales=false;});

    private SweepOptions? BuildSweepOptions(DefinitionId part,Vector3d near)
    {
        var options=new SweepOptions{Orientation=Orientation,EndScale=EndScale,TwistAngle=TwistDegrees*Math.PI/180,GuideScales=GuideScales,
            Support=SupportKind is not {} kind?null:kind==SweepSupportKind.Freeform?frozenSupport is {Kind:SweepSupportKind.Freeform} copied?copied:
                throw new CadValidationException(Text("GuidedSupportChooseFace","Read the faces of a body and choose the face to copy.")):frozenSupport is {} unchanged&&unchanged.Frame==SupportFrame.Value?unchanged:new(kind,SupportFrame.Value,SupportRadius,kind==SweepSupportKind.Cone?SupportHalfAngle*Math.PI/180:0),
            Guide=frozenGuide??(SelectedGuideSketch is {} guide?Chain(baseline.Snapshot,guide.Value,part,near):null),
            Stations=SweepStations.OrderBy(s=>s.AfterEdge).Select(s=>new SweepStation(s.AfterEdge,s.Section)).ToImmutableArray()};
        return options.IsDefault?null:options;
    }
    private LoftOptions? BuildLoftOptions(DefinitionId part,Vector3d near)
    {
        var options=new LoftOptions(HasStartPoint?StartPoint.Value.Translation:null,HasEndPoint?EndPoint.Value.Translation:null,Spacing)
        {
            StartTangent=HasStartTangent?StartTangent.Value.Translation:null,EndTangent=HasEndTangent?EndTangent.Value.Translation:null,Continuity=Continuity,
            Guides=LoftGuides.Select(g=>g.Frozen??Chain(baseline.Snapshot,g.Sketch!.Value,part,near)).ToImmutableArray()
        };
        return options.IsDefault?null:options;
    }
    /// <summary>The whole sketch as one open chain, directed away from the end nearest to a point.</summary>
    public static SweepPath Chain(DocumentSnapshot doc,SketchId id,DefinitionId part,Vector3d near)
    {
        var sketch=doc.Sketches[id];
        var entities=sketch.Lines.Where(e=>!e.IsConstruction).Select(e=>e.Id).Concat(sketch.Arcs.Where(e=>!e.IsConstruction).Select(e=>e.Id)).Concat(sketch.Beziers.Where(e=>!e.IsConstruction).Select(e=>e.Id))
            .Concat(sketch.Splines.Where(e=>!e.IsConstruction).Select(e=>e.Id)).Concat(sketch.Ellipses.Where(e=>!e.IsConstruction).Select(e=>e.Id)).Concat(sketch.Freeforms.Where(e=>!e.IsConstruction).Select(e=>e.Id))
            .Concat(sketch.ExpressionCurves.Where(e=>!e.IsConstruction).Select(e=>e.Id)).ToArray();
        var left=entities.Select(e=>(Id:e,Curve:new SketchPathReference(id,sketch.Revision,[new(e)]).Resolve(doc,part).Curves[0])).ToList();
        static bool Same(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y)<=1e-7;
        var ends=left.SelectMany(e=>new[]{e.Curve.Start,e.Curve.End}).ToArray();var open=ends.Where(p=>ends.Count(q=>Same(p,q))==1).ToArray();
        if(left.Count==0||open.Length!=2||ends.Any(p=>ends.Count(q=>Same(p,q))>2))throw new CadValidationException(Text("GuidedGuideOpenChain","The guide sketch must be one open chain of curves."));
        double Away(Point2d p)=>(sketch.Plane.Apply(new(p.X,p.Y,0))-near).Length;
        var at=Away(open[0])<=Away(open[1])?open[0]:open[1];var edges=ImmutableArray.CreateBuilder<SketchPathEdge>();
        while(left.Count>0)
        {
            int next=left.FindIndex(e=>Same(e.Curve.Start,at)||Same(e.Curve.End,at));
            if(next<0)throw new CadValidationException(Text("GuidedGuideOpenChain","The guide sketch must be one open chain of curves."));
            bool reverse=!Same(left[next].Curve.Start,at);edges.Add(new(left[next].Id,reverse));at=reverse?left[next].Curve.Start:left[next].Curve.End;left.RemoveAt(next);
        }
        return new SketchPathReference(id,sketch.Revision,edges.ToImmutable()).Resolve(doc,part);
    }
}
