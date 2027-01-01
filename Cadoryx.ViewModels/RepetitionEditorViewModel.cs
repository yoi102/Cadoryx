using System.Collections.Immutable;
using System.ComponentModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public interface IRepetitionEditorHost {Task ShowAsync(RepetitionEditorViewModel editor);}
public sealed record RepetitionSourceChoice(BodyId Body,string Label);
public sealed record RepetitionFeatureChoice(FeatureId? Feature,string Label);
public sealed record RepetitionDatumChoice(Guid? Datum,string Label);
public sealed record RepetitionKindChoice(RepetitionKind Value,string Label);
public sealed record RepetitionOutputChoice(RepetitionOutput Value,string Label);
public sealed record RepetitionStyleChoice(RepetitionStylePolicy Value,string Label);
public partial class RepetitionEditorViewModel:ObservableObject,IAsyncDisposable
{
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private Task? disposal;
    private bool disposed,loading,committing;
    /// <summary>Cancelled when the editor closes: a pick still being looked up ends with it.</summary>
    private readonly CancellationTokenSource closing=new();
    private ImmutableArray<Guid> copyIds=[];
    private RepetitionRecipe? loadedLayout;
    private (double X,double Y,double Z,double Rx,double Ry,double Rz) loadedFrameInputs;
    private double loadedStepInput;
    /// <summary>The exact frame last picked in the view; the origin and degree values shown are rounded, the frame is not.</summary>
    private (RigidTransform3d Frame,(double X,double Y,double Z,double Rx,double Ry,double Rz) Inputs)? pickedFrame;
    private (double X,double Y,double Z,double Rx,double Ry,double Rz) FrameInputs=>(OriginX,OriginY,OriginZ,RotationX,RotationY,RotationZ);
    public IReadOnlyList<RepetitionSourceChoice> Sources {get;}
    public IReadOnlyList<RepetitionFeatureChoice> Features {get;}
    public IReadOnlyList<RepetitionDatumChoice> Datums {get;}
    public IReadOnlyList<RepetitionKindChoice> Kinds {get;}=[new(RepetitionKind.Mirror,Strings.RepetitionMirror),new(RepetitionKind.Linear,Strings.RepetitionLinear),new(RepetitionKind.Circular,Strings.RepetitionCircular)];
    public IReadOnlyList<RepetitionOutputChoice> Outputs {get;}=[new(RepetitionOutput.Compound,Strings.RepetitionCompound),new(RepetitionOutput.Fused,Strings.RepetitionFused)];
    public IReadOnlyList<RepetitionStyleChoice> StylePolicies {get;}=[new(RepetitionStylePolicy.VerifiedInheritance,Strings.RepetitionStyleVerified),new(RepetitionStylePolicy.WholeBody,Strings.RepetitionStyleWholeBody)];
    [ObservableProperty] private RepetitionSourceChoice? selectedSource;
    [ObservableProperty] private RepetitionFeatureChoice? selectedFeature;
    [ObservableProperty] private RepetitionDatumChoice? selectedDatum;
    [ObservableProperty] private RepetitionKind kind=RepetitionKind.Linear;
    [ObservableProperty] private RepetitionOutput output;
    [ObservableProperty] private RepetitionStylePolicy stylePolicy;
    [ObservableProperty] private string objectName=Strings.Repetition;
    [ObservableProperty] private int count=3;
    [ObservableProperty] private double step=20;
    private ParameterLinkSlot? countLink,stepLink,secondCountLink,secondStepLink,fillSpacingLink,fillMarginLink,fillAngleLink,fillSizeLink;
    public ParameterLinkSlot CountLink=>countLink??=new(Invalidate);
    public ParameterLinkSlot StepLink=>stepLink??=new(Invalidate);
    public ParameterLinkSlot SecondCountLink=>secondCountLink??=new(Invalidate);
    public ParameterLinkSlot SecondStepLink=>secondStepLink??=new(Invalidate);
    public ParameterLinkSlot FillSpacingLink=>fillSpacingLink??=new(Invalidate);
    public ParameterLinkSlot FillMarginLink=>fillMarginLink??=new(Invalidate);
    public ParameterLinkSlot FillAngleLink=>fillAngleLink??=new(Invalidate);
    public ParameterLinkSlot FillSizeLink=>fillSizeLink??=new(Invalidate);
    private (ParameterLinkSlot Slot,string Property)[] LinkPairs=>[(CountLink,"Count"),(StepLink,IsCircular?"Angle":"Spacing")];
    private (ParameterLinkSlot Slot,string Property)[] FeaturePatternLinkPairs=>[
        (CountLink,"Count"),(StepLink,IsCircular?"Angle":"Spacing"),
        (SecondCountLink,"SecondCount"),(SecondStepLink,"SecondSpacing"),
        (FillSpacingLink,"FillSpacing"),(FillMarginLink,"FillMargin"),(FillAngleLink,"FillAngle"),(FillSizeLink,"FillSize")];
    /// <summary>Second direction of a linear grid (90° from the first in the frame): count 1 means a single row.</summary>
    [ObservableProperty] private int secondCount=1;
    [ObservableProperty] private double secondStep=20;
    [ObservableProperty] private bool includeSource=true;
    [ObservableProperty] private bool fullCircle;
    [ObservableProperty] private bool replayHole;
    [ObservableProperty] private bool replayExtrusion;
    [ObservableProperty] private double originX,originY,originZ,rotationX,rotationY,rotationZ;
    [ObservableProperty] private bool isWorking,isStale,isPicking;
    [ObservableProperty] private string status="";
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanConfirm=>CanEdit&&prepared is not null;
    public bool IsNew=>SelectedFeature?.Feature is null;
    public bool CanChangeKind=>IsNew&&CanEdit;
    public bool CanSetIncludeSource=>IsMirror&&CanChangeKind&&!RepeatFeatures;
    public bool CanChooseSource=>IsNew&&CanEdit;
    public bool CanSetReplay=>IsNew&&CanEdit&&!RepeatFeatures;
    public bool CanSetOutput=>!ReplayHole&&!ReplayExtrusion&&!RepeatFeatures;
    public bool CanSetStylePolicy=>CanSetOutput;
    public string PresentationSummary
    {
        get
        {
            var current=prepared?.Snapshot??baseline.Snapshot;
            var feature=SelectedFeature?.Feature is {} id?current.Features.GetValueOrDefault(id):
                current.Features.Values.FirstOrDefault(f=>!baseline.Snapshot.Features.ContainsKey(f.Id)&&f.RepetitionPresentation is not null);
            return feature?.RepetitionPresentation is {} proof?string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.RepetitionStyleEvidence,
                proof.StyledSourceSlots,proof.CopiedResultSlots,proof.SharedResultSlots,proof.ConflictingResultIndices.Length):"";
        }
    }
    public string Hint=>RepeatFeatures?Strings.FeaturePatternHint:ReplayHole?Strings.RepetitionReplayHoleHint:ReplayExtrusion?Strings.RepetitionReplayExtrusionHint:Strings.RepetitionHint;
    public bool IsMirror=>Kind==RepetitionKind.Mirror;
    public bool IsArray=>!IsMirror&&!UsesOwnLayout;
    public bool IsCircular=>Kind==RepetitionKind.Circular;
    public bool CanSetStep=>!IsMirror&&(!IsCircular||!FullCircle)&&!UsesOwnLayout;
    public bool CanSetFrame=>UsesOwnLayout?IsTableFrameFixed:SelectedDatum?.Datum is null;
    /// <summary>The second (grid) direction is only built for a new linear repetition of a body; the other modes ignore it.</summary>
    public bool CanSetSecondDirection=>(IsNew||RepeatFeatures)&&Kind==RepetitionKind.Linear&&!ReplayHole&&!ReplayExtrusion;
    /// <summary>An array has at least two positions; a mirror may keep only the reflected copy.</summary>
    public int CountMinimum=>IsMirror?1:2;
    public string StepLabel=>IsCircular?Strings.RepetitionAngle:Strings.RepetitionSpacing;
    /// <summary>What a pick in the view sets for this kind: the mirror plane, the linear direction or the circular axis.</summary>
    public string PickLabel=>IsMirror?Strings.RepetitionPickMirror:IsCircular?Strings.RepetitionPickCircular:Strings.RepetitionPickLinear;
    public string PickHint=>IsMirror?Strings.RepetitionPickMirrorHint:IsCircular?Strings.RepetitionPickCircularHint:Strings.RepetitionPickLinearHint;
    public string CountLabel=>IsMirror?Strings.RepetitionMirrorCount:Strings.RepetitionCount;
    public string IncludeSourceLabel=>ReplayHole||ReplayExtrusion?Strings.RepetitionIncludeSeed:Strings.RepetitionIncludeSource;
    public string SourceDescription=>SelectedFeature?.Feature is {} id?baseline.Snapshot.Features[baseline.Snapshot.Features[id].Inputs.Single()].Name:"";
    public event EventHandler? CloseRequested;
    public RepetitionEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,FeatureId? feature=null)
    {
        this.document=document;this.kernel=kernel;baseline=document.Session.Capture();generation=document.Session.Generation;
        Sources=baseline.Snapshot.Bodies.Values.Where(b=>b.Producer is {} p&&!baseline.Snapshot.Features[p].IsStale&&!baseline.Snapshot.Features[p].IsSuppressed)
            .Select(b=>new RepetitionSourceChoice(b.Id,baseline.Snapshot.Definitions[b.PartId].Name+" · "+b.Name)).ToArray();
        Features=[new(null,Strings.RepetitionNew),..baseline.Snapshot.Features.Values.Where(f=>f.Recipe is RepetitionRecipe or HolePatternRecipe or ExtrusionPatternRecipe or FeaturePatternRecipe&&!f.IsStale&&!f.IsSuppressed&&document.IsEditableAtCursor(f.Id)).Select(f=>new RepetitionFeatureChoice(f.Id,baseline.Snapshot.Definitions[f.PartId].Name+" · "+f.Name))];
        Datums=[new(null,Strings.RepetitionManualFrame),..baseline.Snapshot.Datums.Planes.Values.Where(p=>!p.IsStale).Select(p=>new RepetitionDatumChoice(p.Id,baseline.Snapshot.Definitions[p.PartId].Name+" · "+p.Name)),
            ..baseline.Snapshot.Datums.Axes.Values.Where(p=>!p.IsStale).Select(p=>new RepetitionDatumChoice(p.Id,baseline.Snapshot.Definitions[p.PartId].Name+" · "+p.Name))];
        SelectedSource=DefaultSource();SelectedDatum=Datums[0];SelectedFeature=Features.FirstOrDefault(f=>f.Feature==feature)??Features[0];
        document.InvalidatePreview();document.Session.Changed+=OnChanged;document.Detaching+=OnDetached;
    }
    /// <summary>
    /// The source a new feature is offered for: the body selected in the main view if it can be one, else the first of the list
    /// (2026-12-06: before, always the first, whatever was selected).
    /// </summary>
    private RepetitionSourceChoice? DefaultSource()
    {
        var chosen=document.Selection.Items.Select(item=>item.BodyId).ToHashSet();
        return Sources.FirstOrDefault(s=>chosen.Contains(s.Body))??Sources.FirstOrDefault();
    }
    partial void OnSelectedFeatureChanged(RepetitionFeatureChoice? value)
    {
        loading=true;
        try
        {
            if(value?.Feature is {} id)
            {
                var f=baseline.Snapshot.Features[id];
                if(f.Recipe is FeaturePatternRecipe featurePattern){LoadFeaturePattern(f,featurePattern);return;}
                loadedPattern=null;RepeatFeatures=false;ReplayHole=f.Recipe is HolePatternRecipe;ReplayExtrusion=f.Recipe is ExtrusionPatternRecipe;
                var r=f.Recipe switch{HolePatternRecipe pattern=>pattern.Layout,ExtrusionPatternRecipe pattern=>pattern.Layout,_=>(RepetitionRecipe)f.Recipe};loadedLayout=r;
                SelectedSource=null;ObjectName=f.Name;Kind=r.Kind;Output=r.Output;StylePolicy=r.StylePolicy;Count=r.Count;Step=r.Kind==RepetitionKind.Circular?r.Step*180/Math.PI:r.Step;loadedStepInput=Step;
                IncludeSource=r.IncludeSource;FullCircle=r.FullCircle;copyIds=r.CopyIds;SelectedDatum=Datums.Single(d=>d.Datum==r.Datum);
                OriginX=r.Frame.Translation.X;OriginY=r.Frame.Translation.Y;OriginZ=r.Frame.Translation.Z;var e=r.Frame.Rotation.ToEulerDegrees();RotationX=e.X;RotationY=e.Y;RotationZ=e.Z;
                loadedFrameInputs=(OriginX,OriginY,OriginZ,RotationX,RotationY,RotationZ);
                (SecondCount,SecondStep)=SecondDirection(f)??(1,SecondStep);
                EditorParameterLinks.Reset(baseline.Snapshot,id,FeaturePatternLinkPairs);
            }
            else{copyIds=[];loadedLayout=null;SecondCount=1;ReplayHole=false;ReplayExtrusion=false;StylePolicy=RepetitionStylePolicy.VerifiedInheritance;ObjectName=Strings.Repetition;SelectedSource=DefaultSource();
                // A body that a hole made last: its hole is what is repeated, as the user wants nearly always (2026-12-06: the whole body
                // was copied unless "Repeat the source hole" was found and ticked).
                RepeatFeatures=false;ReplayHole=MadeByHole(SelectedSource);if(ReplayHole)Output=RepetitionOutput.Fused;ResetFeaturePattern();
                EditorParameterLinks.Reset(baseline.Snapshot,null,FeaturePatternLinkPairs);}
        }
        finally{loading=false;Invalidate();Notify();}
    }
    /// <summary>The second direction of a grid made by this editor: the linear repetition of this result, at right angles in the same frame, named after it.</summary>
    private (int Count,double Step)? SecondDirection(FeatureDefinition row)
    {
        if(row.Recipe is not RepetitionRecipe {Kind:RepetitionKind.Linear} first)return null;
        var columns=first.Frame.Rotation*Quaterniond.FromAxisAngle(new(0,0,1),Math.PI/2);
        var second=baseline.Snapshot.Features.Values.FirstOrDefault(f=>f.Inputs.Length==1&&f.Inputs[0]==row.Id&&f.Name==row.Name+" 2"&&
            f.Recipe is RepetitionRecipe {Kind:RepetitionKind.Linear,Datum:null} r&&(r.Frame.Translation-first.Frame.Translation).Length<1e-9&&
            Math.Abs(Math.Abs(r.Frame.Rotation.X*columns.X+r.Frame.Rotation.Y*columns.Y+r.Frame.Rotation.Z*columns.Z+r.Frame.Rotation.W*columns.W)-1)<1e-6);
        return second?.Recipe is RepetitionRecipe grid?(grid.Count,grid.Step):null;
    }
    partial void OnKindChanged(RepetitionKind value)
    {if(!loading&&IsNew){copyIds=[];if(value==RepetitionKind.Mirror)Count=IncludeSource?2:1;else if(Count<2)Count=3;}}
    partial void OnIncludeSourceChanged(bool value)
    {if(!loading&&IsMirror)Count=value?2:1;}
    private bool MadeByHole(RepetitionSourceChoice? source)=>source is {} chosen&&baseline.Snapshot.Bodies[chosen.Body].Producer is {} producer&&baseline.Snapshot.Features[producer].Recipe is HoleRecipe;
    /// <summary>
    /// Another source chosen for a new pattern: whether its hole is repeated follows it (review of 2026-12-06: the default made for
    /// the first source stayed, and a body made otherwise was refused with "select a hole").
    /// </summary>
    partial void OnSelectedSourceChanged(RepetitionSourceChoice? value)
    {
        if(loading||!IsNew||!CanSetReplay)return;
        bool hole=MadeByHole(value);
        if(hole==ReplayHole)return;
        ReplayHole=hole;if(!hole)Output=RepetitionOutput.Compound;
    }
    partial void OnReplayHoleChanged(bool value){if(!loading&&value){ReplayExtrusion=false;Output=RepetitionOutput.Fused;}}
    partial void OnReplayExtrusionChanged(bool value){if(!loading&&value){ReplayHole=false;Output=RepetitionOutput.Fused;}}
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName==nameof(SelectedSource)&&!loading)ListPatternChoices();
        if(e.PropertyName is nameof(SelectedSource) or nameof(SelectedDatum) or nameof(Kind) or nameof(Output) or nameof(StylePolicy) or nameof(ObjectName) or nameof(Count) or nameof(Step) or nameof(IncludeSource) or nameof(FullCircle) or nameof(ReplayHole) or nameof(ReplayExtrusion) or nameof(SecondCount) or nameof(SecondStep)
            or nameof(OriginX) or nameof(OriginY) or nameof(OriginZ) or nameof(RotationX) or nameof(RotationY) or nameof(RotationZ))
        {
            if(!loading)
            {
                if(e.PropertyName==nameof(Count))countLink?.ValueChanged();
                else if(e.PropertyName==nameof(Step))stepLink?.ValueChanged();
                else if(e.PropertyName==nameof(SecondCount))secondCountLink?.ValueChanged();
                else if(e.PropertyName==nameof(SecondStep))secondStepLink?.ValueChanged();
                Invalidate();
            }
            Notify();
        }
        else if(IsFeaturePatternInput(e.PropertyName))
        {
            if(!loading)
            {
                (e.PropertyName switch
                {
                    nameof(FillSpacing)=>fillSpacingLink,nameof(FillMargin)=>fillMarginLink,
                    nameof(FillAngle)=>fillAngleLink,nameof(FillSize)=>fillSizeLink,_=>null
                })?.ValueChanged();
                Invalidate();
            }
            Notify();
        }
        else if(e.PropertyName is nameof(IsWorking) or nameof(IsStale))Notify();
    }
    private void Notify()
    {
        foreach(string name in new[]{nameof(CanEdit),nameof(CanConfirm),nameof(IsNew),nameof(CanChangeKind),nameof(CanSetIncludeSource),nameof(CanChooseSource),nameof(CanSetReplay),nameof(CanSetOutput),nameof(Hint),nameof(IsMirror),nameof(IsArray),nameof(IsCircular),nameof(CanSetStep),nameof(CanSetFrame),nameof(CanSetSecondDirection),nameof(CountMinimum),nameof(StepLabel),nameof(SourceDescription),nameof(PickLabel),nameof(PickHint)})OnPropertyChanged(name);
        OnPropertyChanged(nameof(CountLabel));OnPropertyChanged(nameof(IncludeSourceLabel));
        OnPropertyChanged(nameof(CanSetStylePolicy));OnPropertyChanged(nameof(PresentationSummary));
        PreviewCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();PickReferenceCommand.NotifyCanExecuteChanged();NotifyFeaturePattern();
    }
    private void Invalidate(){cancellation?.Cancel();prepared?.Dispose();prepared=null;document.SetSketchPreview(null);OnPropertyChanged(nameof(CanConfirm));ConfirmCommand.NotifyCanExecuteChanged();}
    private void OnChanged(object? sender,DocumentChangeSet change){if(!committing){IsStale=true;Invalidate();Status=Strings.Stale;}}
    private void OnDetached(object? sender,EventArgs e){IsStale=true;Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    private ICadDocumentCommand BuildCommand()
    {
        if(RepeatFeatures)return BuildFeaturePatternCommand();
        var doc=baseline.Snapshot;FeatureDefinition? edit=SelectedFeature?.Feature is {} id?doc.Features[id]:null;
        var source=edit is null?doc.Bodies.GetValueOrDefault(SelectedSource?.Body??default)??throw new CadValidationException(Strings.RepetitionSelectSource):null;
        var geometry=edit is null?source!.Geometry:doc.Features[edit.Inputs.Single()].Result;var part=edit?.PartId??source!.PartId;
        var datum=SelectedDatum?.Datum;
        int actualCount=IsMirror?(IncludeSource?2:1):Count;
        if(actualCount<CountMinimum||actualCount>256)throw new CadValidationException(Strings.RepetitionCount);
        var identities=Enumerable.Range(0,actualCount).Select(i=>i<copyIds.Length?copyIds[i]:Guid.NewGuid()).ToImmutableArray();
        var frame=datum is {} did?DatumConstructions.InputFrame(doc,part,did,!IsMirror):ManualFrame();
        double step=IsMirror||IsCircular&&FullCircle?0:loadedLayout is not null&&Step==loadedStepInput?loadedLayout.Step:IsCircular?Step*Math.PI/180:Step;
        var recipe=new RepetitionRecipe(geometry,Kind,frame,actualCount,step,
            identities,ReplayHole||ReplayExtrusion?RepetitionOutput.Fused:Output,IsMirror?IncludeSource:true,IsCircular&&FullCircle,datum,datum is {} d?DatumConstructions.Revision(doc.Datums,d):null,
            ReplayHole||ReplayExtrusion?RepetitionStylePolicy.VerifiedInheritance:StylePolicy);recipe.Validate();
        if(ReplayExtrusion)
        {
            var seed=edit is null?doc.Features[source!.Producer!.Value]:doc.Features[edit.Inputs.Single()];
            if(seed.Recipe is not ExtrudeRecipe {Options:{Operation:ExtrusionOperation.Fuse or ExtrusionOperation.Cut}} extrusion)throw new CadValidationException(Strings.RepetitionReplaySelectExtrusion);
            var pattern=new ExtrusionPatternRecipe(seed.Id,extrusion,recipe);
            // 2026-12-14 audit: the replays and the grid keep the count's and the spacing's (or angle's) "=parameter" too.
            return EditorParameterLinks.Wrap(edit is null?new AddExtrusionPatternCommand(source!.Id,pattern,ObjectName.Trim()):new RecomputeCommand(edit.Id,pattern),edit?.Id,LinkPairs);
        }
        if(ReplayHole)
        {
            var seed=edit is null?doc.Features[source!.Producer!.Value]:doc.Features[edit.Inputs.Single()];
            if(seed.Recipe is not HoleRecipe hole)throw new CadValidationException(Strings.RepetitionReplaySelectHole);
            var pattern=new HolePatternRecipe(seed.Id,hole,recipe);
            return EditorParameterLinks.Wrap(edit is null?new AddHolePatternCommand(source!.Id,pattern,ObjectName.Trim()):new RecomputeCommand(edit.Id,pattern),edit?.Id,LinkPairs);
        }
        if(edit is null&&Kind==RepetitionKind.Linear&&SecondCount>1)
        {
            // A grid: the row, then a second linear repetition of the row at right angles in the same frame.
            if(SecondCount>256)throw new CadValidationException(Strings.GridSecondCountRange);
            if(Math.Abs(SecondStep)<1e-7)throw new CadValidationException(Strings.GridSecondStepZero);
            // The second direction is fixed in the frame; on a datum the rows would follow it and the columns would not.
            if(recipe.Datum is not null)throw new CadValidationException(Strings.ResourceManager.GetString("GridNeedsFrame",Strings.Culture)??
                "A grid uses the origin and rotation inputs; clear the datum to make one.");
            var name=ObjectName.Trim();var columns=new RigidTransform3d(frame.Translation,frame.Rotation*Quaterniond.FromAxisAngle(new(0,0,1),Math.PI/2));
            int rows=SecondCount;double spacing=SecondStep;
            // The count and spacing typed are the row's: their links go on the row, linked before the columns are made from it.
            return new ChainedCommand(EditorParameterLinks.Wrap(new AddRepetitionCommand(source!.Id,recipe,name),null,LinkPairs),(before,after)=>
            {
                var row=ChainedCommand.NewBody(before,after);
                var second=new RepetitionRecipe(after.Bodies[row].Geometry,RepetitionKind.Linear,columns,rows,spacing,
                    Enumerable.Range(0,rows).Select(_=>Guid.NewGuid()).ToImmutableArray(),recipe.Output,true,false,null,null,recipe.StylePolicy);
                return new AddRepetitionCommand(row,second,name+" 2");
            });
        }
        ICadDocumentCommand cmd=edit is null?new AddRepetitionCommand(source!.Id,recipe,ObjectName.Trim()):new RecomputeCommand(edit.Id,recipe);
        return EditorParameterLinks.Wrap(cmd,edit?.Id,LinkPairs);
    }
    /// <summary>The frame of the origin and rotation inputs: the exact loaded or picked one while they show it unchanged.</summary>
    private RigidTransform3d ManualFrame()=>loadedLayout is not null&&loadedFrameInputs==FrameInputs?loadedLayout.Frame:
        pickedFrame is {} picked&&picked.Inputs==FrameInputs?picked.Frame:new(new(OriginX,OriginY,OriginZ),Quaterniond.FromEulerDegrees(RotationX,RotationY,RotationZ));
    private void SetFrame(RigidTransform3d frame)
    {
        OriginX=PickedFrames.Shown(frame.Translation.X);OriginY=PickedFrames.Shown(frame.Translation.Y);OriginZ=PickedFrames.Shown(frame.Translation.Z);
        var e=frame.Rotation.ToEulerDegrees();RotationX=PickedFrames.Shown(e.X);RotationY=PickedFrames.Shown(e.Y);RotationZ=PickedFrames.Shown(e.Z);
        pickedFrame=(frame,FrameInputs);
    }
    /// <summary>A mirror takes a plane; the edge pick is for the arrays.</summary>
    private bool CanPickReference(string? pickOn)=>CanEdit&&(pickOn!="Edge"||!IsMirror);
    /// <summary>
    /// Takes the frame from a face or edge picked in the main view, then previews: a mirror the plane of a planar face; a linear repetition
    /// the direction of a straight edge, the normal of a planar face or the axis of a round face or circular edge; a circular one the axis of
    /// a round face, a circular edge or a straight edge.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanPickReference),AllowConcurrentExecutions=true)] private async Task PickReferenceAsync(string? pickOn)
    {
        var topology=pickOn=="Edge"?TopologyKind.Edge:TopologyKind.Face;
        Invalidate();var hint=PickHint;IsPicking=true;Status=hint;
        ModelPick? pick;
        try{pick=await document.PickModelAsync(topology,hint);}
        finally{IsPicking=false;}
        if(disposed)return;
        if(pick is null){if(Status==hint)Status="";return;}
        try
        {
            if(IsStale||document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
            var doc=baseline.Snapshot;
            var part=SelectedFeature?.Feature is {} id?doc.Features[id].PartId:SelectedSource is {} source?doc.Bodies[source.Body].PartId:(DefinitionId?)null;
            if(part is not {} owner||!doc.Bodies.TryGetValue(pick.Body,out var body)||body.PartId!=owner){Status=Strings.RepetitionPickOtherPart;return;}
            var geometry=await document.ResolveModelPickAsync(pick,closing.Token);
            if(disposed||IsStale)return;
            RigidTransform3d? frame=Kind switch
            {
                RepetitionKind.Mirror=>geometry.Kind==PickedGeometryKind.Plane?PickedFrames.OnPlane(geometry.Point,geometry.Direction):null,
                RepetitionKind.Circular=>geometry.Kind==PickedGeometryKind.Plane?null:PickedFrames.OnAxis(geometry.Point,geometry.Direction),
                _=>(RigidTransform3d?)PickedFrames.Along(SelectedDatum?.Datum is {} did?DatumConstructions.InputFrame(doc,owner,did,true):ManualFrame(),geometry.Direction),
            };
            if(frame is not {} picked){Status=IsMirror?Strings.RepetitionPickNeedsPlane:Strings.RepetitionPickNeedsAxis;return;}
            if(SelectedDatum?.Datum is not null)SelectedDatum=Datums[0];
            SetFrame(picked);
            await PreviewCommand.ExecuteAsync(null);
        }
        catch(Exception ex){if(!disposed)Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var edit=await UpdateAssociatedSections.PrepareCommandAsync(BuildCommand(),new(baseline.Snapshot,generation,document.Session.Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
            if(cancel.IsCancellationRequested||disposed||IsStale||document.Session.Generation!=generation){edit.Dispose();return;}
            try{edit.Snapshot.Validate();document.SetSketchPreview(edit.Snapshot);}catch{edit.Dispose();throw;}
            prepared=edit;Status=Strings.ParameterPreviewReady;
            if(RepeatFeatures)await ListCopiesAsync(edit.Snapshot,cancel.Token);
        }
        catch(OperationCanceledException){if(!IsStale)Status="";}
        catch(Exception ex){Status=string.Format(Strings.ParameterError,ex.Message.Contains("STYLES.CONFLICT",StringComparison.Ordinal)?Strings.RepetitionStyleConflict:
            ex.Message.StartsWith("STYLES.",StringComparison.Ordinal)?Strings.RepetitionStyleUnsupported:CadMessageText.Of(ex));}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null)return;IsWorking=true;committing=true;
        var cursor=document.Session.FeatureCursor;
        bool keepsCursor=cursor is not null&&prepared.Snapshot.Features.Count==baseline.Snapshot.Features.Count;
        try{await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,Strings.Repetition,cursor,keepsCursor));document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);}
        catch(Exception ex){Invalidate();IsStale=true;Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        disposed=true;if(IsPicking)document.CancelModelPick();closing.Cancel();Invalidate();document.Session.Changed-=OnChanged;document.Detaching-=OnDetached;
        try{await Task.WhenAll(new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask,PickReferenceCommand.ExecutionTask}.Concat(FeaturePatternTasks()).OfType<Task>());}finally{baseline.Dispose();closing.Dispose();}
    }
}
