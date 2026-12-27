using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.Db.History;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The datum editor (Cadoryx.wpf/Views/DatumEditorWindow.xaml.cs). Its 3D view of the chosen source body is a native OCCT view of its own,
/// where a face, an edge or a vertex is picked for the datum being made; the view goes with the window.
/// </summary>
public partial class DatumEditorWindow : Window
{
    private readonly EditorClosing closing;
    public DatumEditorViewModel Editor {get;}
    public OcctViewportHost Host {get;}
    /// <summary>For the XAML previewer only.</summary>
    public DatumEditorWindow(){InitializeComponent();Editor=null!;Host=null!;closing=null!;}
    public DatumEditorWindow(DatumEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;Host=new(editor.Assets);ViewportContainer.Child=Host;
        Host.Ready+=OnReady;Host.Error+=OnError;editor.SceneChanged+=OnScene;editor.CloseRequested+=OnClose;
        SourcePanel.SizeChanged+=(_,_)=>PlaneSourceValues.MaxHeight=Math.Min(220,SourcePanel.Bounds.Height*0.3);
        // The native view is destroyed when it leaves the window (WPF: Host.Dispose()).
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>
        {
            Editor.CloseRequested-=OnClose;Editor.SceneChanged-=OnScene;
            if(Host.Viewport is {} viewport)viewport.LocalTopologySelected-=OnPick;
            ViewportContainer.Child=null;
        });
    }
    private void OnReady(object? sender,EventArgs e)
    {
        if(Host.Viewport is not {} viewport)return;
        viewport.LocalTopologySelected+=OnPick;Refresh();viewport.FitAll();
    }
    private async void OnPick(object? sender,Cadoryx.Rendering.Occt.LocalTopologyPick pick)
    {if(Editor.CanPickNative&&pick.Exact is {} selection){await Editor.PickExactAsync(selection);Refresh();}}
    private void OnError(object? sender,Exception e)=>Editor.Status=CadMessageText.Of(e);
    private void OnScene(object? sender,EventArgs e)=>Refresh();
    private void Refresh()
    {
        if(Host.Viewport is not {} viewport||Editor.Scene is not {} scene)return;viewport.SetScene(scene);
        if(Editor.NativeSource is {} source)viewport.SetExactSelectionSource(Editor.Snapshot.Id,source.Feature);else viewport.ClearExactSelectionSource();
        viewport.SetBoxSelection(null,Editor.CanPickNative?(Editor.PickEdges?TopologyKind.Edge:TopologyKind.Face):null);viewport.HighlightExactSelections(Editor.NativeSelections);
    }
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Opens the datum editor beside the 3D view (WPF: DatumEditorHost).</summary>
public sealed class DatumEditorHost : IDatumEditorHost
{
    public Task ShowAsync(DatumEditorViewModel editor)=>EditorWindows.ShowAsync(new DatumEditorWindow(editor));
}
