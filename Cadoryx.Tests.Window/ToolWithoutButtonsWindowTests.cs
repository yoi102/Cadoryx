using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using MahApps.Metro.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (user, with a picture of the Calculate preview, Confirm and Cancel buttons and the "preview ready" line under the
/// tool's values: "不要这些吧、都没用的"): the form has none of them. A value changed in it is previewed by itself, Enter keeps
/// the result and Esc gives it up, in the form and in the 3D view, and what the tool says is in the status bar.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheToolsValuesHaveNoButtonsAChangedValueIsPreviewedByItselfAndEnterKeepsIt()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        var pane=Tree(window).OfType<ViewportPane>().First();
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await Until(()=>viewport.VisibleBodyCount==1);
        var feature=document.Session.Snapshot.Features.Values.Single().Id;
        BoxRecipe Box()=>(BoxRecipe)document.Session.Snapshot.Features[feature].Recipe;
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var modeling=(ModelingToolboxView)properties.FindName("ModelingParameters");
        void Press(UIElement at,Key key)=>at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(modeling)!,0,key){RoutedEvent=Keyboard.KeyDownEvent});
        string[] Shown()=>[..Tree(modeling).OfType<TextBlock>().Where(t=>t.IsVisible&&t.Text.Length>0).Select(t=>t.Text)];

        // The feature opened for editing: its values, and under them no button to preview, confirm or cancel and no status line.
        document.EditFeature(feature);await HiddenDesktop.Settle(300);
        Assert.True(modeling.IsVisible);Assert.Equal(40,modeling.ModelingSizeXInput.Value);
        foreach(var name in new[]{"ModelingPreviewButton","ModelingConfirmButton","ModelingCancelButton","ModelingStatusText"})Assert.Null(modeling.FindName(name));
        Assert.DoesNotContain(Tree(modeling).OfType<Button>().Where(b=>b.IsVisible),b=>b.Content as string is "计算预览" or "确认" or "取消");
        // What the tool says is in the status bar; the form does not repeat it.
        Assert.Equal(document.ToolStatus,main.StatusText);Assert.DoesNotContain(document.ToolStatus,Shown());
        // Under the tool's name the form says how the values are kept, not how a body is drawn.
        Assert.Equal(Strings.ModelingEditHint,((TextBlock)modeling.FindName("ModelingHintText")).Text);Assert.Contains(Strings.ModelingEditHint,Shown());
        Assert.DoesNotContain(document.ViewportDrawingHint,Shown());
        // Left as it is, nothing is previewed, however long.
        await HiddenDesktop.Settle((int)ModelingToolboxView.PreviewDelay.TotalMilliseconds+300);
        Assert.False(document.HasPreview);Assert.False(document.IsPreviewWanted);

        // A value changed in the form: a moment later the preview is there by itself. The status bar says so and names the two keys.
        var before=document.Session.Snapshot;
        modeling.ModelingSizeXInput.Value=55;
        Assert.Equal(55,document.SizeX);Assert.True(document.IsPreviewWanted);Assert.False(document.HasPreview);
        await Until(()=>document.HasPreview,()=>"No preview after the value was changed: "+document.ToolStatus);
        Assert.Same(before,document.Session.Snapshot);
        Assert.Equal(Strings.PreviewReadyStatus,main.StatusText);Assert.Contains("Enter",main.StatusText);Assert.Contains("Esc",main.StatusText);
        Assert.Equal(new[]{("Enter",Strings.HintConfirm),("Esc",Strings.HintCancel)},main.InputHints.Take(2).Select(hint=>(hint.Keys,hint.Action)));
        Assert.DoesNotContain(Strings.PreviewReadyStatus,Shown());
        // Stepped quickly through several values it is previewed once they rest, for the last one.
        foreach(double value in new[]{56d,57,58,59,60})modeling.ModelingSizeXInput.Value=value;
        Assert.False(document.HasPreview);
        await Until(()=>document.HasPreview);Assert.Equal(60,document.SizeX);

        // Enter in the form keeps it: the feature has the new value and is closed; the panel shows the selection again.
        Press(modeling.ModelingSizeXInput,Key.Enter);
        await Until(()=>Box().X==60,()=>"Enter did not keep the preview: "+document.ToolStatus);await HiddenDesktop.Settle(200);
        Assert.Null(document.EditingFeature);Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.False(modeling.IsVisible);
        Assert.DoesNotContain(main.InputHints,hint=>hint.Keys=="Enter");

        // Esc in the form gives a changed value up: nothing is changed, and the feature is closed.
        var kept=document.Session.Snapshot;
        document.EditFeature(feature);await HiddenDesktop.Settle(200);
        modeling.ModelingSizeYInput.Value=77;await Until(()=>document.HasPreview);
        Press(modeling.ModelingSizeYInput,Key.Escape);await HiddenDesktop.Settle(300);
        Assert.Same(kept,document.Session.Snapshot);Assert.Null(document.EditingFeature);Assert.False(document.HasPreview);Assert.False(document.IsPreviewWanted);
        // After it no preview comes up late.
        await HiddenDesktop.Settle((int)ModelingToolboxView.PreviewDelay.TotalMilliseconds+300);Assert.False(document.HasPreview);

        // Enter does not wait for the preview: pressed at once after the value, in the form or in the 3D view, it previews and keeps.
        document.EditFeature(feature);await HiddenDesktop.Settle(200);
        modeling.ModelingSizeZInput.Value=33;Press(modeling.ModelingSizeZInput,Key.Enter);
        await Until(()=>Box().Z==33,()=>"Enter at once did not keep the value: "+document.ToolStatus);await HiddenDesktop.Settle(200);
        document.EditFeature(feature);await HiddenDesktop.Settle(200);
        modeling.ModelingSizeZInput.Value=44;pane.Shortcut(new(0x0D,0));
        await Until(()=>Box().Z==44,()=>"Enter in the view did not keep the value: "+document.ToolStatus);await HiddenDesktop.Settle(200);
        Assert.Null(document.EditingFeature);

        // A feature opened and left as it was: Enter in the view closes it, and nothing is committed.
        kept=document.Session.Snapshot;
        document.EditFeature(feature);await HiddenDesktop.Settle(200);
        pane.Shortcut(new(0x0D,0));await HiddenDesktop.Settle(300);
        Assert.Null(document.EditingFeature);Assert.Same(kept,document.Session.Snapshot);

        // A value that cannot be: no preview, the status bar says why, and no error is logged for it while the user is at it.
        document.EditFeature(feature);await HiddenDesktop.Settle(200);
        int messages=main.Messages.Messages.Count;
        modeling.ModelingSizeXInput.Value=-5;
        await HiddenDesktop.Settle((int)ModelingToolboxView.PreviewDelay.TotalMilliseconds+600);
        Assert.False(document.HasPreview);Assert.False(document.IsWorking);
        Assert.Equal(document.ToolStatus,main.StatusText);Assert.NotEqual(Strings.PreviewReadyStatus,main.StatusText);Assert.NotEqual(Strings.CalculatingPreview,main.StatusText);
        Assert.Equal(messages,main.Messages.Messages.Count);
        Press(modeling.ModelingSizeXInput,Key.Escape);await HiddenDesktop.Settle(200);Assert.Same(kept,document.Session.Snapshot);

        // Enter and Esc belong to an open list of a combo box and to a table in the form, not to the tool.
        // (A combo box opens its list only once it is shown: it gets a window of its own here.)
        var combo=new ComboBox{Items={"a","b"}};var grid=new DataGrid();var cell=new TextBox();
        var shown=new Window{Content=combo,Width=200,Height=80,ShowActivated=false,ShowInTaskbar=false};shown.Show();await HiddenDesktop.Settle(150);
        Assert.False(ModelingToolboxView.TakesKey(modeling.ModelingSizeXInput));Assert.False(ModelingToolboxView.TakesKey(combo));
        try{combo.IsDropDownOpen=true;await HiddenDesktop.Settle(100);Assert.True(combo.IsDropDownOpen);Assert.True(ModelingToolboxView.TakesKey(combo));combo.IsDropDownOpen=false;}
        finally{shown.Close();}
        Assert.True(ModelingToolboxView.TakesKey(grid));Assert.False(ModelingToolboxView.TakesKey(cell));Assert.False(ModelingToolboxView.TakesKey(null));
    });

    /// <summary>
    /// 2026-12-05 (user, of "a size dragged with an orange handle still waits for Enter": "要去改"): the drag is kept when the handle
    /// is released. The feature stays open for the next drag, and Undo takes one drag back.
    /// </summary>
    [ViewportFact]
    public Task ASizeDraggedWithAHandleIsKeptWhenTheHandleIsReleased()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        var pane=Tree(window).OfType<ViewportPane>().First();
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await Until(()=>viewport.VisibleBodyCount==1);
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(40);}
        document.FitView();await Still();
        var feature=document.Session.Snapshot.Features.Values.Single().Id;
        BoxRecipe Box()=>(BoxRecipe)document.Session.Snapshot.Features[feature].Recipe;
        var original=document.Session.Snapshot;

        // The feature opened: its size handles show. The ball of the width sits on the face at X = 40.
        document.EditFeature(feature);await HiddenDesktop.Settle(400);
        Assert.Equal(feature,document.EditingFeature);Assert.NotEmpty(viewport.SolidHandleScreenRadii);
        var ball=viewport.WorldToScreen(new(Block.X,Block.Y/2,Block.Z/2));var along=viewport.WorldToScreen(new(Block.X+30,Block.Y/2,Block.Z/2));
        Assert.True(Math.Abs(along.X-ball.X)+Math.Abs(along.Y-ball.Y)>20,$"30 mm along X are {along.X-ball.X},{along.Y-ball.Y} px: too little to drag.");

        // Dragged 30 mm outwards and released: the width is kept at once (it snaps to whole grid steps, so about 70), no preview
        // waits, and the status bar asks for no Enter.
        await Drag(host,ball,along);
        await Until(()=>Box().X>Block.X+15&&!document.IsWorking,()=>$"The drag was not kept: X {Box().X}, preview {document.HasPreview}, {document.ToolStatus}");await HiddenDesktop.Settle(300);
        double dragged=Box().X;Assert.InRange(dragged,Block.X+20,Block.X+40);
        Assert.False(document.HasPreview);Assert.DoesNotContain(main.InputHints,hint=>hint.Keys=="Enter");
        // The feature is still open, with its handles and its values, for the next change.
        Assert.Equal(feature,document.EditingFeature);Assert.Equal(CadModelingMode.Tool,document.ModelingMode);Assert.False(document.IsPreviewWanted);
        Assert.NotEmpty(viewport.SolidHandleScreenRadii);Assert.Equal(dragged,document.SizeX,6);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var modeling=(ModelingToolboxView)properties.FindName("ModelingParameters");
        Assert.True(modeling.IsVisible);Assert.Equal(dragged,modeling.ModelingSizeXInput.Value!.Value,6);
        Assert.Contains("松手即生效",((TextBlock)modeling.FindName("ModelingHintText")).Text);

        // A second drag, of the height (the ball on the top face), is a second step.
        var afterFirst=document.Session.Snapshot;
        var top=viewport.WorldToScreen(new(dragged/2,Block.Y/2,Block.Z));var up=viewport.WorldToScreen(new(dragged/2,Block.Y/2,Block.Z+20));
        await Drag(host,top,up);
        await Until(()=>Box().Z>Block.Z+8&&!document.IsWorking,()=>$"The second drag was not kept: Z {Box().Z}, {document.ToolStatus}");await HiddenDesktop.Settle(300);
        Assert.Equal(dragged,Box().X,6);Assert.Equal(feature,document.EditingFeature);

        // Undo takes the drags back one at a time; Esc then ends the editing and changes nothing more.
        main.UndoCommand.Execute(null);await Until(()=>ReferenceEquals(document.Session.Snapshot,afterFirst),()=>"Undo did not take the second drag back.");
        main.UndoCommand.Execute(null);await Until(()=>ReferenceEquals(document.Session.Snapshot,original),()=>"Undo did not take the first drag back.");
        pane.Shortcut(new(27,0));await HiddenDesktop.Settle(200);
        Assert.Null(document.EditingFeature);Assert.Same(original,document.Session.Snapshot);
    });
}
