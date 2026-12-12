using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;

namespace Cadoryx.ViewModels;

public interface ISurfaceEditorHost {Task ShowAsync(SurfaceEditorViewModel editor);}
public sealed partial class SurfaceBodyChoice(BodyId body,string label,BodyKind kind):ObservableObject
{
    public BodyId Body {get;}=body;
    public BodyKind Kind {get;}=kind;
    public string Label {get;}=label;
    [ObservableProperty] private bool isSelected;
}

/// <summary>
/// Surface sew/trim/extend/fill and controlled repair. Preview prepares the exact edit against a captured
/// document state and reports what changed; only Confirm commits that same prepared state.
/// </summary>
public partial class SurfaceEditorViewModel:ObservableObject,IAsyncDisposable
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private Task? disposal;
    private bool disposed,committing,loading;
    public IReadOnlyList<ExtrusionChoice<SurfaceEditOperation>> Operations {get;}=
    [
        new(SurfaceEditOperation.Sew,L("SurfaceSew","Sew")),new(SurfaceEditOperation.Trim,L("SurfaceTrim","Trim")),
        new(SurfaceEditOperation.Extend,L("SurfaceExtend","Extend")),new(SurfaceEditOperation.Fill,L("SurfaceFill","Fill boundary")),
        new(SurfaceEditOperation.Repair,L("SurfaceRepair","Repair")),new(SurfaceEditOperation.Unfold,L("SheetMetalUnfold","Unfold sheet-metal body")),
        new(SurfaceEditOperation.Deform,L("SurfaceDeform","Move control point")),new(SurfaceEditOperation.Analyze,L("SurfaceAnalyze","Continuity analysis")),new(SurfaceEditOperation.ReplaceFace,L("SurfaceReplaceFace","Replace face"))
    ];
    public ObservableCollection<SurfaceBodyChoice> Bodies {get;}=[];
    public IReadOnlyList<SurfaceBodyChoice> Tools=>Bodies.ToArray();
    public IReadOnlyList<ExtrusionChoice<int>> Continuities {get;}=
        [new(0,L("SurfaceContinuityG0","G0 (position)")),new(1,L("SurfaceContinuityG1","G1 (tangent to the sheet)")),new(2,L("SurfaceContinuityG2","G2 (curvature)"))];
    [ObservableProperty] private SurfaceEditOperation operation;
    [ObservableProperty] private SurfaceBodyChoice? selectedBody;
    [ObservableProperty] private SurfaceBodyChoice? selectedTool;
    [ObservableProperty] private double tolerance=0.01;
    [ObservableProperty] private double extendLength=5;
    [ObservableProperty] private bool makeSolid,keepInside,extendUMin=true,extendUMax=true,extendVMin=true,extendVMax=true,extendFreeBoundary;
    public bool CanChooseExtendSides=>!ExtendFreeBoundary;
    partial void OnExtendFreeBoundaryChanged(bool value)=>OnPropertyChanged(nameof(CanChooseExtendSides));
    [ObservableProperty] private int boundaryIndex,fillContinuity;
    [ObservableProperty] private int unfoldFixedFace;
    [ObservableProperty] private int deformPole;
    [ObservableProperty] private int replaceFaceIndex=-1;
    [ObservableProperty] private double deformDistance=2;
    [ObservableProperty] private double unfoldKFactor=0.44;
    [ObservableProperty] private string objectName="";
    [ObservableProperty] private string status="";
    [ObservableProperty] private string report="";
    [ObservableProperty] private bool isWorking,isStale;
    public event EventHandler? CloseRequested;
    public bool IsSew=>Operation==SurfaceEditOperation.Sew;
    public bool IsTrim=>Operation==SurfaceEditOperation.Trim;
    public bool IsReplaceFace=>Operation==SurfaceEditOperation.ReplaceFace;
    /// <summary>Trim and replace face take a second (tool or replacement) body.</summary>
    public bool UsesTool=>IsTrim||IsReplaceFace;
    /// <summary>Trimming takes a solid or a sheet; replacing a face takes the sheet that replaces it.</summary>
    public string ToolLabel=>IsReplaceFace?Strings.SurfaceReplacementSheet:Strings.SurfaceTrimTool;
    private static string KindText(BodyKind kind)=>kind switch
    {
        BodyKind.Solid=>Strings.Solid,BodyKind.Sheet=>Strings.Sheet,BodyKind.Wire=>Strings.Wire,BodyKind.Compound=>Strings.Compound,BodyKind.Mesh=>Strings.Mesh,_=>Strings.Empty
    };
    public bool IsExtend=>Operation==SurfaceEditOperation.Extend;
    public bool IsFill=>Operation==SurfaceEditOperation.Fill;
    public bool IsUnfold=>Operation==SurfaceEditOperation.Unfold;
    public bool IsDeform=>Operation==SurfaceEditOperation.Deform;
    /// <summary>Analysis only reports; nothing is committed.</summary>
    public bool IsAnalyze=>Operation==SurfaceEditOperation.Analyze;
    public bool UsesTolerance=>Operation is SurfaceEditOperation.Sew or SurfaceEditOperation.Repair;
    public bool UsesSingleBody=>!IsSew;
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanConfirm=>CanEdit&&prepared is not null&&!IsAnalyze;
    public string Hint=>Operation switch
    {
        SurfaceEditOperation.Sew=>L("SurfaceSewHint","Tick the sheets to sew. Make solid requires one closed shell."),
        SurfaceEditOperation.Trim=>L("SurfaceTrimHint","Choose the sheet and a solid or sheet tool. A solid keeps the part outside or inside it; a sheet keeps the side its normal points to, or the other side."),
        SurfaceEditOperation.Extend=>L("SurfaceExtendHint","Choose a sheet: pick the sides of a single face, or extend every free side of a multi-face sheet."),
        SurfaceEditOperation.Fill=>L("SurfaceFillHint","Choose an open sheet; boundary 0 is its largest closed free boundary."),
        SurfaceEditOperation.Unfold=>L("SurfaceUnfoldHint","Choose a uniform-thickness solid of planar faces joined by cylindrical bends (for example an imported part); face 0 is its largest planar face and stays in place."),
        SurfaceEditOperation.Deform=>L("SurfaceDeformHint","Choose a single untrimmed face; control point N (row by row) moves the distance along the surface normal and the face follows smoothly."),
        SurfaceEditOperation.Analyze=>L("SurfaceAnalyzeHint","Preview reports the G0 gap, G1 angle and curvature jump across every shared edge; nothing is changed."),
        SurfaceEditOperation.ReplaceFace=>L("SurfaceReplaceFaceHint","Choose the solid and a replacement sheet that covers the face; face −1 is the face nearest to the sheet. The solid is extended up to or cut back to the sheet."),
        _=>L("SurfaceRepairHint","Preview reports validity and topology changes before anything is committed.")
    };

    public SurfaceEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,SurfaceEditOperation initial=SurfaceEditOperation.Sew)
    {
        if(!Enum.IsDefined(initial))throw new ArgumentOutOfRangeException(nameof(initial));
        this.document=document;this.kernel=kernel;baseline=document.Session.Capture();generation=document.Session.Generation;loading=true;
        try
        {
            var doc=baseline.Snapshot;
            foreach(var body in doc.Bodies.Values.Where(b=>b.Producer is {} p&&doc.Features.TryGetValue(p,out var f)&&!f.IsStale&&!f.IsSuppressed&&
                b.Geometry.Kind is BodyKind.Solid or BodyKind.Sheet or BodyKind.Compound&&!doc.Layers[b.LayerId].IsLocked&&!doc.ExternalParts.ContainsKey(b.PartId))
                .OrderBy(b=>b.Name,StringComparer.CurrentCulture))
            {
                var choice=new SurfaceBodyChoice(body.Id,doc.Definitions[body.PartId].Name+" · "+body.Name+" ("+KindText(body.Geometry.Kind)+")",body.Geometry.Kind);
                choice.PropertyChanged+=OnChoiceChanged;Bodies.Add(choice);
            }
            var selected=document.Selection.Items.Select(i=>i.BodyId).ToArray();
            foreach(var choice in Bodies)choice.IsSelected=selected.Contains(choice.Body);
            SelectedBody=Bodies.FirstOrDefault(b=>selected.FirstOrDefault()==b.Body)??Bodies.FirstOrDefault(b=>b.Kind==BodyKind.Sheet)??Bodies.FirstOrDefault();
            SelectedTool=Tools.FirstOrDefault(b=>selected.Skip(1).Contains(b.Body))??Tools.FirstOrDefault(b=>b!=SelectedBody);
            Operation=initial;ObjectName=Operations.Single(o=>o.Value==initial).Label;
            document.Session.Changed+=OnDocumentChanged;document.Detaching+=OnDetached;
        }
        catch{baseline.Dispose();throw;}
        finally{loading=false;}
        ShowPickBody();
    }

    private void OnChoiceChanged(object? sender,PropertyChangedEventArgs e){if(e.PropertyName==nameof(SurfaceBodyChoice.IsSelected))Edited();}
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        OnPickPropertyChanged(e.PropertyName);
        if(e.PropertyName is nameof(Status) or nameof(Report) or nameof(CanEdit) or nameof(CanConfirm)||IsPickNotification(e.PropertyName))return;
        if(e.PropertyName==nameof(Operation))
        {
            foreach(var name in new[]{nameof(IsSew),nameof(IsTrim),nameof(IsReplaceFace),nameof(UsesTool),nameof(ToolLabel),nameof(IsExtend),nameof(IsFill),nameof(IsUnfold),nameof(IsDeform),nameof(IsAnalyze),nameof(CanConfirm),nameof(UsesTolerance),nameof(UsesSingleBody),nameof(Hint)})OnPropertyChanged(name);
            if(!loading){if(ObjectName.Trim().Length==0||Operations.Any(o=>o.Label==ObjectName.Trim()))ObjectName=Operations.Single(o=>o.Value==Operation).Label;Status="";}
        }
        if(e.PropertyName is nameof(IsWorking) or nameof(IsStale)){Notify();return;}
        Edited();
    }
    private void Edited(){if(loading)return;Invalidate();Notify();}
    private void Notify()
    {
        OnPropertyChanged(nameof(CanEdit));OnPropertyChanged(nameof(CanConfirm));
        PreviewCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();
    }
    private void Invalidate(){cancellation?.Cancel();var previous=prepared;prepared=null;if(!disposed||previous is not null)document.SetSketchPreview(null);previous?.Dispose();}

    public SurfaceEditCommand BuildCommand()
    {
        var name=ObjectName.Trim();
        if(IsSew)
        {
            var sheets=Bodies.Where(b=>b.IsSelected).Select(b=>b.Body).ToArray();
            if(sheets.Length==0)throw new CadValidationException(L("SurfaceChooseBodies","Choose the bodies to operate on."));
            return new(SurfaceEditOperation.Sew,sheets,Tolerance,MakeSolid?1:0,name);
        }
        var body=SelectedBody?.Body??throw new CadValidationException(L("SurfaceChooseBodies","Choose the bodies to operate on."));
        return Operation switch
        {
            SurfaceEditOperation.Trim=>new(Operation,[body,SelectedTool?.Body??throw new CadValidationException(L("SurfaceChooseTool","Choose a trimming tool body."))],
                0,KeepInside?(int)SurfaceTrimKeep.Inside:(int)SurfaceTrimKeep.Outside,name),
            SurfaceEditOperation.Extend=>new(Operation,[body],ExtendLength,ExtendFreeBoundary?SurfaceEditRecipe.FreeBoundary:
                (ExtendUMin?1:0)|(ExtendUMax?2:0)|(ExtendVMin?4:0)|(ExtendVMax?8:0),name),
            SurfaceEditOperation.Fill=>new(Operation,[body],FillContinuity,BoundaryIndex,name),
            SurfaceEditOperation.Unfold=>new(Operation,[body],UnfoldKFactor,UnfoldFixedFace,name),
            SurfaceEditOperation.Deform=>new(Operation,[body],DeformDistance,DeformPole,name),
            SurfaceEditOperation.Analyze=>new(Operation,[body],0,0,name),
            SurfaceEditOperation.ReplaceFace=>new(Operation,[body,SelectedTool?.Body??throw new CadValidationException(L("SurfaceChooseReplacement","Choose the replacement sheet."))],0,ReplaceFaceIndex,name),
            _=>new(Operation,[body],Tolerance,0,name)
        };
    }

    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();Report="";
        if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var command=BuildCommand();
            var candidate=await UpdateAssociatedSections.PrepareCommandAsync(command,new(baseline.Snapshot,generation,document.Session.Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
            if(cancel.IsCancellationRequested||disposed||IsStale||document.Session.Generation!=generation){candidate.Dispose();return;}
            try
            {
                candidate.Snapshot.Validate();
                var feature=candidate.Snapshot.Features.Values.Single(f=>!baseline.Snapshot.Features.ContainsKey(f.Id));
                var geometry=feature.Result;
                var lines=new List<string>{$"{KindText(geometry.Kind)}  ·  {(geometry.Kind==BodyKind.Solid?$"V = {geometry.VolumeMm3:0.###} mm³":"")}".TrimEnd(' ','·')};
                lines.AddRange(command.Diagnostics.Where(d=>d.Code!="HISTORY.UNSUPPORTED").Select(d=>d.Message));
                Report=string.Join(Environment.NewLine,lines);
                document.SetSketchPreview(candidate.Snapshot);
            }
            catch{candidate.Dispose();throw;}
            prepared=candidate;Status=Strings.ParameterPreviewReady;
        }
        catch(OperationCanceledException){if(!IsStale)Status="";}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;Notify();}
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null)return;IsWorking=true;committing=true;
        var cursor=document.Session.FeatureCursor;
        bool keepsCursor=cursor is not null&&prepared.Snapshot.Features.Count==baseline.Snapshot.Features.Count;
        try{await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,ObjectName.Trim(),cursor,keepsCursor));document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);}
        catch(Exception e){Invalidate();IsStale=true;Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();Notify();CloseRequested?.Invoke(this,EventArgs.Empty);}
    private void OnDocumentChanged(object? sender,DocumentChangeSet e){if(!committing){IsStale=true;Invalidate();Status=Strings.Stale;}}
    private void OnDetached(object? sender,EventArgs e){IsStale=true;Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        Invalidate();disposed=true;StopPicks();Notify();document.Session.Changed-=OnDocumentChanged;document.Detaching-=OnDetached;
        foreach(var choice in Bodies)choice.PropertyChanged-=OnChoiceChanged;
        try{await Task.WhenAll(new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();}
    }
}
