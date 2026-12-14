using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>Opens the thread editor; the hole editor's host opens it too (2026-12-09).</summary>
public interface IThreadFeatureEditorHost {Task ShowAsync(ThreadFeatureEditorViewModel editor);}
public sealed record ThreadFeatureChoice(FeatureId? Feature,string Label);

/// <summary>
/// A thread on a cylindrical face of a shaft or a hole (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2): the face is picked in the
/// main view, the sizes of the thread tables that fit its diameter are offered (the major diameter on a shaft, the tap drill in a hole), and
/// the thread runs its length from the end nearer the click, drawn or (metric and unified sizes) modeled. Changes are previewed by
/// themselves; Enter keeps them, Esc cancels, as in the hole editor.
/// </summary>
public partial class ThreadFeatureEditorViewModel:ObservableObject,IAsyncDisposable
{
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private Task? disposal;
    private bool disposed,loading,committing;
    private readonly CancellationTokenSource closing=new();
    /// <summary>The body and the face the thread goes on, in the body's coordinates.</summary>
    private (BodyId Body,GeometryAssetRef Geometry,RigidTransform3d Frame,double Diameter,double Length,bool External)? face;
    private IReadOnlyList<string> sizes=[];
    private string? size;
    public IReadOnlyList<ThreadFeatureChoice> Features {get;}
    public IReadOnlyList<HoleThreadHandChoice> Hands {get;}=[new(ThreadHand.Right,Strings.HoleThreadRight),new(ThreadHand.Left,Strings.HoleThreadLeft)];
    public IReadOnlyList<HoleThreadRepresentationChoice> Representations {get;}=
        [new(ThreadHoleRepresentation.Symbolic,Strings.ThreadFeatureSymbolic),new(ThreadHoleRepresentation.Modeled,Strings.ThreadFeatureModeled)];
    [ObservableProperty] private ThreadFeatureChoice? selectedFeature;
    [ObservableProperty] private string objectName=Strings.RibbonThread;
    [ObservableProperty] private double length=10;
    [ObservableProperty] private ThreadHand hand;
    [ObservableProperty] private ThreadHoleRepresentation representation;
    [ObservableProperty] private bool isWorking,isStale,isPicking;
    [ObservableProperty] private string status="";
    /// <summary>The thread sizes that fit the picked face.</summary>
    public IReadOnlyList<string> Sizes=>sizes;
    // A picker that loses its list sets null: that is no choice and is ignored.
    public string? Size {get=>size;set{if(value is null||value==size)return;size=value;OnPropertyChanged();}}
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanConfirm=>CanEdit&&prepared is not null;
    public bool IsNew=>SelectedFeature?.Feature is null;
    public bool HasFace=>face is not null;
    public bool HasSizes=>sizes.Count>0;
    /// <summary>Only the 60° metric and unified threads are modeled.</summary>
    public bool CanModel=>Row() is {CanModel:true};
    public string FaceDescription=>face is not {} f?Strings.ThreadFeatureNoFace:
        string.Format(CultureInfo.CurrentCulture,f.External?Strings.ThreadFeatureShaft:Strings.ThreadFeatureHole,Mm(f.Diameter),Mm(f.Length));
    public string SizeDescription=>Row() is {} t?t.Size+" · P "+Mm(t.PitchMm)+" mm"+(face is {External:true}?" · ⌀"+Mm(t.MajorMm)+" mm":t.PilotMm is {} pilot?" · ⌀"+Mm(pilot)+" mm":""):
        face is {} f?string.Format(CultureInfo.CurrentCulture,Strings.ThreadFeatureNoSize,Mm(f.Diameter)):"";
    private static string Mm(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
    public event EventHandler? CloseRequested;

    public ThreadFeatureEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,FeatureId? feature=null)
    {
        this.document=document;this.kernel=kernel;baseline=document.Session.Capture();generation=document.Session.Generation;
        Features=[new(null,Strings.ThreadFeatureNew),..baseline.Snapshot.Features.Values.Where(f=>f.Recipe is ThreadFeatureRecipe&&!f.IsStale&&!f.IsSuppressed&&document.IsEditableAtCursor(f.Id))
            .Select(f=>new ThreadFeatureChoice(f.Id,baseline.Snapshot.Definitions[f.PartId].Name+" · "+f.Name))];
        SelectedFeature=Features.FirstOrDefault(f=>f.Feature==feature)??Features[0];
        document.InvalidatePreview();document.Session.Changed+=OnChanged;document.Detaching+=OnDetached;
    }
    private ThreadSize? Row()=>face is {} f&&size is {} chosen?ThreadCatalogs.Fitting(f.Diameter,f.External).FirstOrDefault(s=>s.Size==chosen):null;
    partial void OnSelectedFeatureChanged(ThreadFeatureChoice? value)
    {
        loading=true;
        try
        {
            if(value?.Feature is {} id)
            {
                var f=baseline.Snapshot.Features[id];var r=(ThreadFeatureRecipe)f.Recipe;ObjectName=f.Name;
                // The face's length is not stored: the thread's own length stands for it until the face is picked again.
                face=(f.OutputBodyId,r.Source,r.Frame,r.DiameterMm,r.Thread.DepthMm,r.External);RefreshSizes();Size=r.Size.Size;
                Length=r.Thread.DepthMm;Hand=r.Thread.Hand;Representation=r.Thread.Representation;
            }
            else{ObjectName=Strings.RibbonThread;face=null;RefreshSizes();}
        }
        finally{loading=false;Invalidate();Notify();}
    }
    private void RefreshSizes()
    {
        var next=face is {} f?ThreadCatalogs.Fitting(f.Diameter,f.External).Select(s=>s.Size).ToArray():[];
        bool replaced=!sizes.SequenceEqual(next);
        if(replaced){sizes=next;OnPropertyChanged(nameof(Sizes));}
        // A picker whose list was replaced shows its choice again.
        if(size is null||!sizes.Contains(size)){size=sizes.FirstOrDefault();OnPropertyChanged(nameof(Size));}else if(replaced)OnPropertyChanged(nameof(Size));
    }
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName is nameof(Size)&&!loading&&!CanModel&&Representation==ThreadHoleRepresentation.Modeled)Representation=ThreadHoleRepresentation.Symbolic;
        if(e.PropertyName is nameof(Size) or nameof(Length) or nameof(Hand) or nameof(Representation) or nameof(ObjectName))
        {if(!loading)Invalidate();Notify();}
        else if(e.PropertyName is nameof(IsWorking) or nameof(IsStale))Notify();
    }
    private void Notify()
    {
        foreach(string name in new[]{nameof(CanEdit),nameof(CanConfirm),nameof(IsNew),nameof(HasFace),nameof(HasSizes),nameof(CanModel),nameof(FaceDescription),nameof(SizeDescription)})
            OnPropertyChanged(name);
        PreviewCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();PickFaceCommand.NotifyCanExecuteChanged();
    }
    private void Invalidate(){cancellation?.Cancel();prepared?.Dispose();prepared=null;document.SetSketchPreview(null);OnPropertyChanged(nameof(CanConfirm));ConfirmCommand.NotifyCanExecuteChanged();}
    private void OnChanged(object? sender,DocumentChangeSet change){if(!committing){IsStale=true;Invalidate();Status=Strings.Stale;}}
    private void OnDetached(object? sender,EventArgs e){IsStale=true;Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    private ICadDocumentCommand BuildCommand()
    {
        var doc=baseline.Snapshot;FeatureDefinition? edit=SelectedFeature?.Feature is {} id?doc.Features[id]:null;
        if(face is not {} f)throw new CadValidationException(Strings.ThreadFeatureNoFace);
        var row=Row()??throw new CadValidationException(string.Format(CultureInfo.CurrentCulture,Strings.ThreadFeatureNoSize,Mm(f.Diameter)));
        var spec=MetricThreadHoles.Create(row,Hand,false,Length,CanModel?Representation:ThreadHoleRepresentation.Symbolic,external:f.External);
        // An edited thread keeps its face; it is cut from its source's current result.
        var source=edit is null?f.Geometry:doc.Features[edit.Inputs.Single()].Result;
        var recipe=new ThreadFeatureRecipe(source,f.Frame,f.Diameter,f.External,spec);recipe.Validate();
        return edit is null?new AddThreadFeatureCommand(f.Body,recipe,ObjectName.Trim()):new RecomputeCommand(edit.Id,recipe);
    }
    /// <summary>Picks the cylindrical face in the main view: its diameter gives the sizes, the click the end the thread starts from.</summary>
    [RelayCommand(CanExecute=nameof(CanEdit),AllowConcurrentExecutions=true)] private async Task PickFaceAsync()
    {
        Invalidate();IsPicking=true;Status=Strings.ThreadFeaturePickHint;
        ModelPick? pick;
        try{pick=await document.PickModelAsync(TopologyKind.Face,Strings.ThreadFeaturePickHint);}
        finally{IsPicking=false;}
        if(disposed)return;
        if(pick is null){if(Status==Strings.ThreadFeaturePickHint)Status="";return;}
        try
        {
            if(IsStale||document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
            var doc=baseline.Snapshot;
            if(document.GeometryKernel is not IThreadFaceReader reader||pick.LocalPoint is not {} clicked||!doc.Bodies.TryGetValue(pick.Body,out var body)){Status=Strings.ThreadFeaturePickHint;return;}
            // An edited thread stays on its own body; a new one goes on the current output of a feature.
            if(SelectedFeature?.Feature is {} id?doc.Features[id].OutputBodyId!=pick.Body:body.Producer is not {} producer||doc.Features[producer].IsStale||doc.Features[producer].IsSuppressed)
            {Status=Strings.HoleSelectSource;return;}
            // The face is read on the body shown, where it was picked; an edited thread is still cut from its source's current result.
            var geometry=body.Geometry;
            var read=await reader.ReadThreadFaceAsync(geometry,pick.Index,pick.Fingerprint,clicked,document.Session.Assets,closing.Token);
            if(disposed||IsStale)return;
            face=(pick.Body,geometry,read.Frame,read.DiameterMm,read.LengthMm,read.External);
            loading=true;
            try{RefreshSizes();if(Length>read.LengthMm)Length=Math.Round(read.LengthMm,3);}
            finally{loading=false;}
            Notify();
            if(HasSizes)await PreviewCommand.ExecuteAsync(null);else Status=SizeDescription;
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
        }
        catch(OperationCanceledException){if(!IsStale)Status="";}
        catch(Exception ex){Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null)return;IsWorking=true;committing=true;
        var cursor=document.Session.FeatureCursor;
        bool keepsCursor=cursor is not null&&prepared.Snapshot.Features.Count==baseline.Snapshot.Features.Count;
        try{await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,Strings.RibbonThread,cursor,keepsCursor));document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);}
        catch(Exception ex){Invalidate();IsStale=true;Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        disposed=true;if(IsPicking)document.CancelModelPick();closing.Cancel();Invalidate();document.Session.Changed-=OnChanged;document.Detaching-=OnDetached;
        try{await Task.WhenAll(new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask,PickFaceCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();closing.Dispose();}
    }
}
