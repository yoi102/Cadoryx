using System.Windows;
using System.Windows.Controls;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-16 (seen while the review of 12-15 was worked off; Avalonia: EditorsB/EditorReachTests.cs): every window of an editor, and the
/// vault, the properties and the delivery, show all they hold, or scroll to it, at each width they open with beside the 3D view and as small
/// as they can be made, in each language. The least width of six of them had been lowered to 640 without their content following: the forms
/// of the datum editor were cut off at their right edge, and the lists of its axes and points had no width at all.
/// </summary>
public sealed partial class EditorWindowTests
{
    public static TheoryData<string> EveryEditor=>
    [
        "Parameters","Datums","Repetition","AssemblyRepetition","Hole","Thread","Extrusion","SheetMetal","Mechanism","Cam","StaticStudy","StandardPart","ExplodedViews","Configurations",
        "LocalFeature","HistoryQuery","Sketch","Contour Fillet","Contour Chamfer","Vault","Properties","Delivery",
        .. Enum.GetNames<GuidedEditorKind>().Select(k=>"Guided "+k),.. Enum.GetNames<SurfaceEditOperation>().Select(k=>"Surface "+k),
        .. Enum.GetNames<WeldmentMode>().Select(k=>"Weldment "+k),.. Enum.GetNames<FaceFeatureKind>().Select(k=>"Face "+k)
    ];

    private static async Task<(Window Window,CadDocumentViewModel Document)> OpenEditor(string editor)
    {
        var d=await Document((Block,"Block"),(new CylinderRecipe(8,40,RigidTransform3d.Translate(80,0,0)),"Pin"));
        var (name,kind)=editor.Split(' ') is [var first,var second]?(first,second):(editor,"");
        return(name switch
        {
            "Parameters"=>new ParameterEditorWindow(new(d,Kernel)),
            "Datums"=>new DatumEditorWindow(new(d,Kernel)),
            "Repetition"=>new RepetitionEditorWindow(new(d,Kernel)),
            "AssemblyRepetition"=>new AssemblyRepetitionEditorWindow(new(d,Kernel)),
            "Hole"=>new HoleEditorWindow(new(d,Kernel)),
            "Thread"=>new ThreadFeatureEditorWindow(new(d,Kernel)),
            "Extrusion"=>new ExtrusionEditorWindow(new(d,Kernel)),
            "SheetMetal"=>new SheetMetalEditorWindow(new(d,Kernel)),
            "Mechanism"=>new MechanismEditorWindow(new(d,Kernel)),
            "Cam"=>new CamEditorWindow(new(d,Kernel)),
            "StaticStudy"=>new StaticStudyWindow(new(d,Kernel)),
            "StandardPart"=>new StandardPartWindow(new(d)),
            "ExplodedViews"=>new ExplodedViewEditorWindow(new(d)),
            "Configurations"=>new ConfigurationEditorWindow(new(d,Kernel,new Cadoryx.IO.CadDocumentStorage())),
            "LocalFeature"=>new LocalFeatureWindow(new(d.Session,Kernel)),
            "HistoryQuery"=>new HistoryQueryWindow(new(d.Session,Kernel)),
            "Vault"=>new PdmVaultWindow(new(new Cadoryx.IO.CadDocumentStorage(),author:"Ada")),
            "Properties"=>new CustomPropertiesWindow(new(d,d.Session.Snapshot.Features.Values.First().PartId)),
            "Delivery"=>new DeliveryWindow(new(d.Session.Snapshot),"Part"),
            "Sketch"=>new SketchEditorWindow(new(d,Kernel,new Cadoryx.Sketching.ManagedSketchConstraintSolver(),
                CadSketch.Create(d.Session.Snapshot.Features.Values.First().PartId,"Sketch",RigidTransform3d.Identity),true)),
            "Contour"=>new ContourLocalEditorWindow(new(d,Kernel,Enum.Parse<LocalFeatureOperation>(kind))),
            "Guided"=>new GuidedEditorWindow(new(d,Kernel,Enum.Parse<GuidedEditorKind>(kind))),
            "Surface"=>new SurfaceEditorWindow(new(d,Kernel,Enum.Parse<SurfaceEditOperation>(kind))),
            "Weldment"=>new WeldmentEditorWindow(new(d,Kernel,Enum.Parse<WeldmentMode>(kind))),
            "Face"=>(Window)new FaceFeatureEditorWindow(new(d,Kernel,Enum.Parse<FaceFeatureKind>(kind))),
            _=>throw new ArgumentOutOfRangeException(nameof(editor),editor,null)
        },d);
    }

    [Theory]
    [MemberData(nameof(EveryEditor))]
    public async Task EveryEditorShowsAllItHolds(string editor)
    {
        var found=new List<string>();
        foreach(string language in new[]{"en-US","zh-CN","ja-JP"})
            await InLanguage(language,()=>OpenEditor(editor),async (window,_)=>
            {
                await HiddenDesktop.Settle(150);
                foreach(var (width,height) in Sizes(window))
                {
                    if(height<window.MinHeight)window.MinHeight=height;
                    window.Width=width;window.Height=height;window.UpdateLayout();await HiddenDesktop.Settle();
                    foreach(var tab in Tree(window).OfType<TabControl>().Where(t=>t.IsVisible).SelectMany(t=>t.Items.OfType<TabItem>()).DefaultIfEmpty(null).ToArray())
                    {
                        if(tab is not null){tab.IsSelected=true;window.UpdateLayout();await HiddenDesktop.Settle();}
                        found.AddRange(EditorReach.Problems(window).Select(p=>$"{language} {editor}{(tab is null?"":$", tab '{tab.Header}'")} at {width:0}x{height:0}: {p}"));
                    }
                }
            });
        Assert.True(found.Count==0,string.Join(Environment.NewLine,found));
    }

    /// <summary>
    /// The sizes <paramref name="window"/> has beside the 3D view: as wide as it is drawn for; half of a main window 1920 and 1366 wide; as
    /// small as the user can make it; and lower still on a low screen (1080 lines at 175 %), where <see cref="Cadoryx.wpf.Controls.WindowFit"/> lets it be.
    /// </summary>
    private static (double Width,double Height)[] Sizes(Window window)
    {
        double wide=window.Width,high=window.Height,least=window.MinWidth;
        return [.. new[]{(wide,high),(Math.Min(wide,Math.Max(least,960)),high),(Math.Min(wide,Math.Max(least,683)),high),(least,window.MinHeight),(least,Math.Min(window.MinHeight,537))}.Distinct()];
    }
}
