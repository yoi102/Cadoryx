using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Avalonia.Headless.XUnit;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// Convert to Sheet Metal (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5; WPF: SheetMetalConversionWindowTests) in the real main
/// window: the sheet-metal group's button starts the tool, its fixed face and values are in the Properties panel while it runs, the bottom
/// face and the four bottom edges of a block picked in the view make a tray (the fixed face green, the bends orange, the rips red), a second
/// click takes an edge back, Enter converts and the tree shows the conversion; opened from the tree its values are edited and Enter applies
/// them; a sheet-metal body is refused and Esc ends without a conversion.
/// </summary>
public sealed class SheetMetalConversionPanelTests
{
    private static ModelPick[] Picks(PanelSession session,string body,Func<global::OCCT.TopoDS_Shape,bool> wanted,global::OCCT.TopAbs_ShapeEnum kind)
    {
        var document=session.Document;var found=session.Body(body);var picks=new List<ModelPick>();
        var path=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==found.PartId).Path;
        using var shape=OcctGeometryBridge.ReadShape(found.Geometry,document.Session.Assets);
        using var map=TopologySnapshot.Create(shape);
        foreach(var t in map.Topology)
        {
            if(t.Kind!=kind)continue;
            using var sub=map.CopySubshape(t.Selection);
            if(wanted(sub))picks.Add(new(path,found.Id,t.Selection.Index,map.Fingerprint,null,null,
                kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE?TopologyKind.Face:TopologyKind.Edge));
        }
        return [..picks];
    }
    private static IEnumerable<ModelTreeItemViewModel> Rows(IEnumerable<ModelTreeItemViewModel> rows)
    {
        foreach(var row in rows.ToArray())
        {
            yield return row;
            if(row.Children.Count>0&&!row.IsExpanded)row.IsExpanded=true;
            foreach(var child in Rows(row.Children))yield return child;
        }
    }

    [AvaloniaFact]
    public async Task ABlockPickedInTheViewIsConvertedEditedFromTheTreeAndASheetIsRefused()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var document=session.Document;var tool=document.SheetMetalConversionTool;
        var button=Shell.ShellUi.ById<Button>(session.Window,"SheetMetalConvert");
        Assert.Same(tool.StartCommand,button.Command);
        button.Command!.Execute(null);
        await PanelSession.Until(()=>document.IsSheetMetalConversionActive&&document.IsModelPickPending&&document.ModelPickTakesEdges,"the tool to wait for a pick");
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,session.Main.StatusText);
        await PanelSession.Settle();
        var view=session.View<PropertiesToolboxView>();
        var form=PanelSession.Named<SheetMetalConversionToolView>(view,"SheetMetalConversionTool");
        Assert.Same(tool,form.DataContext);
        Assert.True(PanelSession.Shown(form));Assert.False(PanelSession.Shown(PanelSession.Named<StackPanel>(view,"SelectionProperties")));
        Assert.True(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"NameField")));
        Assert.Equal(SheetMetalConversionRecipe.DefaultThickness,tool.Thickness);

        // The bottom face, then the four bottom edges: a tray of five walls with four rips at its corners.
        var bottom=Assert.Single(Picks(session,"Block",s=>s.GetBoundingBox().Maximum.Z<1e-5,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE));
        var edges=Picks(session,"Block",s=>s.GetBoundingBox().Maximum.Z<1e-5,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        Assert.Equal(4,edges.Length);
        document.ReceiveModelPick(bottom);
        await PanelSession.Until(()=>tool.HasFixedFace&&document.IsModelPickPending,()=>"the fixed face: "+tool.Status);
        for(int i=0;i<edges.Length;i++)
        {
            document.ReceiveModelPick(edges[i]);
            int count=i+1;await PanelSession.Until(()=>tool.Bends.Count==count&&document.IsModelPickPending,()=>"bend "+count+": "+tool.Status);
        }
        // A second click takes an edge back, a third gives it again.
        document.ReceiveModelPick(edges[0]);
        await PanelSession.Until(()=>tool.Bends.Count==3&&document.IsModelPickPending,"the edge to be taken back");
        document.ReceiveModelPick(edges[0]);
        await PanelSession.Until(()=>tool.Bends.Count==4&&document.IsModelPickPending,"the edge to be taken again");
        await tool.Previewing;await PanelSession.Settle();
        Assert.Equal("",tool.Status);
        Assert.Equal(4,tool.PreviewGlyphs.Count(g=>g.State==DatumGlyphState.Fixed));
        Assert.Equal(4,tool.PreviewGlyphs.Count(g=>g.State==DatumGlyphState.Preview));
        Assert.Equal(4,tool.PreviewGlyphs.Count(g=>g.State==DatumGlyphState.Marked));
        Assert.All(tool.PreviewGlyphs,g=>Assert.Equal(DatumGlyphKind.Axis,g.Kind));
        // The rips are the block's upright edges, 20 mm long.
        Assert.All(tool.PreviewGlyphs.Where(g=>g.State==DatumGlyphState.Marked),g=>Assert.Equal(20,g.Size,9));
        Assert.Contains("5",PanelSession.Named<TextBlock>(form,"LayoutText").Text);

        // Enter (here with the keyboard in the name box) converts the block and ends the tool.
        var name=PanelSession.Named<TextBox>(form,"NameInput");name.Text="Tray";await PanelSession.Settle();
        Assert.Equal("Tray",tool.Name);
        await session.PressAsync(name,Key.Enter);
        await PanelSession.Until(()=>!document.IsSheetMetalConversionActive,()=>"Enter to convert: "+tool.Status);
        await tool.Running;
        Assert.False(session.HasBody("Block"));
        var feature=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalConversionRecipe);
        var recipe=(SheetMetalConversionRecipe)feature.Recipe;
        Assert.Equal("Tray",feature.Name);Assert.Equal(4,recipe.Bends.Length);Assert.Equal(2,recipe.Thickness);Assert.False(feature.IsStale);
        Assert.Equal(feature.Id,session.Body("Tray").Producer);
        Assert.False(document.IsModelPickPending);Assert.False(PanelSession.Shown(form));Assert.Empty(tool.PreviewGlyphs);
        Assert.Equal(string.Format(Strings.SheetMetalConversionDoneFormat,"Tray"),session.Main.StatusText);

        // The conversion is a row of the history; opened from there its values are edited and Enter applies them.
        var tree=session.Main.ModelTree;
        await PanelSession.Until(()=>Rows(tree.Items).Any(r=>r.Feature==feature.Id),"the conversion's row in the tree");
        var row=Rows(tree.Items).Single(r=>r.Feature==feature.Id);
        Assert.StartsWith(Lang.Strings.Strings.SheetMetalConversion,row.Kind);
        document.EditFeature(feature.Id);
        await PanelSession.Until(()=>document.IsSheetMetalConversionActive&&tool.IsEditing,"the conversion to open");
        await tool.Running;await tool.Previewing;await PanelSession.Settle();
        Assert.True(PanelSession.Shown(form));Assert.False(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"NameField")));
        Assert.Equal(12,tool.PreviewGlyphs.Length);Assert.False(document.IsModelPickPending);
        tool.Thickness=1.5;tool.SelectedRelief=tool.Reliefs.Single(r=>r.Kind==SheetMetalReliefKind.Obround);
        await tool.Previewing;await PanelSession.Settle();
        Assert.Equal("",tool.Status);
        await session.PressAsync(PanelSession.Named<NumericUpDown>(form,"ThicknessInput"),Key.Enter);
        await PanelSession.Until(()=>!document.IsSheetMetalConversionActive,()=>"Enter to apply: "+tool.Status);
        var edited=(SheetMetalConversionRecipe)document.Session.Snapshot.Features[feature.Id].Recipe;
        Assert.Equal(1.5,edited.Thickness);Assert.Equal(SheetMetalReliefKind.Obround,edited.Relief);Assert.False(document.Session.Snapshot.Features[feature.Id].IsStale);
        Assert.Equal(recipe.FixedFace,edited.FixedFace);Assert.Equal(recipe.Bends.ToArray(),edited.Bends.ToArray());

        // A face of the sheet is refused (it is sheet metal already); Esc ends the tool without a conversion.
        button.Command!.Execute(null);
        await PanelSession.Until(()=>document.IsSheetMetalConversionActive&&document.IsModelPickPending,"the tool again");
        document.ReceiveModelPick(Picks(session,"Tray",_=>true,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)[0]);
        await PanelSession.Until(()=>tool.Status.Length>0&&document.IsModelPickPending,"the sheet to be refused");
        Assert.False(tool.HasFixedFace);
        await session.PressAsync(PanelSession.Named<TextBox>(form,"NameInput"),Key.Escape);
        await PanelSession.Until(()=>!document.IsSheetMetalConversionActive,"Esc to end the tool");
        await tool.Running;
        Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalConversionRecipe);
        Assert.Empty(tool.PreviewGlyphs);Assert.False(document.IsModelPickPending);Assert.Equal(Strings.Ready,session.Main.StatusText);
    }
}
