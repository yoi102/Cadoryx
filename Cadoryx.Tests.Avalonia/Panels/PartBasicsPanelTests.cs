using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Db.Features;
using Xunit;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09; WPF: EditorWindowTests.TheRevolveAndHelixFormsShowTheirEndsAndValuesInTheProperties):
/// the revolution's ends, and the helix and spring values, in the Properties panel's tool form.
/// </summary>
public sealed class PartBasicsPanelTests
{
    [AvaloniaFact]
    public async Task TheRevolveAndHelixFormsShowTheirEndsAndValuesInTheProperties()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        var view=session.View<PropertiesToolboxView>();
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        Control Named(string name)=>PanelSession.Named<Control>(modeling,name);

        // The revolution: its end, the angle, and the second angle only for two directions.
        document.StartSketchFeature("Revolve");document.SketchFeatureResult="NewBody";await PanelSession.Settle();
        var end=(ComboBox)Named("RevolveEndInput");
        Assert.True(PanelSession.Shown(end));Assert.Equal("Angle",end.SelectedValue);
        Assert.True(PanelSession.Shown(Named("RevolveAngleInput")));Assert.True(PanelSession.Shown(Named("RevolveReverseInput")));
        Assert.False(PanelSession.Shown(Named("RevolveSecondAngleInput")));Assert.False(PanelSession.Shown(Named("RevolvePickLimitButton")));
        end.SelectedIndex=document.RevolveEndChoices.ToList().FindIndex(c=>c.Key=="TwoSides");await PanelSession.Settle();
        Assert.Equal("TwoSides",document.RevolveEnd);
        Assert.True(PanelSession.Shown(Named("RevolveSecondAngleInput")));Assert.False(PanelSession.Shown(Named("RevolveReverseInput")));
        ((NumericUpDown)Named("RevolveSecondAngleInput")).Value=30;await PanelSession.Settle();
        Assert.Equal(30,document.RevolveSecondAngle);
        document.AngleDegrees=90;document.UseTypedValues();
        await document.ApplyToolCommand.ExecuteAsync(null);
        var revolution=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is RevolveRecipe);
        Assert.Equal(ExtrusionSide.TwoSides,((RevolveRecipe)revolution.Recipe).Side);
        // Opened from the tree, the form shows the end it was made with.
        document.EditFeature(revolution.Id);await PanelSession.Settle();
        Assert.Equal("TwoSides",end.SelectedValue);Assert.Equal(30m,((NumericUpDown)Named("RevolveSecondAngleInput")).Value);
        document.CancelModeling();await PanelSession.Settle();

        // The helix: its values while the tool works; the height only when it defines the helix; a spring adds its profile and wire.
        document.StartTool("Helix");await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("HelixSection")));Assert.False(PanelSession.Shown(Named("RevolveEndInput")));
        Assert.True(PanelSession.Shown(Named("HelixRadiusInput")));Assert.True(PanelSession.Shown(Named("HelixPitchInput")));Assert.False(PanelSession.Shown(Named("HelixHeightInput")));
        Assert.True(PanelSession.Shown(Named("HelixPickFaceButton")));Assert.False(PanelSession.Shown(Named("SpringWireInput")));
        Assert.Equal("Origin",Assert.IsType<Cadoryx.ViewModels.HelixPlaneChoice>(((ComboBox)Named("HelixPlaneInput")).SelectedItem).Key);
        var defined=(ComboBox)Named("HelixDefinedByInput");
        defined.SelectedIndex=document.HelixInputs.ToList().FindIndex(c=>c.Key==nameof(HelixInput.HeightAndRevolutions));await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("HelixHeightInput")));Assert.False(PanelSession.Shown(Named("HelixPitchInput")));
        ((NumericUpDown)Named("HelixRadiusInput")).Value=7;await PanelSession.Settle();Assert.Equal(7,document.HelixRadius);
        var shape=(ComboBox)Named("HelixShapeInput");
        shape.SelectedIndex=1;await PanelSession.Settle();
        Assert.True(document.IsSpiral);Assert.False(PanelSession.Shown(Named("HelixTaperInput")));Assert.False(PanelSession.Shown(Named("HelixDefinedByInput")));
        document.CancelModeling();await PanelSession.Settle();
        Assert.False(PanelSession.Shown(Named("HelixSection")));
        document.StartTool("Spring");await PanelSession.Settle();
        Assert.True(PanelSession.Shown(Named("SpringProfileInput")));Assert.True(PanelSession.Shown(Named("SpringWireInput")));
        document.CancelModeling();
    }

    /// <summary>
    /// 2026-12-16: the lists of the tool form write nothing to the document when their rows are made again. Avalonia's list clears its
    /// value when it gets its rows, and the two-way binding wrote that to the document as null before the value came back. The end of an
    /// extrusion set to nothing takes the draft angle and the thin wall with it (they follow a blind extrusion only), so what was typed for
    /// them went back to 0 when the result was chosen (the ends are listed again for it) and when the Properties panel was closed and
    /// opened; and a document lost the part and the layer its next body goes to when another document was shown (the lists get that
    /// document's rows), after which a new sketch or body made a part of its own. The same write opened the full-round editor after a new
    /// fillet of edges (PartBasicsEditorTests). The bindings keep "nothing chosen" from the view model now (ListValueConverter.Chosen).
    /// </summary>
    [AvaloniaFact]
    public async Task WhatWasTypedForAnExtrusionStaysWhenItsResultIsChosen()
    {
        await using var session=await PanelSession.OpenAsync();
        var form=await ExtrusionAsync(session);
        var document=session.Document;
        // The ends are listed again for the result: "up to next" comes with a body to add to.
        int ends=document.ExtrusionEnds.Count;
        var result=form.Named<ComboBox>("SketchFeatureResultInput");
        result.SelectedIndex=document.SketchFeatureResults.ToList().FindIndex(c=>c.Key=="Add");await PanelSession.Settle();
        Assert.Equal(ends+1,document.ExtrusionEnds.Count);Assert.Equal(ends+1,form.Named<ComboBox>("ExtrusionEndInput").ItemCount);
        form.Kept("the result was chosen","Add");
        document.CancelModeling();
    }

    [AvaloniaFact]
    public async Task WhatWasTypedForAnExtrusionStaysWhenThePropertiesPanelIsClosedAndOpened()
    {
        await using var session=await PanelSession.OpenAsync();
        var form=await ExtrusionAsync(session);
        var first=session.View<PropertiesToolboxView>();
        session.Main.Properties.IsOpen=false;await PanelSession.Settle();
        session.Main.Properties.IsOpen=true;await PanelSession.Settle();
        // The panel's view, and every list in it, is made again when it opens.
        Assert.NotSame(first,session.View<PropertiesToolboxView>());
        form.Kept("the Properties panel was closed and opened","NewBody");
        session.Document.CancelModeling();
    }

    [AvaloniaFact]
    public async Task ADocumentKeepsThePartAndTheLayerOfItsNewBodiesWhileAnotherDocumentIsShown()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;
        await session.AddBoxAsync("Block");
        var part=document.SelectedTargetPart;var layer=document.SelectedCreationLayer;
        Assert.NotNull(part);Assert.NotNull(layer);
        string Goes(Cadoryx.ViewModels.CadDocumentViewModel d)=>$"part {d.SelectedTargetPart?.ToString()??"none"}, layer {d.SelectedCreationLayer?.ToString()??"none"}";
        // A new document is shown: the lists get its rows.
        session.Main.NewCommand.Execute(null);
        await PanelSession.Until(()=>session.Main.Documents.Count==2&&!ReferenceEquals(session.Main.ActiveDocument,document),"a second document");
        var other=session.Main.ActiveDocument!;var otherLayer=other.SelectedCreationLayer;
        Assert.NotNull(otherLayer);
        await PanelSession.Settle();
        Assert.True(document.SelectedTargetPart==part&&document.SelectedCreationLayer==layer,$"While the new document is shown the first one's new bodies go to {Goes(document)}; they went to part {part}, layer {layer}.");
        // The first document again.
        session.Main.ActiveDocument=document;await PanelSession.Settle();
        Assert.True(other.SelectedCreationLayer==otherLayer,$"While the first document is shown the new one's bodies go to {Goes(other)}; they went to layer {otherLayer}.");
        Assert.True(document.SelectedTargetPart==part&&document.SelectedCreationLayer==layer,$"Shown again, the first document's new bodies go to {Goes(document)}; they went to part {part}, layer {layer}.");
        // The lists show what the document has.
        var modeling=PanelSession.Named<ModelingToolboxView>(session.View<PropertiesToolboxView>(),"ModelingParameters");
        ComboBox ListOf(object rows)=>modeling.GetLogicalDescendants().OfType<ComboBox>().Single(list=>ReferenceEquals(list.ItemsSource,rows));
        Assert.Equal(part,ListOf(document.TargetParts).SelectedValue);Assert.Equal(layer,ListOf(document.CreationLayers).SelectedValue);
    }

    /// <summary>
    /// The lists bound by their row. Shown another document, the list of sketch profiles got that document's rows, let go of its row and
    /// wrote "nothing chosen" to the document shown before: its Extrude tool had lost its profile when the document was shown again.
    /// </summary>
    [AvaloniaFact]
    public async Task AnExtrusionKeepsItsProfileWhileAnotherDocumentIsShown()
    {
        await using var session=await PanelSession.OpenAsync();
        var form=await ExtrusionAsync(session);
        var document=session.Document;
        var profile=document.SelectedSketchProfile;
        Assert.NotNull(profile);Assert.Same(profile,form.Named<ComboBox>("SketchProfileInput").SelectedItem);
        session.Main.NewCommand.Execute(null);
        await PanelSession.Until(()=>session.Main.Documents.Count==2&&!ReferenceEquals(session.Main.ActiveDocument,document),"a second document");
        await PanelSession.Settle();
        Assert.True(ReferenceEquals(profile,document.SelectedSketchProfile),$"While another document is shown the extrusion's profile is {document.SelectedSketchProfile?.Label??"none"}; it was {profile.Label}.");
        Assert.Null(form.Named<ComboBox>("SketchProfileInput").SelectedItem);
        session.Main.ActiveDocument=document;await PanelSession.Settle();
        Assert.Same(profile,document.SelectedSketchProfile);Assert.Same(profile,form.Named<ComboBox>("SketchProfileInput").SelectedItem);
        form.Kept("another document was shown","NewBody");
        document.CancelModeling();
    }

    /// <summary>
    /// The lists bound by their row show the row again when their rows are made again (ListValues). After every command the document lists
    /// its revolve axes again and has the same axis as before, which tells the list nothing; the list wrote "nothing chosen" to the document
    /// in between until 2026-12-16, and so heard of the axis as a new one.
    /// </summary>
    [AvaloniaFact]
    public async Task TheListsOfARevolutionShowItsProfileAndAxisAfterTheirRowsAreMadeAgain()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;
        await session.AddBoxAsync("Block");
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        document.StartSketchFeature("Revolve");document.SketchFeatureResult="NewBody";await PanelSession.Settle();
        var modeling=PanelSession.Named<ModelingToolboxView>(session.View<PropertiesToolboxView>(),"ModelingParameters");
        var axes=PanelSession.Named<ComboBox>(modeling,"RevolveAxisInput");var profiles=PanelSession.Named<ComboBox>(modeling,"SketchProfileInput");
        var axis=document.SelectedRevolveAxis;var profile=document.SelectedSketchProfile;
        Assert.NotNull(axis);Assert.NotNull(profile);
        Assert.Equal(axis,axes.SelectedItem);Assert.Equal(profile,profiles.SelectedItem);
        // A command of the document: the parts, layers, profiles and axes are listed again.
        var listed=document.RevolveAxes.Single();
        await session.AddBoxAsync("Aside",100);
        Assert.NotSame(listed,document.RevolveAxes.Single());
        Assert.Equal(axis,document.SelectedRevolveAxis);Assert.NotNull(document.SelectedSketchProfile);
        Assert.True(Equals(axes.SelectedItem,document.SelectedRevolveAxis),$"The list of axes shows {(axes.SelectedItem as Cadoryx.ViewModels.RevolveAxisChoice)?.Label??"nothing"}; the revolution has {document.SelectedRevolveAxis?.Label}.");
        Assert.True(Equals(profiles.SelectedItem,document.SelectedSketchProfile),$"The list of profiles shows {(profiles.SelectedItem as Cadoryx.ViewModels.SketchProfileChoice)?.Label??"nothing"}; the revolution has {document.SelectedSketchProfile?.Label}.");
        document.CancelModeling();
    }

    /// <summary>A rectangle drawn in a new document with a block, the Extrude tool started on it, and a draft of 5° and a thin wall of 2 mm typed in the form.</summary>
    private static async Task<ExtrusionForm> ExtrusionAsync(PanelSession session)
    {
        var document=session.Document;
        await session.AddBoxAsync("Block");
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        document.StartSketchFeature("Extrude");document.SketchFeatureResult="NewBody";await PanelSession.Settle();
        var form=new ExtrusionForm(session,document);
        form.Named<NumericUpDown>("ExtrusionDraftInput").Value=5;form.Named<NumericUpDown>("ExtrusionThinInput").Value=2;await PanelSession.Settle();
        form.Kept("the values were typed","NewBody");
        return form;
    }
    private sealed class ExtrusionForm(PanelSession session,Cadoryx.ViewModels.CadDocumentViewModel document)
    {
        /// <summary>A control of the tool form as the panel shows it now (the panel's view is made again when it opens).</summary>
        public T Named<T>(string name) where T:Control=>PanelSession.Named<T>(PanelSession.Named<ModelingToolboxView>(session.View<PropertiesToolboxView>(),"ModelingParameters"),name);
        /// <summary>The document has what was typed, and the form shows it.</summary>
        public void Kept(string after,string result)
        {
            Assert.True(document.ExtrusionDraftDegrees==5&&document.ExtrusionThinWall==2,
                $"After {after} the draft angle is {document.ExtrusionDraftDegrees} and the thin wall {document.ExtrusionThinWall}; 5 and 2 were typed.");
            Assert.Equal("Blind",document.ExtrusionEnd);Assert.Equal(result,document.SketchFeatureResult);
            Assert.Equal("Blind",Named<ComboBox>("ExtrusionEndInput").SelectedValue);Assert.Equal(result,Named<ComboBox>("SketchFeatureResultInput").SelectedValue);
            Assert.Equal(5m,Named<NumericUpDown>("ExtrusionDraftInput").Value);Assert.Equal(2m,Named<NumericUpDown>("ExtrusionThinInput").Value);
        }
    }
}
