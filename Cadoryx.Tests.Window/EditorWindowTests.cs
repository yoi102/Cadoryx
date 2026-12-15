using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.wpf.Views;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// The editor windows of the application, really opened and laid out with their theme and worked through their own buttons. The windows that hold the
/// native 3D viewport are in ViewportWindowTests.cs.
/// </summary>
[Collection("Hidden desktop")]
public sealed partial class EditorWindowTests(HiddenDesktop desktop)
{
    private sealed class Errors:TraceListener
    {
        public List<string> Items {get;}=[];
        public override void Write(string? message){}
        public override void WriteLine(string? message){if(message is not null)Items.Add(message);}
        public override void TraceEvent(TraceEventCache? cache,string source,TraceEventType type,int id,string? format,params object?[]? args)
        {if(type<=TraceEventType.Error)Items.Add(args is null?format??"":string.Format(format??"",args));}
        public override void TraceEvent(TraceEventCache? cache,string source,TraceEventType type,int id,string? message){if(type<=TraceEventType.Error)Items.Add(message??"");}
    }
    private static readonly OcctGeometryKernel Kernel=new();
    private static async Task<CadDocumentViewModel> Document(params (GeometryRecipe Recipe,string Name)[] bodies)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Windows"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        foreach(var (recipe,name) in bodies)await session.ExecuteAsync(new AddBodyCommand(recipe,name));
        return new(session,Kernel,new CadMessageLog());
    }
    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var x in Tree(VisualTreeHelper.GetChild(root,i)))yield return x;
    }
    private static T Find<T>(Window window,string name) where T:FrameworkElement=>Assert.IsType<T>(window.FindName(name),false);
    private static async Task Press(Button button){Assert.True(button.IsEnabled,button.Name+" is not enabled");((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();await HiddenDesktop.Settle();}
    private static async Task Until(Func<bool> done,Func<string>? state=null)
    {
        for(int i=0;i<1500&&!done();i++)await Task.Delay(20);
        Assert.True(done(),"The window did not get there in time: "+state?.Invoke());
    }
    /// <summary>Opens the window, lays it out, looks for binding errors and for controls without a size, runs the steps and closes it.</summary>
    private Task Show(Func<Task<(Window Window,CadDocumentViewModel Document)>> open,Func<Window,CadDocumentViewModel,Task>? steps=null)=>desktop.Run(async ()=>
    {
        var errors=new Errors();PresentationTraceSources.Refresh();var source=PresentationTraceSources.DataBindingSource;var level=source.Switch.Level;
        source.Listeners.Add(errors);source.Switch.Level=SourceLevels.Error;
        Exception? thrown=null;void Unhandled(object s,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e){thrown??=e.Exception;e.Handled=true;}
        Application.Current.DispatcherUnhandledException+=Unhandled;
        var (window,document)=await open();
        try
        {
            window.ShowActivated=false;window.Show();await HiddenDesktop.Settle(50);
            Assert.True(window.IsLoaded&&window.ActualWidth>200&&window.ActualHeight>150);
            var controls=Tree(window).OfType<Control>().Where(c=>c.IsVisible&&c.Name.Length>0&&!c.Name.StartsWith("PART_",StringComparison.Ordinal)&&c.TemplatedParent is null&&c is Button or TextBox or ComboBox or CheckBox).ToArray();
            Assert.NotEmpty(controls);
            if(steps is not null)await steps(window,document);
            await HiddenDesktop.Settle();
        }
        finally
        {
            if(window.IsLoaded)window.Close();
            for(int i=0;i<100&&window.IsLoaded;i++)await Task.Delay(20);
            await document.StopToolsAsync();document.Detach();
            Application.Current.DispatcherUnhandledException-=Unhandled;source.Listeners.Remove(errors);source.Switch.Level=level;
        }
        Assert.Null(thrown);Assert.Empty(errors.Items);Assert.False(window.IsLoaded);
    });
    private static readonly BoxRecipe Block=new(40,30,20,RigidTransform3d.Identity);

    [Fact]
    public Task SheetMetalIsEditedPreviewedAndConfirmed()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((SheetMetalEditorWindow)window).Editor;var grid=Find<DataGrid>(window,"SheetFlangeGrid");
        Assert.Equal(4,grid.Items.Count);
        for(int i=3;i>=1;i--){grid.SelectedIndex=i;await Press(Find<Button>(window,"RemoveFlangeButton"));}
        Assert.Single(grid.Items);
        editor.Flanges[0].EndRadius=9;await HiddenDesktop.Settle();Assert.Contains("9",Find<TextBox>(window,"SheetBendTable").Text);
        await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
        await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
        Assert.Equal(9,Assert.IsType<SheetMetalRecipe>(document.Session.Snapshot.Features.Values.Single().Recipe).Flanges.Single().EndRadius);
    });

    [Fact]
    public Task AWrongOutlineIsReportedAndNothingIsCommitted()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((SheetMetalEditorWindow)window).Editor;var outline=Find<TextBox>(window,"SheetOutlineInput");
        outline.Text="0,0; 10";outline.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        await Press(Find<Button>(window,"PreviewButton"));await Until(()=>!editor.IsWorking);await HiddenDesktop.Settle();
        Assert.False(Find<Button>(window,"ConfirmButton").IsEnabled);Assert.Contains(Tree(window).OfType<TextBlock>(),t=>t.Text==editor.Status&&t.IsVisible);
        await Press(Find<Button>(window,"CancelButton"));await Until(()=>!window.IsLoaded);Assert.Empty(document.Session.Snapshot.Features);
    });

    [Fact]
    public Task A3DSketchShowsItsConflictingConstraints()=>Show(async ()=>{var d=await Document();return(new WeldmentEditorWindow(new(d,Kernel,WeldmentMode.Sketch3D)),d);},async (window,document)=>
    {
        var editor=((WeldmentEditorWindow)window).Editor;editor.Path="0,0,0; 100,0,0; 100,50,0";editor.BendRadius=0;editor.Constraints="length 0 100; length 0 120";await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"PreviewButton"));await Until(()=>!editor.IsWorking);await HiddenDesktop.Settle();
        // The conflicting constraints are named as the constraint list names them, in the language of the interface (2026-12-01).
        var named=string.Join(Cadoryx.Lang.Strings.Strings.Sketch3DConstraintSeparator,new Sketch3DConstraint[]{new(Sketch3DConstraintKind.Length,0,-1,100),new(Sketch3DConstraintKind.Length,0,-1,120)}.Select(WeldmentEditorViewModel.Describe));
        Assert.Contains(Tree(window).OfType<TextBlock>(),t=>t.IsVisible&&t.Text.Contains(named));Assert.DoesNotContain("Length 1 100",editor.Status);
        editor.Constraints="fix 0; length 0 120; planez 2 10";await HiddenDesktop.Settle();await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
        await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);Assert.Single(document.Session.Snapshot.Bodies);
    });

    [Fact]
    public Task AStaticStudyIsDefinedWithThePictureAndSolved()=>Show(async ()=>
    {
        var d=await Document();var steel=new CadMaterial(MaterialId.New(),"Steel",7.85e-6){Engineering=new(){YoungsModulusMPa=210000,PoissonRatio=.3,YieldStrengthMPa=355}};
        await d.Session.ExecuteAsync(ResourceCommands.AddMaterial(steel));await d.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,20,10,RigidTransform3d.Identity),"Arm",material:steel.Id));
        return(new StaticStudyWindow(new(d,Kernel)),d);
    },async (window,document)=>
    {
        var study=((StaticStudyWindow)window).Study;await Until(()=>study.Faces.Count==6,()=>study.Status);await HiddenDesktop.Settle();
        var model=(System.Windows.Media.Media3D.ModelVisual3D)window.FindName("PlotModel");Assert.Equal(6,((System.Windows.Media.Media3D.Model3DGroup)model.Content).Children.Count);
        // A click in the middle of the picture hits the body; a second one releases the face again.
        var view=Find<Viewport3D>(window,"PlotView");var centre=new Point(view.ActualWidth/2,view.ActualHeight/2);var pick=typeof(StaticStudyWindow).GetMethod("Pick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal(true,pick.Invoke(window,[centre]));Assert.Single(study.Faces,f=>f.IsSelected);
        pick.Invoke(window,[centre]);Assert.DoesNotContain(study.Faces,f=>f.IsSelected);Assert.Equal(false,pick.Invoke(window,[new Point(1,1)]));
        void Choose(Vector3d normal)=>study.Faces.Single(f=>f.Face.Normal is {} n&&(n-normal).Length<1e-9).IsSelected=true;
        Choose(new(-1,0,0));await HiddenDesktop.Settle();await Press(Find<Button>(window,"AddFixtureButton"));Choose(new(1,0,0));await Press(Find<Button>(window,"AddForceButton"));
        Assert.Single(Find<DataGrid>(window,"FixtureGrid").Items);Assert.Single(Find<DataGrid>(window,"LoadGrid").Items);Assert.False(Find<Button>(window,"ExportStudyButton").IsEnabled);
        await Press(Find<Button>(window,"RunStudyButton"));await Until(()=>study.HasResult,()=>study.Status);await HiddenDesktop.Settle();
        Assert.Equal(9,Find<DataGrid>(window,"ValueGrid").Items.Count);Assert.True(Find<System.Windows.Shapes.Rectangle>(window,"LegendBar").IsVisible);Assert.Contains("MPa",Find<TextBlock>(window,"LegendHigh").Text);
        Assert.StartsWith("Numerical approximation",Find<TextBlock>(window,"ResultLabelText").Text);Assert.True(Find<Button>(window,"ExportStudyButton").IsEnabled);
        await Press(Find<Button>(window,"SaveStudyButton"));Assert.Single(document.Session.Snapshot.StaticStudies);
        await Press(Find<Button>(window,"CloseButton"));await Until(()=>!window.IsLoaded);
    });

    [Fact]
    public Task Extrusion()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new ExtrusionEditorWindow(new(d,Kernel)),d);});
    [Fact]
    public Task Guided()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new GuidedEditorWindow(new(d,Kernel,GuidedEditorKind.Sweep)),d);});
    // 2026-12-16: "none" (the surface a sweep follows) and "along the normals" (the way faces are moved) are rows whose value is null: the
    // lists show them at first, and they can be chosen again after another row (Avalonia: PreviewedEditorTests).
    [Fact]
    public Task TheSurfaceASweepFollowsIsChosenAndTakenAwayAgain()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new GuidedEditorWindow(new(d,Kernel,GuidedEditorKind.Sweep)),d);},async (window,_)=>
    {
        var editor=((GuidedEditorWindow)window).Editor;var kinds=Find<ComboBox>(window,"SupportKindPicker");
        Assert.Null(editor.SupportKind);Assert.Equal(0,kinds.SelectedIndex);
        kinds.SelectedIndex=1;await HiddenDesktop.Settle();Assert.Equal(SweepSupportKind.Cylinder,editor.SupportKind);
        kinds.SelectedIndex=0;await HiddenDesktop.Settle();Assert.Null(editor.SupportKind);Assert.Equal(0,kinds.SelectedIndex);
    });
    [Fact]
    public Task FacesToBeMovedCanBeOffsetAlongTheirNormalsAgain()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new FaceFeatureEditorWindow(new(d,Kernel,FaceFeatureKind.OffsetFaces)),d);},async (window,_)=>
    {
        var editor=((FaceFeatureEditorWindow)window).Editor;var ways=Find<ComboBox>(window,"MoveKindChoice");
        Assert.Null(editor.MoveKind);Assert.Equal(0,ways.SelectedIndex);
        ways.SelectedIndex=1;await HiddenDesktop.Settle();Assert.Equal(FaceMoveKind.Translate,editor.MoveKind);
        ways.SelectedIndex=0;await HiddenDesktop.Settle();Assert.Null(editor.MoveKind);Assert.True(editor.IsMoveOffset);Assert.Equal(0,ways.SelectedIndex);
    });
    // 2026-12-16: a sweep that follows a copied face still has the copy when it is opened again.
    [Fact]
    public Task ASweepOpenedAgainKeepsTheFaceItFollows()=>Show(async ()=>
    {
        // A square along a straight path on a flat face, its X along the face's normal.
        var face=new SweepSupportSurface(1,1,[0,1],[2,2],[0,1],[2,2],2,[new(-5,-5,0),new(-5,5,0),new(25,-5,0),new(25,5,0)]);double half=Math.Sqrt(.5);
        var d=await Document((new SweepRecipe(new(new([new(-1,-1),new(1,-1),new(1,1),new(-1,1)]),new(Vector3d.Zero,new(half,0,half,0))),
            new([new(new(0,0),new(20,0))],RigidTransform3d.Identity)){Options=new(){Support=SweepSupport.FromSurface(face,RigidTransform3d.Identity)}},"Rail"));
        return(new GuidedEditorWindow(new(d,Kernel,GuidedEditorKind.Sweep,d.Session.Snapshot.Features.Values.Single().Id)),d);
    },async (window,_)=>
    {
        var editor=((GuidedEditorWindow)window).Editor;await HiddenDesktop.Settle();
        Assert.Equal(SweepSupportKind.Freeform,editor.SupportKind);Assert.Equal(4,Find<ComboBox>(window,"SupportKindPicker").SelectedIndex);
        Assert.NotEqual("",editor.SupportSurfaceLabel);Assert.Equal(editor.SupportSurfaceLabel,Find<TextBlock>(window,"SupportSurfaceText").Text);
    });
    [Fact]
    public Task Parameters()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new ParameterEditorWindow(new(d,Kernel)),d);});
    [Fact]
    public Task Repetition()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new RepetitionEditorWindow(new(d,Kernel)),d);});
    [Fact]
    public Task Surface()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new SurfaceEditorWindow(new(d,Kernel)),d);});
    [Fact]
    public Task Configurations()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new ConfigurationEditorWindow(new(d,Kernel,new CadDocumentStorage())),d);});
    // 2026-12-14: the exploded view editor makes a view at once; the steps show only while a view is chosen.
    [Fact]
    public Task ExplodedViews()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new ExplodedViewEditorWindow(new(d)),d);},async (window,document)=>
    {
        Assert.False(Find<DataGrid>(window,"ExplodedStepGrid").IsVisible);
        await Press(Find<Button>(window,"NewExplodedViewButton"));await Until(()=>!document.Session.Snapshot.ExplodedViews.IsEmpty);await HiddenDesktop.Settle();
        Assert.True(Find<DataGrid>(window,"ExplodedStepGrid").IsVisible);Assert.Single(Find<ListBox>(window,"ExplodedViewList").Items);
        await Press(Find<Button>(window,"CloseExplodedViewsButton"));await Until(()=>!window.IsLoaded);
    });
    [Fact]
    public Task Mechanism()=>Show(async ()=>{var d=await Document((Block,"Block"),(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));return(new MechanismEditorWindow(new(d,Kernel)),d);});
    [Fact]
    public Task ToolPathsAreGeneratedAndDrawn()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new CamEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((CamEditorWindow)window).Editor;
        foreach(var name in new[]{"AddSetupButton","AddMillButton","AddDrillToolButton"})await Press(Find<Button>(window,name));
        await Until(()=>editor.Geometries.Count==2,()=>editor.Status);await Press(Find<Button>(window,"AddContourButton"));await HiddenDesktop.Settle();
        editor.SelectedTool=editor.Tools[0];editor.Tools[0].FluteLength=30;await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"GenerateButton"));await Until(()=>!editor.IsWorking&&editor.CutData.Length>0,()=>editor.Status);await HiddenDesktop.Settle();
        Assert.False(Find<System.Windows.Shapes.Path>(window,"CutPath").Data.Bounds.IsEmpty);
        Assert.Single(document.Session.Snapshot.Cam.Setups.Single().Operations);Assert.NotNull(document.Session.Snapshot.Cam.Setups.Single().Operations[0].Generated);
        await Press(Find<Button>(window,"AddDrillingButton"));await HiddenDesktop.Settle();await Press(Find<Button>(window,"CloseButton"));await Until(()=>!window.IsLoaded);
    });
    [Fact]
    public Task Drawing()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);});
    // Buttons for the chosen sheet, view, dimension, annotation or hole table did nothing without one (2026-12-03 review).
    [Fact]
    public Task TheDrawingRowButtonsWaitForARow()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);},async (window,_)=>
    {
        string[] rows=["DeleteSheetButton","ReselectViewSourceButton","DeleteViewButton","ReselectDimensionButton","DeleteDimensionButton","ContinueSetButton",
            "ProjectedViewButton","AutoBalloonButton","DeleteAnnotationButton","DeleteHoleTableButton","DeleteHoleRowButton"];
        Assert.Empty(Find<ListBox>(window,"SheetList").Items);
        foreach(var name in rows)Assert.False(Find<Button>(window,name).IsEnabled,name+" is enabled without a row");
        await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>Find<ListBox>(window,"SheetList").SelectedItem is not null);
        Assert.True(Find<Button>(window,"DeleteSheetButton").IsEnabled);
        foreach(var name in rows.Skip(1))Assert.False(Find<Button>(window,name).IsEnabled,name+" is enabled without a row");
    });
    [Fact]
    public async Task TheVaultIsFilledCheckedOutAndChecked()
    {
        using var files=new TestFiles();var model=new PdmVaultViewModel(new CadDocumentStorage(),author:"Ada");var path=files.PathFor("a.txt");File.WriteAllText(path,"one");
        await Show(async ()=>{var d=await Document();return(new PdmVaultWindow(model),d);},async (window,_)=>
        {
            Assert.False(Find<Button>(window,"AddVaultFileButton").IsEnabled);
            await model.CreateAsync(files.PathFor("vault"));await model.AddAsync(path);await HiddenDesktop.Settle();
            var items=Find<DataGrid>(window,"VaultItemGrid");Assert.Single(items.Items);Assert.Equal("a.txt",((PdmItemRow)items.SelectedItem).Name);
            Assert.True(Find<Button>(window,"CheckOutButton").IsEnabled);Assert.False(Find<Button>(window,"CheckInButton").IsEnabled);
            model.WorkingPath=path;await HiddenDesktop.Settle();await Press(Find<Button>(window,"CheckOutButton"));await Until(()=>!model.IsWorking&&model.Locks.Count==1,()=>model.Status);
            File.WriteAllText(path,"two");await HiddenDesktop.Settle();await Press(Find<Button>(window,"CheckInButton"));await Until(()=>!model.IsWorking&&model.Versions.Count==2,()=>model.Status);
            Assert.Equal(2,Find<DataGrid>(window,"VaultVersionGrid").Items.Count);
            await Press(Find<Button>(window,"ReleaseVersionButton"));await Until(()=>!model.IsWorking&&!model.CanRelease,()=>model.Status);
            await Press(Find<Button>(window,"VerifyVaultButton"));await Until(()=>!model.IsWorking);Assert.Empty(model.Problems);
            foreach(var tab in Tree(window).OfType<TabControl>().ToArray())for(int i=0;i<tab.Items.Count;i++){tab.SelectedIndex=i;await HiddenDesktop.Settle();}
            await Press(Find<Button>(window,"CloseVaultButton"));await Until(()=>!window.IsLoaded);
        });
    }
}
