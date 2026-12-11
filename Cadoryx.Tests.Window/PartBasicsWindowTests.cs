using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using MahApps.Metro.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09; Avalonia: PartBasicsPanelTests and PartBasicsEditorTests): the revolution's ends
/// and the helix and spring values in the Properties panel's tool form; the one fillet window offering the kinds of fillet and giving way to
/// the face editor, whose face sets and radius are shown for a face fillet and a full round.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheRevolveAndHelixFormsShowTheirEndsAndValuesInTheProperties()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        await Ready(window);var document=main.ActiveDocument!;
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var modeling=(ModelingToolboxView)properties.FindName("ModelingParameters");
        T Named<T>(string name) where T:FrameworkElement=>Assert.IsType<T>(modeling.FindName(name),false);

        // The revolution: its end, the angle, and the second angle only for two directions.
        document.StartSketchFeature("Revolve");document.SketchFeatureResult="NewBody";await HiddenDesktop.Settle(300);
        var end=Named<ComboBox>("RevolveEndInput");
        Assert.True(end.IsVisible);Assert.Equal("Angle",end.SelectedValue);
        Assert.True(Named<FrameworkElement>("RevolveAngleInput").IsVisible);Assert.True(Named<CheckBox>("RevolveReverseInput").IsVisible);
        Assert.False(Named<FrameworkElement>("RevolveSecondAngleInput").IsVisible);Assert.False(Named<Button>("RevolvePickLimitButton").IsVisible);
        end.SelectedValue="TwoSides";await HiddenDesktop.Settle(200);
        Assert.Equal("TwoSides",document.RevolveEnd);
        Assert.True(Named<FrameworkElement>("RevolveSecondAngleInput").IsVisible);Assert.False(Named<CheckBox>("RevolveReverseInput").IsVisible);
        Named<NumericUpDown>("RevolveSecondAngleInput").Value=30;await HiddenDesktop.Settle();
        Assert.Equal(30,document.RevolveSecondAngle);
        document.AngleDegrees=90;document.UseTypedValues();
        await document.ApplyToolCommand.ExecuteAsync(null);
        var revolution=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is RevolveRecipe);
        Assert.Equal(ExtrusionSide.TwoSides,((RevolveRecipe)revolution.Recipe).Side);
        // Opened from the tree, the form shows the end it was made with.
        document.EditFeature(revolution.Id);await HiddenDesktop.Settle(300);
        Assert.Equal("TwoSides",end.SelectedValue);Assert.Equal(30,Named<NumericUpDown>("RevolveSecondAngleInput").Value);
        document.CancelModeling();await HiddenDesktop.Settle(200);

        // The helix: its values while the tool works; the height only when it defines the helix; a spring adds its profile and wire.
        document.StartTool("Helix");await HiddenDesktop.Settle(300);
        Assert.True(Named<FrameworkElement>("HelixSection").IsVisible);Assert.False(end.IsVisible);
        Assert.True(Named<FrameworkElement>("HelixRadiusInput").IsVisible);Assert.True(Named<FrameworkElement>("HelixPitchInput").IsVisible);
        Assert.False(Named<FrameworkElement>("HelixHeightInput").IsVisible);
        Assert.True(Named<Button>("HelixPickFaceButton").IsVisible);Assert.False(Named<FrameworkElement>("SpringWireInput").IsVisible);
        Assert.Equal("Origin",Assert.IsType<HelixPlaneChoice>(Named<ComboBox>("HelixPlaneInput").SelectedItem).Key);
        Named<ComboBox>("HelixDefinedByInput").SelectedValue=nameof(HelixInput.HeightAndRevolutions);await HiddenDesktop.Settle(200);
        Assert.True(Named<FrameworkElement>("HelixHeightInput").IsVisible);Assert.False(Named<FrameworkElement>("HelixPitchInput").IsVisible);
        Named<NumericUpDown>("HelixRadiusInput").Value=7;await HiddenDesktop.Settle();Assert.Equal(7,document.HelixRadius);
        Named<ComboBox>("HelixShapeInput").SelectedValue="Spiral";await HiddenDesktop.Settle(200);
        Assert.True(document.IsSpiral);Assert.False(Named<FrameworkElement>("HelixTaperInput").IsVisible);Assert.False(Named<ComboBox>("HelixDefinedByInput").IsVisible);
        document.CancelModeling();await HiddenDesktop.Settle(200);
        Assert.False(Named<FrameworkElement>("HelixSection").IsVisible);
        document.StartTool("Spring");await HiddenDesktop.Settle(300);
        Assert.True(Named<ComboBox>("SpringProfileInput").IsVisible);Assert.True(Named<FrameworkElement>("SpringWireInput").IsVisible);
        document.CancelModeling();
    });

    [ViewportFact]
    public Task AFaceFilletChosenInTheFilletWindowOpensTheFaceEditorWithItsSets()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        await Ready(window);var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await HiddenDesktop.Settle(200);
        Assert.True(main.ContourFilletCommand.CanExecute(null),main.StatusText);
        main.ContourFilletCommand.Execute(null);
        ContourLocalEditorWindow? contour=null;
        await Until(()=>(contour=Application.Current.Windows.OfType<ContourLocalEditorWindow>().FirstOrDefault()) is {IsLoaded:true},()=>"The fillet window did not open: "+main.StatusText);
        var picker=Find<ComboBox>(contour!,"FilletTypePicker");
        Assert.True(picker.IsVisible);Assert.Equal("Edges",picker.SelectedValue);Assert.Equal(3,picker.Items.Count);
        picker.SelectedValue="Faces";
        await Until(()=>!contour!.IsLoaded,()=>"The fillet window did not give way to the face editor.");
        FaceFeatureEditorWindow? faces=null;
        await Until(()=>(faces=Application.Current.Windows.OfType<FaceFeatureEditorWindow>().FirstOrDefault()) is {IsLoaded:true},()=>"No face editor: "+main.StatusText);
        var editor=faces!.Editor;Assert.True(editor.IsFaceFillet);
        Assert.True(Find<ComboBox>(faces,"BlendSetPicker").IsVisible);Assert.True(Find<ListBox>(faces,"BlendFaceList").IsVisible);
        Assert.True(Find<NumericUpDown>(faces,"BlendRadiusInput").IsVisible);Assert.False(Find<ListBox>(faces,"ClosingFaceList").IsVisible);
        Assert.Equal(2,Find<ComboBox>(faces,"BlendSetPicker").Items.Count);Assert.Equal(0,Find<ComboBox>(faces,"BlendSetPicker").SelectedValue);
        Find<ComboBox>(faces,"BlendSetPicker").SelectedValue=2;Assert.Equal(2,editor.ActiveBlendSet);
        Find<NumericUpDown>(faces,"BlendRadiusInput").Value=2.5;await HiddenDesktop.Settle();Assert.Equal(2.5,editor.BlendRadius);
        editor.CancelCommand.Execute(null);
        await Until(()=>!faces.IsLoaded&&!main.IsEditorOpen,()=>"The face editor did not close.");
        Assert.DoesNotContain(document.Session.Snapshot.Features.Values,f=>f.Recipe is FaceFilletRecipe);
    });

    [Fact]
    public Task AFullRoundEditorShowsItsThreeSetsWithoutARadius()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new FaceFeatureEditorWindow(new(d,Kernel,FaceFeatureKind.FullRound)),d);},async (window,_)=>
    {
        var editor=((FaceFeatureEditorWindow)window).Editor;Assert.True(editor.IsFullRound);
        Assert.True(Find<ComboBox>(window,"BlendSetPicker").IsVisible);Assert.Equal(3,Find<ComboBox>(window,"BlendSetPicker").Items.Count);
        Assert.False(Find<NumericUpDown>(window,"BlendRadiusInput").IsVisible);Assert.True(Find<ListBox>(window,"BlendFaceList").IsVisible);
        Assert.Equal(editor.Title,window.Title);
        await Task.CompletedTask;
    });

    [Fact]
    public Task AChamferWindowOffersNoKindOfFillet()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new ContourLocalEditorWindow(new(d,Kernel,LocalFeatureOperation.Chamfer)),d);},async (window,_)=>
    {
        Assert.False(Find<ComboBox>(window,"FilletTypePicker").IsVisible);
        await Task.CompletedTask;
    });
}
