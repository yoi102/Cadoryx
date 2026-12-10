using System.Runtime.CompilerServices;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The side panels and the views inside them (Cadoryx.wpf/Views/Toolboxes and the review, placement and relation views): the dock host and
/// any content control find them through <see cref="ViewRegistry"/>.
/// </summary>
internal static class PanelsRegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        ViewRegistry.Add<ModelTreeToolboxViewModel,ModelTreeToolboxView>();
        ViewRegistry.Add<PropertiesToolboxViewModel,PropertiesToolboxView>();
        ViewRegistry.Add<ReviewToolboxViewModel,ReviewToolboxView>();
        ViewRegistry.Add<BomToolboxViewModel,BomToolboxView>();
        ViewRegistry.Add<MessagesToolboxViewModel,MessagesToolboxView>();
        ViewRegistry.Add<CommandLineToolboxViewModel,CommandLineToolboxView>();
        ViewRegistry.Add<AiAssistantToolboxViewModel,AiAssistantToolboxView>();
        // The views the panels hold, for any other place that shows their view models.
        ViewRegistry.Add<DocumentReviewViewModel,DocumentReviewView>();
        ViewRegistry.Add<InstancePlacementViewModel,InstancePlacementView>();
        ViewRegistry.Add<AssemblyConstraintsViewModel,AssemblyConstraintsView>();
        ViewRegistry.Add<AssemblyMateOptionsViewModel,AssemblyMateOptionsView>();
        ViewRegistry.Add<ComponentInsertionViewModel,ComponentInsertionView>();
        ViewRegistry.Add<DatumToolViewModel,DatumToolView>();
        ViewRegistry.Add<SheetMetalConversionToolViewModel,SheetMetalConversionToolView>();
        ViewRegistry.Add<SketchedBendToolViewModel,SketchedBendToolView>();
        ViewRegistry.Add<SheetMetalEdgeFlangeToolViewModel,EdgeFlangeToolView>();
    }
}
