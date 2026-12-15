using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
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

    /// <summary>
    /// 2026-12-16 (Avalonia: PartBasicsPanelTests, where the lists of the tool form wrote "nothing chosen" to the document when their rows
    /// were made again): what was typed for an extrusion stays when its result is chosen (the ends are listed again for it), and while
    /// another document is shown a document keeps its extrusion's profile and the part and the layer of its new bodies.
    /// </summary>
    [ViewportFact]
    public Task WhatWasTypedForAnExtrusionStaysWhenItsResultIsChosen()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        await Ready(window);var document=main.ActiveDocument!;
        var modeling=await ExtrusionAsync(window,document);
        T Named<T>(string name) where T:FrameworkElement=>Assert.IsType<T>(modeling.FindName(name),false);
        Named<NumericUpDown>("ExtrusionDraftInput").Value=5;Named<NumericUpDown>("ExtrusionThinInput").Value=2;await HiddenDesktop.Settle(200);
        Assert.Equal((5d,2d),(document.ExtrusionDraftDegrees,document.ExtrusionThinWall));
        // "Up to next" comes with a body to add to.
        int ends=document.ExtrusionEnds.Count;
        Named<ComboBox>("SketchFeatureResultInput").SelectedValue="Add";await HiddenDesktop.Settle(300);
        Assert.Equal("Add",document.SketchFeatureResult);Assert.Equal(ends+1,Named<ComboBox>("ExtrusionEndInput").Items.Count);
        Assert.True(document.ExtrusionDraftDegrees==5&&document.ExtrusionThinWall==2,
            $"After the result was chosen the draft angle is {document.ExtrusionDraftDegrees} and the thin wall {document.ExtrusionThinWall}; 5 and 2 were typed.");
        Assert.Equal("Blind",document.ExtrusionEnd);Assert.Equal("Blind",Named<ComboBox>("ExtrusionEndInput").SelectedValue);
        Assert.Equal(5,Named<NumericUpDown>("ExtrusionDraftInput").Value);Assert.Equal(2,Named<NumericUpDown>("ExtrusionThinInput").Value);
        document.CancelModeling();
    });

    [ViewportFact]
    public Task AnExtrusionKeepsItsProfileWhileAnotherDocumentIsShown()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        await Ready(window);var document=main.ActiveDocument!;
        var modeling=await ExtrusionAsync(window,document);
        var profiles=Assert.IsType<ComboBox>(modeling.FindName("SketchProfileInput"),false);
        document.ExtrusionDraftDegrees=5;document.ExtrusionThinWall=2;
        var profile=document.SelectedSketchProfile;
        Assert.NotNull(profile);Assert.Same(profile,profiles.SelectedItem);
        main.NewCommand.Execute(null);await Until(()=>main.Documents.Count==2&&main.ActiveDocument!=document);await HiddenDesktop.Settle(300);
        Assert.True(ReferenceEquals(profile,document.SelectedSketchProfile),$"While another document is shown the extrusion's profile is {document.SelectedSketchProfile?.Label??"none"}; it was {profile.Label}.");
        Assert.Null(profiles.SelectedItem);
        main.ActiveDocument=document;document.IsActive=true;await HiddenDesktop.Settle(300);
        Assert.Same(profile,document.SelectedSketchProfile);Assert.Same(profile,profiles.SelectedItem);
        Assert.Equal((5d,2d,"Blind"),(document.ExtrusionDraftDegrees,document.ExtrusionThinWall,document.ExtrusionEnd));
        document.CancelModeling();
    });

    /// <summary>A rectangle drawn in the document beside a block and the Extrude tool started on it: the tool form in the Properties panel.</summary>
    private static async Task<ModelingToolboxView> ExtrusionAsync(Window window,CadDocumentViewModel document)
    {
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await HiddenDesktop.Settle(200);
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        document.StartSketchFeature("Extrude");document.SketchFeatureResult="NewBody";await HiddenDesktop.Settle(300);
        return (ModelingToolboxView)properties.FindName("ModelingParameters");
    }

    [ViewportFact]
    public Task ADocumentKeepsThePartAndTheLayerOfItsNewBodiesWhileAnotherDocumentIsShown()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        await Ready(window);var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await HiddenDesktop.Settle(200);
        var part=document.SelectedTargetPart;var layer=document.SelectedCreationLayer;
        Assert.NotNull(part);Assert.NotNull(layer);
        string Goes(CadDocumentViewModel d)=>$"part {d.SelectedTargetPart?.ToString()??"none"}, layer {d.SelectedCreationLayer?.ToString()??"none"}";
        main.NewCommand.Execute(null);await Until(()=>main.Documents.Count==2&&main.ActiveDocument!=document);await HiddenDesktop.Settle(300);
        var other=main.ActiveDocument!;var otherLayer=other.SelectedCreationLayer;
        Assert.NotNull(otherLayer);
        Assert.True(document.SelectedTargetPart==part&&document.SelectedCreationLayer==layer,$"While the new document is shown the first one's new bodies go to {Goes(document)}; they went to part {part}, layer {layer}.");
        main.ActiveDocument=document;document.IsActive=true;await HiddenDesktop.Settle(300);
        Assert.True(other.SelectedCreationLayer==otherLayer,$"While the first document is shown the new one's bodies go to {Goes(other)}; they went to layer {otherLayer}.");
        Assert.True(document.SelectedTargetPart==part&&document.SelectedCreationLayer==layer,$"Shown again, the first document's new bodies go to {Goes(document)}; they went to part {part}, layer {layer}.");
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

    /// <summary>
    /// 2026-12-16 (Avalonia: PartBasicsEditorTests, where the full-round editor opened by itself after every new fillet of edges): the
    /// fillet command ends with its window, cancelled or kept, and no other editor follows.
    /// </summary>
    [ViewportFact]
    public Task NoOtherEditorFollowsAFilletOfEdgesCancelledOrKept()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        await Ready(window);var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await HiddenDesktop.Settle(200);
        var before=document.Session.Snapshot;
        async Task<ContourLocalEditorWindow> Open()
        {
            main.ContourFilletCommand.Execute(null);ContourLocalEditorWindow? contour=null;
            await Until(()=>(contour=EditorWindows.Current as ContourLocalEditorWindow) is {IsLoaded:true},()=>"The fillet window did not open: "+main.StatusText);
            await HiddenDesktop.Settle(300);
            Assert.Equal("Edges",contour!.Editor.FilletType);Assert.Equal("Edges",Find<ComboBox>(contour,"FilletTypePicker").SelectedValue);
            return contour;
        }
        async Task NothingFollows(string after)
        {
            // The command goes on for as long as an editor it opened is open.
            await Until(()=>main.ContourFilletCommand.ExecutionTask is null or {IsCompleted:true},
                ()=>$"After the fillet was {after} the fillet command went on with {EditorWindows.Current?.GetType().Name??"no window"} \"{EditorWindows.Current?.Title}\".");
            await HiddenDesktop.Settle(300);
            Assert.Null(EditorWindows.Current);Assert.False(main.IsEditorOpen);
        }
        var contour=await Open();
        contour.Editor.CancelCommand.Execute(null);
        await Until(()=>!contour.IsLoaded,()=>"The fillet window did not close.");
        await NothingFollows("cancelled");
        Assert.Same(before,document.Session.Snapshot);

        contour=await Open();var editor=contour.Editor;
        if(editor.SelectedSource is null)editor.SelectedSource=Assert.Single(editor.Sources);
        // The upright edge at the origin.
        var source=before.Features.Values.Single();ExactTopologySelection edge;
        using(var shape=OcctGeometryBridge.ReadShape(source.Result,document.Session.Assets))
        using(var map=TopologySnapshot.Create(shape))
        {
            var row=map.Topology.Single(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)return false;
                using var part=map.CopySubshape(t.Selection);var b=part.GetBoundingBox();
                return Math.Abs(b.Maximum.X)<1e-5&&Math.Abs(b.Maximum.Y)<1e-5&&b.SizeZ>19;
            });
            edge=new(before.Id,source.Id,source.Result.Revision,source.Result.AssetId,map.Fingerprint,row.Selection.Index,HistoryShapeKind.Edge,OcctGeometryKernel.HistoryAdapterVersion);
        }
        await editor.PickExactAsync(edge);await HiddenDesktop.Settle();
        Assert.True(editor.Programs.Count==1,editor.Status);
        PressKey(contour,Key.Enter,preview:true);
        await Until(()=>!contour.IsLoaded,()=>"One Enter did not preview and keep the fillet: "+editor.Status);
        await NothingFollows("kept");
        Assert.Equal(before.Features.Count+1,document.Session.Snapshot.Features.Count);
        Assert.True(document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3<40*30*20-1e-3);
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
