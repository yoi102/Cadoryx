using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Path=Avalonia.Controls.Shapes.Path;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.EditorsB;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsB.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsB;

/// <summary>
/// The editors that keep their changes until Save (configurations, mechanism, machining, static study) ask before their window closes:
/// Close, Esc and the window's own closing all ask, in the editor window's own dialog host; an unchanged editor closes without a word
/// (Cadoryx.Tests.Window's EditorQuestionWindowTests for the WPF windows).
/// </summary>
public sealed class QuestionEditorTests
{
    [AvaloniaFact]
    public async Task MachiningAsksBeforeItsChangesAreLostByCloseEscOrClosingTheWindow()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<CamEditorWindow>(h.Main.CamCommand);
        var editor=window.Editor;
        Assert.Same(editor,window.DataContext);
        await Until(()=>editor.Bodies.Count==1,()=>editor.Status);
        Assert.False(editor.HasUnsavedChanges);
        Assert.True(Find<TextBlock>(window,"CamEmptyHint").IsEffectivelyVisible);
        Click(Find<Button>(window,"AddSetupButton"));await Until(()=>editor.Geometries.Count>0,()=>editor.Status);
        Assert.True(editor.HasUnsavedChanges);
        Assert.Same(editor.SelectedSetup,Find<ComboBox>(window,"SetupPicker").SelectedItem);
        Assert.Equal(editor.SelectedSetup!.Name,Find<TextBox>(window,"SetupNameInput").Text);
        Assert.Same(editor.SelectedSetup.Body,Find<ComboBox>(window,"BodyPicker").SelectedItem);
        Assert.False(Find<TextBlock>(window,"CamEmptyHint").IsEffectivelyVisible);
        // The preview's stock outline is drawn.
        await Until(()=>editor.StockData.Length>0,()=>editor.Status);await Settle();
        Assert.NotNull(Find<Path>(window,"StockPath").Data);Assert.NotNull(Find<Path>(window,"BoundaryPath").Stroke);

        // Close asks, in the editor's own dialog host; Cancel keeps the window.
        Click(Find<Button>(window,"CloseButton"));await Settle();
        var question=Question(editor);Assert.True(window.IsVisible);
        Assert.Contains(Cadoryx.Lang.Strings.Strings.Cam,question.FindControl<TextBlock>("MessageText")!.Text);
        Answer(question,"Cancel");await Settle();
        Assert.False(QuestionOpen(editor));Assert.True(window.IsVisible);
        // Esc asks too.
        Press(window,PhysicalKey.Escape);await Settle();
        question=Question(editor);Answer(question,"Cancel");await Settle();Assert.True(window.IsVisible);
        // Closing the window asks; Don't save closes it and leaves the document alone.
        window.Close();await Settle();
        question=Question(editor);var closed=Closed(window);
        Answer(question,"DiscardButton");
        await WaitClosed(closed,()=>"The window did not close after Don't save.");
        Assert.True(h.Document.Session.Snapshot.Cam.IsEmpty);
    }

    [AvaloniaFact]
    public async Task ToolPathsAreGeneratedAndDrawn()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<CamEditorWindow>(h.Main.CamCommand);
        var editor=window.Editor;
        await Until(()=>editor.Bodies.Count==1,()=>editor.Status);
        foreach(var name in new[]{"AddSetupButton","AddMillButton","AddDrillToolButton"}){Click(Find<Button>(window,name));await Settle(50);}
        await Until(()=>editor.Geometries.Count==2,()=>editor.Status);
        Click(Find<Button>(window,"AddContourButton"));await Settle();
        Assert.Same(editor.SelectedSetup!.Operations,Find<DataGrid>(window,"OperationGrid").ItemsSource);
        Assert.True(Find<ComboBox>(window,"GeometryPicker").IsEffectivelyVisible);Assert.True(Find<ComboBox>(window,"SidePicker").IsEffectivelyVisible);
        Assert.False(Find<ListBox>(window,"HoleList").IsEffectivelyVisible);
        editor.SelectedTool=editor.Tools[0];editor.Tools[0].FluteLength=30;await Settle();
        Click(Find<Button>(window,"GenerateButton"));
        await Until(()=>!editor.IsWorking&&editor.CutData.Length>0,()=>editor.Status);await Settle();
        Assert.NotNull(Find<Path>(window,"CutPath").Data);
        Assert.False(Find<Path>(window,"CutPath").Data!.Bounds.Width<=0&&Find<Path>(window,"CutPath").Data!.Bounds.Height<=0);
        Assert.NotNull(h.Document.Session.Snapshot.Cam.Setups.Single().Operations[0].Generated);
        Click(Find<Button>(window,"AddDrillingButton"));await Settle();
        Assert.True(Find<ListBox>(window,"HoleList").IsEffectivelyVisible);
        var closed=Closed(window);
        Click(Find<Button>(window,"CloseButton"));await Settle();
        if(QuestionOpen(editor))Answer(Question(editor),"DiscardButton");
        await WaitClosed(closed);
    }

    [AvaloniaFact]
    public async Task AnUnchangedMechanismClosesWithoutAQuestionAndAChangedOneIsSavedOnSave()
    {
        await using var h=await StartAsync((Block,"Block"),(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));
        var window=await h.OpenAsync<MechanismEditorWindow>(h.Main.MechanismCommand);
        Assert.Same(window.Editor.Occurrences,Find<ComboBox>(window,"MechanismInstancePicker").ItemsSource);
        Assert.Equal((decimal)window.Editor.StudySteps,Find<NumericUpDown>(window,"StudyStepsInput").Value);
        // Esc closes an unchanged mechanism without a question.
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not close the unchanged mechanism.");
        Assert.False(QuestionOpen(window.Editor));
        await Until(()=>!h.Main.IsEditorOpen);

        var again=await h.OpenAsync<MechanismEditorWindow>(h.Main.MechanismCommand);
        Click(Find<Button>(again,"AddJointButton"));await Settle();
        Assert.True(again.Editor.HasUnsavedChanges);
        Assert.Same(again.Editor.SelectedJoint,Find<DataGrid>(again,"JointGrid").SelectedItem);
        // The joint's kind and carrier are chosen in its row (WPF: combo-box columns).
        await Settle();
        var choices=Find<DataGrid>(again,"JointGrid").GetVisualDescendants().OfType<ComboBox>().ToArray();
        Assert.Contains(choices,c=>ReferenceEquals(c.ItemsSource,again.Editor.JointKinds)&&Equals(c.SelectedValue,again.Editor.SelectedJoint!.Kind));
        Assert.Contains(choices,c=>ReferenceEquals(c.ItemsSource,again.Editor.Carriers));
        Click(Find<Button>(again,"CloseButton"));await Settle();
        var question=Question(again.Editor);closed=Closed(again);
        Answer(question,"AcceptButton");
        await WaitClosed(closed,()=>"The mechanism did not close after Save.");
        Assert.Single(h.Document.Session.Snapshot.Mechanisms.Joints);
    }

    [AvaloniaFact]
    public async Task TheConfigurationTableAsksAndCancelKeepsTheWindowOpen()
    {
        await using var h=await StartAsync((Block,"Block"));
        var width=new CadParameter(Guid.NewGuid(),"width",ParameterDimension.Length,"30 mm");
        await h.Document.Session.ExecuteAsync(new SetParametersCommand(new([width],[])));
        var window=await h.OpenAsync<ConfigurationEditorWindow>(h.Main.ConfigurationsCommand);
        var editor=window.Editor;
        Click(Find<Button>(window,"AddConfigurationButton"));await Settle();
        Assert.True(editor.HasUnsavedChanges);
        Assert.Same(editor.SelectedRow,Find<ListBox>(window,"ConfigurationList").SelectedItem);
        Assert.Same(editor.SelectedRow!.Values,Find<DataGrid>(window,"ConfigurationValueGrid").ItemsSource);
        Assert.Equal("width",editor.SelectedRow.Values.Single().ParameterName);
        Click(Find<Button>(window,"CloseConfigurationsButton"));await Settle();
        Answer(Question(editor),"Cancel");await Settle();Assert.True(window.IsVisible);
        // Once saved, nothing is lost and nothing is asked.
        Click(Find<Button>(window,"SaveConfigurationsButton"));await Until(()=>!editor.IsWorking&&!editor.HasUnsavedChanges,()=>editor.Status);
        Assert.Single(h.Document.Session.Snapshot.Configurations.Configurations);
        var closed=Closed(window);
        Click(Find<Button>(window,"CloseConfigurationsButton"));
        await WaitClosed(closed,()=>"The saved configurations did not close.");
        Assert.False(QuestionOpen(editor));
    }

    private static async Task<EditorHarness> StudyAsync()
    {
        var h=await StartAsync();
        var steel=new CadMaterial(MaterialId.New(),"Steel",7.85e-6){Engineering=new(){YoungsModulusMPa=210000,PoissonRatio=.3,YieldStrengthMPa=355}};
        await h.Document.Session.ExecuteAsync(ResourceCommands.AddMaterial(steel));
        await h.Document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,20,10,RigidTransform3d.Identity),"Arm",material:steel.Id));
        await h.Document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(30,30,30,RigidTransform3d.Translate(100,0,0)),"Block",material:steel.Id));
        return h;
    }

    [AvaloniaFact]
    public async Task AStaticStudyIsDefinedWithThePictureSolvedAndSaved()
    {
        await using var h=await StudyAsync();
        var window=await h.OpenAsync<StaticStudyWindow>(h.Main.StaticStudyCommand);
        var study=window.Study;
        // The window at the width it is designed for (2026-12-15). Beside this harness's main window an editor gets its least width
        // (760), and the headless platform measures every character wide: the status text beside the five buttons kept some 20 px,
        // wrapped a character a line (687 px high once the study was solved) and left the picture no height, so the click on the
        // result below hit nothing. With the application's fonts that row is 40 px high at 760, 960 and 1180 px, in the three languages.
        window.Width=1180;
        await Until(()=>study.Faces.Count==6,()=>study.Status);await Settle();
        var plot=Find<StudyPlotView>(window,"PlotView");
        Assert.Equal(6,plot.FaceCount);Assert.True(plot.Bounds.Height>200,$"The picture is {plot.Bounds.Width:0} x {plot.Bounds.Height:0}.");
        // A click in the middle of the picture hits the body; a second one releases the face again; a corner is the background.
        var centre=new Point(plot.Bounds.Width/2,plot.Bounds.Height/2);
        Assert.True(window.Pick(centre));Assert.Single(study.Faces,f=>f.IsSelected);
        window.Pick(centre);Assert.DoesNotContain(study.Faces,f=>f.IsSelected);Assert.False(window.Pick(new Point(1,1)));
        void Choose(Vector3d normal)=>study.Faces.Single(f=>f.Face.Normal is {} n&&(n-normal).Length<1e-9).IsSelected=true;
        Choose(new(-1,0,0));await Settle();Click(Find<Button>(window,"AddFixtureButton"));
        Choose(new(1,0,0));await Settle();Click(Find<Button>(window,"AddForceButton"));
        Assert.Same(study.Fixtures,Find<DataGrid>(window,"FixtureGrid").ItemsSource);Assert.Single(study.Fixtures);Assert.Single(study.Loads);
        Assert.False(Find<Button>(window,"ExportStudyButton").IsEffectivelyEnabled);
        // A force has no pressure: its pressure cell is not edited.
        Assert.True(StaticStudyWindow.Ignores(study.Loads[0],"Pressure"));Assert.False(StaticStudyWindow.Ignores(study.Loads[0],"VectorX"));
        Click(Find<Button>(window,"RunStudyButton"));
        await Until(()=>study.HasResult,()=>study.Status,seconds:180);await Settle();
        Assert.Equal(9,study.Values.Count);Assert.Same(study.Values,Find<DataGrid>(window,"ValueGrid").ItemsSource);
        Assert.True(Find<Rectangle>(window,"LegendBar").IsEffectivelyVisible);Assert.NotNull(Find<Rectangle>(window,"LegendBar").Fill);
        Assert.Contains("MPa",Find<TextBlock>(window,"LegendHigh").Text);
        // On the result a click still chooses or releases the face and reads the values there (2026-12-14: it only read them).
        int chosenBefore=study.Faces.Count(f=>f.IsSelected);
        Assert.True(plot.Bounds.Height>200,$"The solved picture is {plot.Bounds.Width:0} x {plot.Bounds.Height:0}.");
        Assert.True(window.Pick(centre));Assert.NotEqual(chosenBefore,study.Faces.Count(f=>f.IsSelected));Assert.Contains("MPa",study.ProbeReadout);
        window.Pick(centre);Assert.Equal(chosenBefore,study.Faces.Count(f=>f.IsSelected));
        Assert.StartsWith("Numerical approximation",Find<TextBlock>(window,"ResultLabelText").Text);
        Assert.True(Find<Button>(window,"ExportStudyButton").IsEffectivelyEnabled);
        Click(Find<Button>(window,"SaveStudyButton"));await Until(()=>h.Document.Session.Snapshot.StaticStudies.Count==1,()=>study.Status);
        var closed=Closed(window);
        Click(Find<Button>(window,"CloseButton"));
        await WaitClosed(closed,()=>"The saved study did not close.");
    }

    [AvaloniaFact]
    public async Task AStudyWithAFixtureThatWasNeverSavedAsksAndDiscardLeavesTheDocumentAlone()
    {
        await using var h=await StudyAsync();
        var window=await h.OpenAsync<StaticStudyWindow>(h.Main.StaticStudyCommand);
        var study=window.Study;
        await Until(()=>study.Faces.Count==6,()=>study.Status);
        Assert.Same(study.SelectedBody,Find<ComboBox>(window,"StudyBodyPicker").SelectedItem);
        Assert.Equal(study.Name,Find<TextBox>(window,"StudyNameInput").Text);
        study.Faces[0].IsSelected=true;Click(Find<Button>(window,"AddFixtureButton"));Assert.True(study.HasUnsavedChanges);
        Press(window,PhysicalKey.Escape);await Settle();
        var question=Question(study);var closed=Closed(window);
        Assert.Contains(study.Name,question.FindControl<TextBlock>("MessageText")!.Text);
        Answer(question,"DiscardButton");
        await WaitClosed(closed,()=>"Don't save did not close the study.");
        Assert.Empty(h.Document.Session.Snapshot.StaticStudies);
    }

    /// <summary>Whether the editor's question is open (its dialog host goes with its window).</summary>
    private static bool QuestionOpen(Cadoryx.ViewModels.IUnsavedChangesEditor editor)=>Cadoryx.Ava.Services.Dialogs.DialogHosts.Get(editor.DialogIdentifier)?.IsOpen==true;
}
