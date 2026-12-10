using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// While an editor window is open the panels that change the document take no input and say so (Cadoryx.wpf/Controls/EditorLock.cs; WPF test:
/// EditorFlowWindowTests); the review panel stays usable. And every side panel's view model has its view.
/// </summary>
public sealed class EditorLockAndRegistrationTests
{
    [AvaloniaFact]
    public async Task WhileAnEditorIsOpenTheDocumentsPanelsRefuseInputAndTheReviewPanelDoesNot()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var main=session.Main;
        var tree=session.View<ModelTreeToolboxView>();
        var vm=main.ModelTree;
        foreach(var row in vm.Items)row.IsExpanded=true;
        await PanelSession.Settle();
        var blockRow=tree.GetVisualDescendants().OfType<Panel>().First(p=>p.Name=="Row"&&p.DataContext is ModelTreeItemViewModel {Name:"Block",Target:not null});

        main.IsEditorOpen=true;
        main.StatusText="";
        // A press in the model tree selects nothing and says that an editor is open.
        await session.ClickAsync(blockRow);
        Assert.Empty(session.Document.Selection.Items);
        Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);

        // Keys and typed text in the command line are refused.
        main.StatusText="";
        var input=PanelSession.Named<TextBox>(session.View<CommandLineToolboxView>(),"CommandInput");
        input.Focus();
        await session.TypeAsync("BOX");
        Assert.Equal("",main.CommandLine.CommandText);
        Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);
        main.StatusText="";
        await session.PressAsync(input,Key.Up);
        Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);

        // A press in the Properties panel too.
        main.StatusText="";
        await session.ClickAsync(session.View<PropertiesToolboxView>());
        Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);

        // The review panel stays usable.
        main.Review.IsOpen=true;
        await PanelSession.Settle();
        main.StatusText="";
        await session.ClickAsync(PanelSession.Named<Expander>(session.View<ReviewToolboxView>(),"InterferenceExpander"));
        Assert.Equal("",main.StatusText);

        // With the editor closed the tree selects again.
        main.IsEditorOpen=false;
        await session.ClickAsync(blockRow);
        Assert.Equal(new[]{session.Target("Block")},session.Document.Selection.Items.ToArray());
    }

    [AvaloniaFact]
    public async Task EverySidePanelAndTheViewsInsideThemHaveTheirView()
    {
        await using var session=await PanelSession.OpenAsync();
        var main=session.Main;
        TestContext.Current.TestOutputHelper?.WriteLine("Panels open when the window had opened: "+string.Join(", ",session.InitiallyOpen));
        Assert.IsType<ModelTreeToolboxView>(ViewRegistry.Create(main.ModelTree));
        Assert.IsType<PropertiesToolboxView>(ViewRegistry.Create(main.Properties));
        Assert.IsType<ReviewToolboxView>(ViewRegistry.Create(main.Review));
        Assert.IsType<BomToolboxView>(ViewRegistry.Create(main.Bom));
        Assert.IsType<MessagesToolboxView>(ViewRegistry.Create(main.Messages));
        Assert.IsType<CommandLineToolboxView>(ViewRegistry.Create(main.CommandLine));
        Assert.IsType<AiAssistantToolboxView>(ViewRegistry.Create(main.AiAssistant));
        Assert.IsType<DocumentReviewView>(ViewRegistry.Create(session.Document.Review));
        Assert.IsType<InstancePlacementView>(ViewRegistry.Create(session.Document.Placement));
        Assert.IsType<AssemblyConstraintsView>(ViewRegistry.Create(session.Document.AssemblyConstraints));
        Assert.IsType<AssemblyMateOptionsView>(ViewRegistry.Create(session.Document.AssemblyConstraints.Options));
        Assert.IsType<ComponentInsertionView>(ViewRegistry.Create(session.Document.ComponentInsertion));
        Assert.IsType<DatumToolView>(ViewRegistry.Create(session.Document.DatumTool));
        Assert.IsType<SheetMetalConversionToolView>(ViewRegistry.Create(session.Document.SheetMetalConversionTool));
        Assert.IsType<SketchedBendToolView>(ViewRegistry.Create(session.Document.SketchedBend));
        Assert.IsType<EdgeFlangeToolView>(ViewRegistry.Create(session.Document.EdgeFlangeTool));
        // The panels open by default are shown in the window with their view models.
        Assert.Same(main.ModelTree,session.View<ModelTreeToolboxView>().DataContext);
        Assert.Same(main.Properties,session.View<PropertiesToolboxView>().DataContext);
        Assert.Same(main.CommandLine,session.View<CommandLineToolboxView>().DataContext);
    }
}
