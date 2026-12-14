using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>Opens the exploded view editor beside the 3D view.</summary>
public interface IExplodedViewEditorHost {Task ShowAsync(ExplodedViewEditorViewModel editor);}

/// <summary>A direction a step moves along, with its name (+X, −Y …).</summary>
public sealed record ExplodedViewDirectionChoice(Vector3d Value,string Label);

/// <summary>A saved exploded view in the editor's list; its name is edited in place.</summary>
public sealed partial class ExplodedViewRowViewModel:ObservableObject
{
    public Guid Id {get;init;}
    [ObservableProperty] private string name="";
}

/// <summary>One step of the chosen exploded view: a top-level component moved along a direction by a distance (mm).</summary>
public sealed partial class ExplodedViewStepRowViewModel:ObservableObject
{
    public ComponentSlotId Slot {get;init;}
    public Vector3d Direction {get;init;}
    public string Component {get;init;}="";
    public string DirectionText {get;init;}="";
    [ObservableProperty] private double distance;
}

/// <summary>
/// The exploded views of the document (2026-12-14): until now a multi-step exploded view could be saved and played on the ribbon's
/// slider, but nothing made one. Here views are made, renamed and deleted, the chosen one is the one the slider plays, and steps are added
/// by moving the component selected in the 3D view along a direction by a distance; a step's distance is edited in its row. Every change
/// is one undoable step of the document at once (no save or confirm button); while the editor is open the assembly is shown exploded.
/// Only top-level components move, as the saved steps do.
/// </summary>
public sealed partial class ExplodedViewEditorViewModel:ObservableObject,IDisposable
{
    private readonly CadDocumentViewModel document;
    private bool loading,disposed,applying;
    public ObservableCollection<ExplodedViewRowViewModel> Views {get;}=[];
    public ObservableCollection<ExplodedViewStepRowViewModel> Steps {get;}=[];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(DeleteViewCommand),nameof(AddStepCommand))] private ExplodedViewRowViewModel? selectedView;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveStepCommand))] private ExplodedViewStepRowViewModel? selectedStep;
    /// <summary>The directions a step moves along, in the model's axes.</summary>
    private static readonly ExplodedViewDirectionChoice[] AxisDirections=
        [new(new(1,0,0),"+X"),new(new(-1,0,0),"−X"),new(new(0,1,0),"+Y"),new(new(0,-1,0),"−Y"),new(new(0,0,1),"+Z"),new(new(0,0,-1),"−Z")];
    public IReadOnlyList<ExplodedViewDirectionChoice> Directions=>AxisDirections;
    [ObservableProperty] private ExplodedViewDirectionChoice direction=AxisDirections[4];
    /// <summary>How far the next step moves its component, in mm.</summary>
    [ObservableProperty] private double distance=50;
    [ObservableProperty] private string status="";
    public event EventHandler? CloseRequested;

    public ExplodedViewEditorViewModel(CadDocumentViewModel document)
    {
        this.document=document;
        Reload(document.Session.Snapshot.ExplodedViews.Active);
        Status=L("ExplodedViewEditorHint","Select a component in the 3D view, choose a direction and a distance, then add a step. The slider on the ribbon plays the chosen view.");
        document.Session.Changed+=OnDocumentChanged;document.Selection.Changed+=OnSelectionChanged;document.PropertyChanged+=OnDocumentPropertyChanged;
        // The steps are seen only exploded.
        if(document.ExplodeFactor<=0)document.ExplodeFactor=1;
    }
    private void OnDocumentPropertyChanged(object? sender,PropertyChangedEventArgs e)
    {if(e.PropertyName==nameof(CadDocumentViewModel.ExplodeFactor))OnPropertyChanged(nameof(IsExploded));}
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public bool CanEdit=>!disposed&&!document.IsReadOnly&&!document.IsClosingRequested;
    private bool HasView=>CanEdit&&SelectedView is not null;
    private bool HasStep=>CanEdit&&SelectedStep is not null;
    /// <summary>The top-level component the selection in the 3D view belongs to, which the next step moves; null when nothing is selected.</summary>
    public ComponentSlotId? SelectedComponent
    {
        get
        {
            var path=document.Selection.Items.FirstOrDefault()?.Path??document.Selection.Occurrence;
            return path is {Slots.IsEmpty:false}&&path.DocumentId==document.Session.Snapshot.Id?path.Slots[0]:null;
        }
    }
    /// <summary>The name of <see cref="SelectedComponent"/>, or what to do to choose one.</summary>
    public string SelectedComponentText=>SelectedComponent is {} slot?ComponentName(document.Session.Snapshot,slot):
        L("ExplodedViewPickComponent","Select a component in the 3D view.");
    private static string ComponentName(DocumentSnapshot snapshot,ComponentSlotId slot)=>
        ((AssemblyDefinition)snapshot.Definitions[snapshot.RootAssemblyId]).Children.FirstOrDefault(c=>c.Id==slot)?.Name??"?";
    private string DirectionText(Vector3d direction)=>Directions.FirstOrDefault(d=>(d.Value-direction.Normalized()).Length<1e-9)?.Label??
        string.Format(CultureInfo.CurrentCulture,"({0:G4}, {1:G4}, {2:G4})",direction.X,direction.Y,direction.Z);

    private void Reload(Guid? chosen)
    {
        loading=true;
        try
        {
            var book=document.Session.Snapshot.ExplodedViews;
            foreach(var row in Views)row.PropertyChanged-=OnViewRowChanged;
            Views.Clear();
            if(!book.Views.IsDefault)
                foreach(var view in book.Views)
                {
                    var row=new ExplodedViewRowViewModel{Id=view.Id,Name=view.Name};row.PropertyChanged+=OnViewRowChanged;Views.Add(row);
                }
            SelectedView=Views.FirstOrDefault(v=>v.Id==chosen)??Views.FirstOrDefault(v=>v.Id==book.ActiveView?.Id)??Views.FirstOrDefault();
            LoadSteps();
        }
        finally{loading=false;}
    }
    private void LoadSteps()
    {
        var snapshot=document.Session.Snapshot;
        foreach(var row in Steps)row.PropertyChanged-=OnStepRowChanged;
        Steps.Clear();
        if(SelectedView is {} chosen&&snapshot.ExplodedViews.Views.FirstOrDefault(v=>v.Id==chosen.Id) is {} view)
            foreach(var step in view.Steps)
            {
                var row=new ExplodedViewStepRowViewModel{Slot=step.Slot,Direction=step.Direction,Component=ComponentName(snapshot,step.Slot),
                    DirectionText=DirectionText(step.Direction),Distance=step.DistanceMm};
                row.PropertyChanged+=OnStepRowChanged;Steps.Add(row);
            }
        SelectedStep=Steps.LastOrDefault();
    }
    partial void OnSelectedViewChanged(ExplodedViewRowViewModel? value)
    {
        if(loading)return;
        LoadSteps();
        // The chosen view is the one the slider plays.
        if(value is not null&&document.Session.Snapshot.ExplodedViews.Active!=value.Id)_=ApplyAsync(Book() with{Active=value.Id});
    }
    private void OnSelectionChanged(object? sender,EventArgs e){OnPropertyChanged(nameof(SelectedComponent));OnPropertyChanged(nameof(SelectedComponentText));AddStepCommand.NotifyCanExecuteChanged();}
    private void OnDocumentChanged(object? sender,DocumentChangeSet e)
    {
        // An undo, a redo or a change from elsewhere: the lists show the document again.
        if(!applying)Reload(SelectedView?.Id);
        OnPropertyChanged(nameof(SelectedComponentText));
    }
    private void OnViewRowChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(loading||e.PropertyName!=nameof(ExplodedViewRowViewModel.Name)||sender is not ExplodedViewRowViewModel row)return;
        if(string.IsNullOrWhiteSpace(row.Name)){Status=L("ExplodedViewNameEmpty","An exploded view needs a name.");return;}
        _=ApplyAsync(Book());
    }
    private void OnStepRowChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(loading||e.PropertyName!=nameof(ExplodedViewStepRowViewModel.Distance))return;
        _=ApplyAsync(Book());
    }

    /// <summary>The views as the editor shows them, the chosen one with its steps as listed.</summary>
    public ExplodedViewBook Book()
    {
        var saved=document.Session.Snapshot.ExplodedViews;
        var views=Views.Select(row=>
        {
            ImmutableArray<ExplodedViewStep> steps=row==SelectedView?[..Steps.Select(s=>new ExplodedViewStep(s.Slot,s.Direction,s.Distance))]:
                (saved.Views.IsDefault?null:saved.Views.FirstOrDefault(v=>v.Id==row.Id))?.Steps??ImmutableArray<ExplodedViewStep>.Empty;
            return new ExplodedViewDefinition(row.Id,row.Name.Trim(),steps);
        }).ToImmutableArray();
        var active=SelectedView?.Id??saved.Active;
        return new ExplodedViewBook(views,views.Any(v=>v.Id==active)?active:views.FirstOrDefault()?.Id);
    }
    /// <summary>Writes <paramref name="book"/> into the document as one undoable step; a value it refuses is reported and the lists show the document again.</summary>
    private async Task ApplyAsync(ExplodedViewBook book)
    {
        if(!CanEdit)return;
        applying=true;
        try
        {
            await document.Session.ExecuteAsync(new SetExplodedViewsCommand(book));
            Status=L("ExplodedViewApplied","The exploded view is updated.");
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);Reload(SelectedView?.Id);}
        finally{applying=false;}
        if(document.ExplodeFactor<=0)document.ExplodeFactor=1;
        document.RefreshExplodedView();
    }

    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task NewViewAsync()
    {
        int n=Views.Count+1;string name;
        do name=string.Format(CultureInfo.CurrentCulture,L("ExplodedViewDefaultName","Exploded view {0}"),n++);
        while(Views.Any(v=>string.Equals(v.Name.Trim(),name,StringComparison.CurrentCultureIgnoreCase)));
        var row=new ExplodedViewRowViewModel{Id=Guid.NewGuid(),Name=name};
        loading=true;
        try{row.PropertyChanged+=OnViewRowChanged;Views.Add(row);SelectedView=row;LoadSteps();}
        finally{loading=false;}
        await ApplyAsync(Book());
    }
    [RelayCommand(CanExecute=nameof(HasView))] private async Task DeleteViewAsync()
    {
        if(SelectedView is not {} row)return;
        int index=Views.IndexOf(row);
        loading=true;
        try
        {
            row.PropertyChanged-=OnViewRowChanged;Views.Remove(row);
            SelectedView=Views.Count==0?null:Views[Math.Min(index,Views.Count-1)];LoadSteps();
        }
        finally{loading=false;}
        await ApplyAsync(Book());
    }
    private bool CanAddStep=>HasView&&SelectedComponent is not null;
    /// <summary>Moves the selected component along the chosen direction by the distance, as the next step of the chosen view.</summary>
    [RelayCommand(CanExecute=nameof(CanAddStep))] private async Task AddStepAsync()
    {
        if(SelectedView is null||SelectedComponent is not {} slot)return;
        if(!double.IsFinite(Distance)||Distance<0){Status=L("ExplodedViewDistanceInvalid","The distance must be zero or more.");return;}
        var snapshot=document.Session.Snapshot;
        var row=new ExplodedViewStepRowViewModel{Slot=slot,Direction=Direction.Value,Component=ComponentName(snapshot,slot),DirectionText=Direction.Label,Distance=Distance};
        loading=true;
        try{row.PropertyChanged+=OnStepRowChanged;Steps.Add(row);SelectedStep=row;}
        finally{loading=false;}
        await ApplyAsync(Book());
        // The slider at its end shows the whole view, the new step too.
        document.ExplodeFactor=1;
    }
    [RelayCommand(CanExecute=nameof(HasStep))] private async Task RemoveStepAsync()
    {
        if(SelectedStep is not {} row)return;
        int index=Steps.IndexOf(row);
        loading=true;
        try{row.PropertyChanged-=OnStepRowChanged;Steps.Remove(row);SelectedStep=Steps.Count==0?null:Steps[Math.Min(index,Steps.Count-1)];}
        finally{loading=false;}
        await ApplyAsync(Book());
    }
    /// <summary>Shows the assembly as it is assembled or exploded, as the slider at either end does.</summary>
    public bool IsExploded
    {
        get=>document.ExplodeFactor>0;
        set=>document.ExplodeFactor=value?1:0;
    }
    [RelayCommand] private void Close()=>CloseRequested?.Invoke(this,EventArgs.Empty);
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        document.Session.Changed-=OnDocumentChanged;document.Selection.Changed-=OnSelectionChanged;document.PropertyChanged-=OnDocumentPropertyChanged;
        foreach(var row in Views)row.PropertyChanged-=OnViewRowChanged;
        foreach(var row in Steps)row.PropertyChanged-=OnStepRowChanged;
    }
}
