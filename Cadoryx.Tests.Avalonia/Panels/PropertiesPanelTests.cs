using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Ava.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// The Properties panel in the real main window (Cadoryx.wpf PropertiesToolboxView and ModelingToolboxView; WPF tests:
/// PropertiesAndGizmoWindowTests, ToolWithoutButtonsWindowTests, TypedToolValuesWindowTests, MaterialLibraryWindowTests,
/// InstancePlacementWindowTests): the selection's properties, the name applied on Enter, the tool's values only while a tool is at work, Enter
/// and Esc in the tool's form, the closed material list, and the instance's placement applied on Enter.
/// </summary>
public sealed class PropertiesPanelTests
{
    [AvaloniaFact]
    public async Task TheSelectedBodysPropertiesShowAndItsNameAppliesOnEnterAndComesBackOnEsc()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var view=session.View<PropertiesToolboxView>();
        var properties=session.Main.Properties;
        Assert.Same(properties,view.DataContext);
        var selection=PanelSession.Named<StackPanel>(view,"SelectionProperties");
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        // Nothing selected and no tool: the panel is empty.
        Assert.False(selection.IsVisible);Assert.False(modeling.IsVisible);

        session.Document.Selection.Replace([session.Target("Block")]);
        await PanelSession.Until(()=>properties.ShowsSelection,"the selection's properties");
        await PanelSession.Settle();
        Assert.True(selection.IsEffectivelyVisible);Assert.False(modeling.IsVisible);
        var name=PanelSession.Named<TextBox>(view,"NameInput");
        Assert.Equal("Block",name.Text);
        Assert.Contains(PanelSession.Named<ItemsControl>(view,"PropertyList").Items.OfType<Cadoryx.ViewModels.Toolboxes.PropertyRowViewModel>(),r=>r.Name==Cadoryx.Lang.Strings.Strings.Part);
        Assert.NotEmpty(PanelSession.Named<ItemsControl>(view,"MeasurementList").Items);
        // The layer list shows the body's layer (chosen by its id).
        Assert.Equal(session.Body("Block").LayerId,Assert.IsType<Cadoryx.Db.CadLayer>(PanelSession.Named<ComboBox>(view,"LayerInput").SelectedItem).Id);
        // The relations' lists of labelled choices show the view model's values.
        var relations=PanelSession.Named<AssemblyConstraintsView>(view,"AssemblyConstraints");
        PanelSession.Named<Expander>(relations,"RelationsExpander").IsExpanded=true;
        PanelSession.Named<Expander>(relations,"StepByStepExpander").IsExpanded=true;
        await PanelSession.Settle();
        // The relations' actions are outlined as the WPF view's, the mate filled (2026-12-08: no longer by a style for every Button).
        Shell.ButtonLooks.AssertWindowLooks(relations,new Dictionary<Shell.ButtonLook,int>{[Shell.ButtonLook.Filled]=1,[Shell.ButtonLook.Outlined]=5},
            (PanelSession.Named<Button>(relations,"MateButton"),Shell.ButtonLook.Filled),(PanelSession.Named<Button>(relations,"FixButton"),Shell.ButtonLook.Outlined));
        var kind=Assert.IsType<LabeledChoice<Cadoryx.Db.History.TopologyKind>>(PanelSession.Named<ComboBox>(relations,"DatumKindInput").SelectedItem);
        Assert.Equal(session.Document.AssemblyConstraints.DatumPickKind,kind.Value);
        var relation=Assert.IsType<LabeledChoice<Cadoryx.Db.Assemblies.AssemblyConstraintKind>>(PanelSession.Named<ComboBox>(relations,"DatumRelationInput").SelectedItem);
        Assert.Equal(session.Document.AssemblyConstraints.DatumRelationKind,relation.Value);
        Assert.Contains(relations.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text==kind.Label);

        // Typing does not rename yet; Enter does.
        name.Focus();name.Text="Bracket";
        await PanelSession.Settle();
        Assert.True(session.HasBody("Block"));
        await session.PressAsync(name,Key.Enter);
        await properties.PendingApply;
        await PanelSession.Until(()=>session.HasBody("Bracket"),"the body to be renamed");

        // Esc puts the current name back.
        name.Text="Something else";
        await session.PressAsync(name,Key.Escape);
        Assert.Equal("Bracket",name.Text);
        Assert.False(session.HasBody("Something else"));
    }

    [AvaloniaFact]
    public async Task TheToolsValuesShowOnlyWhileAToolIsAtWorkAndEscGivesItUp()
    {
        await using var session=await PanelSession.OpenAsync();
        var view=session.View<PropertiesToolboxView>();
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        Assert.False(modeling.IsVisible);
        session.Document.StartTool("Box");
        await PanelSession.Until(()=>session.Main.Properties.IsModeling,"the tool's values");
        await PanelSession.Settle();
        Assert.True(modeling.IsEffectivelyVisible);
        Assert.False(PanelSession.Named<StackPanel>(view,"SelectionProperties").IsVisible);
        Assert.Equal(session.Document.ModelingTitle,PanelSession.Named<TextBlock>(modeling,"ModelingTitleText").Text);
        Assert.Equal(session.Document.ModelingHint,PanelSession.Named<TextBlock>(modeling,"ModelingHintText").Text);
        Assert.True(PanelSession.Shown(PanelSession.Named<NumericUpDown>(modeling,"ModelingSizeXInput")));
        // The revolve's angle belongs to the revolve only.
        Assert.False(PanelSession.Shown(PanelSession.Named<NumericUpDown>(modeling,"RevolveAngleInput")));
        // No preview, confirm or cancel buttons: Enter and Esc.
        Assert.DoesNotContain(modeling.GetVisualDescendants().OfType<Button>(),b=>b.IsEffectivelyVisible&&b.Content is string text&&(text==Cadoryx.Lang.Strings.Strings.Cancel));

        await session.PressAsync(PanelSession.Named<TextBox>(modeling,"ModelingNameInput"),Key.Escape);
        await PanelSession.Until(()=>!session.Main.Properties.IsModeling,"Esc to give the tool up");
        Assert.False(modeling.IsVisible);
    }

    [AvaloniaFact]
    public async Task SizesTypedWhileTheToolWaitsMakeTheBodyOnEnter()
    {
        await using var session=await PanelSession.OpenAsync();
        var view=session.View<PropertiesToolboxView>();
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        session.Document.StartTool("Box");
        await PanelSession.Until(()=>session.Main.Properties.IsModeling,"the tool's values");
        await PanelSession.Settle();
        var x=PanelSession.Named<NumericUpDown>(modeling,"ModelingSizeXInput");
        x.Value=120;
        PanelSession.Named<NumericUpDown>(modeling,"ModelingSizeYInput").Value=60;
        PanelSession.Named<NumericUpDown>(modeling,"ModelingSizeZInput").Value=15;
        Assert.Equal(120,session.Document.SizeX);
        await session.PressAsync(x,Key.Enter);
        await PanelSession.Until(()=>session.Document.Session.Snapshot.Bodies.Count==1&&!session.Document.IsWorking,"Enter to make the box");
        var feature=Assert.Single(session.Document.Session.Snapshot.Features.Values);
        var box=Assert.IsType<BoxRecipe>(feature.Recipe);
        Assert.Equal((120d,60d,15d),(box.X,box.Y,box.Z));
        Assert.False(session.Document.IsViewportConstructing);
    }

    [AvaloniaFact]
    public async Task FocusingToolSizeWithoutEditingKeepsViewportConstructionActive()
    {
        await using var session=await PanelSession.OpenAsync();
        var view=session.View<PropertiesToolboxView>();
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        session.Document.StartTool("Cylinder");
        await PanelSession.Until(()=>session.Main.Properties.IsModeling,"the tool's values");
        await PanelSession.Settle();
        Assert.True(session.Document.IsViewportConstructing);

        var x=PanelSession.Named<NumericUpDown>(modeling,"ModelingSizeXInput");
        x.Focus();
        await PanelSession.Settle();
        Assert.True(session.Document.IsViewportConstructing);

        // Actually editing the value switches to typed mode.
        var box=Assert.Single(x.GetVisualDescendants().OfType<TextBox>());
        Assert.True(box.Focus());box.SelectAll();await session.TypeAsync("35");
        await PanelSession.Settle();
        Assert.False(session.Document.IsViewportConstructing);
    }

    /// <summary>
    /// P12 (2026-12-09, as Cadoryx.Tests.Window's tool form test): a parameter's name typed in a value box of the tool form puts its value in
    /// the box, shows the box in italics with the formula as its tip, and keeps the value linked to the parameter when Enter makes the body;
    /// a number typed afterwards takes the link away again.
    /// </summary>
    [AvaloniaFact]
    public async Task AParameterTypedInTheToolFormStaysLinkedToIt()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.Document.Session.ExecuteAsync(new SetParametersCommand(new([new(Guid.NewGuid(),"W",ParameterDimension.Length,"120mm")],[])));
        var before=NumberExpression.Parameters;
        NumberExpression.Parameters=name=>NumberExpression.Lookup(session.Document.Session.Snapshot,name);
        try
        {
            var view=session.View<PropertiesToolboxView>();
            var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
            session.Document.StartTool("Box");
            await PanelSession.Until(()=>session.Main.Properties.IsModeling,"the tool's values");
            await PanelSession.Settle();
            var x=PanelSession.Named<NumericUpDown>(modeling,"ModelingSizeXInput");
            Assert.Same(session.Document.SizeXLink,NumberBoxExpressions.GetLink(x));
            foreach(var (name,slot) in new[]{("ModelingSizeYInput",session.Document.SizeYLink),("ModelingSizeZInput",session.Document.SizeZLink),
                ("ModelingSizeWInput",session.Document.SizeWLink),("ExtrusionBackwardInput",session.Document.ExtrusionBackwardLink),("RevolveAngleInput",session.Document.AngleLink)})
                Assert.Same(slot,NumberBoxExpressions.GetLink(PanelSession.Named<NumericUpDown>(modeling,name)));
            var box=Assert.Single(x.GetVisualDescendants().OfType<TextBox>());
            Assert.True(box.Focus());box.SelectAll();await session.TypeAsync("W");
            await session.PressAsync(x,Key.Enter);
            await PanelSession.Until(()=>session.Document.Session.Snapshot.Bodies.Count==1&&!session.Document.IsWorking,"Enter to make the box");
            var feature=Assert.Single(session.Document.Session.Snapshot.Features.Values);
            Assert.Equal(120,Assert.IsType<BoxRecipe>(feature.Recipe).X,9);
            var book=session.Document.Session.Snapshot.Parameters;
            var binding=Assert.Single(book.Bindings);
            Assert.Equal((ParameterTarget.Feature(feature.Id,"X"),"W"),(binding.Target,book.Parameters.Single(p=>p.Id==binding.Parameter).Name));
            // Opened again, the box says what drives it; a number typed takes the link away.
            session.Document.EditFeature(feature.Id);await PanelSession.Settle();
            Assert.Equal("= W",ToolTip.GetTip(x));Assert.Equal(Avalonia.Media.FontStyle.Italic,x.FontStyle);
            Assert.True(box.Focus());box.SelectAll();await session.TypeAsync("90");
            Assert.Null(ToolTip.GetTip(x));Assert.Equal(Avalonia.Media.FontStyle.Normal,x.FontStyle);
            await session.PressAsync(x,Key.Enter);
            await PanelSession.Until(()=>session.Document.Session.Snapshot.Parameters.Bindings.IsEmpty&&!session.Document.IsWorking,"Enter to keep the number");
            Assert.Equal(90,Assert.IsType<BoxRecipe>(session.Document.Session.Snapshot.Features[feature.Id].Recipe).X,9);
        }
        finally{NumberExpression.Parameters=before;}
    }

    [AvaloniaFact]
    public async Task TheArrowsOpenTheClosedMaterialListWithoutChoosing()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var view=session.View<PropertiesToolboxView>();
        session.Document.Selection.Replace([session.Target("Block")]);
        await PanelSession.Until(()=>session.Main.Properties.ShowsSelection,"the selection's properties");
        await PanelSession.Settle();
        var materials=session.Document.Session.Snapshot.Materials.Count;
        var list=PanelSession.Named<ComboBox>(view,"MaterialInput");
        Assert.False(list.IsTextSearchEnabled);
        Assert.Contains(session.Main.Properties.MaterialChoices,c=>c.Library is not null);
        await session.PressAsync(list,Key.Down);
        Assert.True(list.IsDropDownOpen);
        Assert.Null(session.Main.Properties.SelectedMaterialChoice);
        Assert.Equal(materials,session.Document.Session.Snapshot.Materials.Count);
        // In the open list the arrows move only the highlight.
        await session.PressAsync(list,Key.Down);
        Assert.Null(session.Main.Properties.SelectedMaterialChoice);
        Assert.Equal(materials,session.Document.Session.Snapshot.Materials.Count);
        list.IsDropDownOpen=false;
        await PanelSession.Settle();
    }

    [AvaloniaFact]
    public async Task EnterInTheInstancePlacementPlacesTheInstanceWithoutAButton()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var view=session.View<PropertiesToolboxView>();
        session.Document.Selection.Replace([session.Target("Block")]);
        await PanelSession.Until(()=>session.Document.Placement.HasOccurrence,"the instance's placement");
        await PanelSession.Settle();
        var placement=PanelSession.Named<InstancePlacementView>(view,"InstancePlacement");
        Assert.True(placement.IsEffectivelyVisible);
        var expander=PanelSession.Named<Expander>(placement,"PlacementExpander");
        Assert.False(expander.IsExpanded);
        Assert.True(PanelSession.Named<TextBlock>(placement,"EnterHint").IsVisible);
        expander.IsExpanded=true;
        await PanelSession.Settle();
        var vm=session.Document.Placement;
        Assert.True(vm.CanMove);
        int steps=session.Document.Session.UndoNames.Count;
        var x=PanelSession.Named<NumericUpDown>(placement,"XInput");
        x.Value=25;
        await PanelSession.Settle();
        // A value alone moves nothing.
        Assert.True(vm.HasPlacementChanges);
        Assert.Equal(steps,session.Document.Session.UndoNames.Count);
        Assert.Same(vm.ApplyCommand,placement.CommandFor(x));
        Assert.Null(placement.CommandFor(expander));
        await session.PressAsync(x,Key.Enter);
        await PanelSession.Until(()=>session.Document.Session.UndoNames.Count==steps+1,"Enter to place the instance");
        await PanelSession.Until(()=>!vm.HasPlacementChanges,"the placement to be the instance's");
        Assert.Equal(25,vm.X,6);
    }

    /// <summary>
    /// Changing the language with a body selected changes nothing in the body and reports nothing: the panel's view is made again for the
    /// new language, and the old one's layer list, emptied as it went, set the layer to none, which was applied and refused ("Select a valid
    /// layer." in the status bar after each change, 2026-12-08, the self-check's pictures).
    /// </summary>
    [AvaloniaFact]
    public async Task TheLayerListShowsTheBodysLayerWhenTheBodyIsSelectedAgain()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var view=session.View<PropertiesToolboxView>();
        var properties=session.Main.Properties;
        var layer=session.Body("Block").LayerId;
        var combo=PanelSession.Named<ComboBox>(view,"LayerInput");
        Cadoryx.Db.CadLayer? Shown()=>combo.SelectedItem as Cadoryx.Db.CadLayer;
        var trace=new List<string>();
        void State(string when)=>trace.Add($"{when}: vm {properties.SelectedLayer}, combo value {combo.SelectedValue}, item {Shown()?.Name}, index {combo.SelectedIndex}, items {combo.ItemCount}");
        properties.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(properties.SelectedLayer))State("vm changed");};
        combo.PropertyChanged+=(_,e)=>{if(e.Property==Avalonia.Controls.Primitives.SelectingItemsControl.SelectedValueProperty||e.Property==Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty)State($"combo {e.Property.Name} {e.OldValue}->{e.NewValue}");};
        for(int round=1;round<=3;round++)
        {
            State($"before select {round}");
            session.Document.Selection.Replace([session.Target("Block")]);
            await PanelSession.Until(()=>properties.ShowsSelection,"the selection's properties");
            await PanelSession.Settle();
            State($"selected {round}");
            Assert.True(Shown()?.Id==layer,$"Selection {round}: the layer list shows {Shown()?.Name ?? "nothing"} (the panel's layer {properties.SelectedLayer}).\n"+string.Join("\n",trace));
            session.Document.Selection.Replace([]);
            await PanelSession.Until(()=>!properties.ShowsSelection,"no selection");
            await PanelSession.Settle();
            State($"deselected {round}");
        }
        Assert.Equal(layer,session.Body("Block").LayerId);
    }

    [AvaloniaFact]
    public async Task ChangingTheLanguageWithABodySelectedReportsNothing()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var properties=session.Main.Properties;
        session.Document.Selection.Replace([session.Target("Block")]);
        await PanelSession.Until(()=>properties.ShowsSelection,"the selection's properties");
        await PanelSession.Settle();
        var layer=session.Body("Block").LayerId;
        int steps=session.Document.Session.UndoNames.Count;
        var cleared=new List<string>();
        void Watch(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
        {
            if(e.PropertyName==nameof(properties.SelectedLayer)&&properties.SelectedLayer is null)cleared.Add(Environment.StackTrace);
        }
        properties.PropertyChanged+=Watch;
        var before=session.Main.CurrentCultureLCID;
        try
        {
            foreach(var lcid in new[]{"2052","1041",before.ToString(System.Globalization.CultureInfo.InvariantCulture)})
            {
                session.Document.ToolStatus="";
                try{session.Main.ChangeCultureCommand.Execute(lcid);await PanelSession.Settle();await properties.PendingApply;await PanelSession.Settle();}
                catch(Exception error){Assert.Fail($"{lcid}: {error}\nThe layer was set to none at:\n"+string.Join("\n----\n",cleared));}
                Assert.True(session.Document.ToolStatus=="",$"{lcid}: \"{session.Document.ToolStatus}\"; the layer was set to none at:\n"+string.Join("\n----\n",cleared));
                Assert.Equal(layer,properties.SelectedLayer);
                Assert.Equal(layer,session.Body("Block").LayerId);
                Assert.Equal(steps,session.Document.Session.UndoNames.Count);
            }
        }
        finally
        {
            properties.PropertyChanged-=Watch;
            if(session.Main.CurrentCultureLCID!=before)session.Main.ChangeCultureCommand.Execute(before.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// P11 (2026-12-09; WPF: EditorWindowTests.AnAdditionOrACutBeingEditedCanBecomeTheOtherAndABodyOfItsOwnStaysOne): a cut being edited can
    /// become an addition in the form; an extrusion that made a body of its own keeps doing so, and its choice cannot be changed.
    /// </summary>
    [AvaloniaFact]
    public async Task AnAdditionOrACutBeingEditedCanBecomeTheOtherAndABodyOfItsOwnStaysOne()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var document=session.Document;
        // A 10 x 10 square on the XY plane, extruded 5 each way: half of it is in the block, so it can be cut from it or added to it.
        document.StartViewportSketch("Rectangle");
        document.ViewportSketchPointer(new(10,10,0),true);document.ViewportSketchPointer(new(20,20,0),true);
        Assert.True(await document.FinishViewportSketchAsync(),document.ToolStatus);
        document.Selection.Replace([]);
        document.StartSketchFeature("Extrude");document.SketchFeatureResult="Cut";document.ExtrusionEnd="Symmetric";document.SizeZ=10;document.UseTypedValues();
        await document.ApplyToolCommand.ExecuteAsync(null);
        var cut=document.Session.Snapshot.Bodies.Values.Single().Producer!.Value;
        Assert.Equal(ExtrusionOperation.Cut,((ExtrudeRecipe)document.Session.Snapshot.Features[cut].Recipe).Options!.Operation);
        Assert.Equal(40*30*20-10*10*5,document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,3);
        var view=session.View<PropertiesToolboxView>();
        var modeling=PanelSession.Named<ModelingToolboxView>(view,"ModelingParameters");
        var result=PanelSession.Named<ComboBox>(modeling,"SketchFeatureResultInput");

        // Opened for editing, the cut can be made an addition in the form.
        document.EditFeature(cut);await PanelSession.Settle();
        Assert.True(PanelSession.Shown(result));Assert.True(result.IsEffectivelyEnabled);Assert.Equal("Cut",result.SelectedValue);
        result.SelectedIndex=document.SketchFeatureResults.ToList().FindIndex(c=>c.Key=="Add");
        Assert.Equal("Add",document.SketchFeatureResult);
        await document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Equal(ExtrusionOperation.Fuse,((ExtrudeRecipe)document.Session.Snapshot.Features[cut].Recipe).Options!.Operation);
        Assert.Equal(40*30*20+10*10*5,document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,3);

        // An extrusion that made a body of its own: the choice is shown and cannot be changed.
        document.StartSketchFeature("Extrude");document.SketchFeatureResult="NewBody";document.SizeZ=5;document.UseTypedValues();
        await document.ApplyToolCommand.ExecuteAsync(null);
        var own=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is ExtrudeRecipe {Options:null or {Operation:ExtrusionOperation.NewBody}}).Id;
        document.EditFeature(own);await PanelSession.Settle();
        Assert.True(PanelSession.Shown(result));Assert.False(result.IsEffectivelyEnabled);Assert.Equal("NewBody",result.SelectedValue);
        document.CancelModeling();
    }
}
