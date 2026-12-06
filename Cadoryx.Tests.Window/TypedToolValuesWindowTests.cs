using System.Windows;
using System.Windows.Input;
using Cadoryx.Db.Features;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06: a tool starts waiting to be drawn in the 3D view. Since the form of its values lost the "Calculate preview" and
/// "Confirm" buttons (12-05), sizes typed in the form then did nothing: Enter was ignored, and the mouse had to draw the shape,
/// which overwrote what was typed. Enter in the form makes the body from the values in the form.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task SizesTypedWhileTheToolWaitsToBeDrawnMakeTheBodyOnEnter()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        main.StartToolCommand.Execute("Box");await HiddenDesktop.Settle(300);
        Assert.True(document.IsViewportConstructing);Assert.Empty(document.Session.Snapshot.Bodies);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var modeling=(ModelingToolboxView)properties.FindName("ModelingParameters");
        Assert.True(modeling.IsVisible);
        // The sizes typed. (The hidden desktop gives the form no keyboard focus, so here the drawing is ended by Enter alone;
        // with the keyboard in the form the first changed value ends it and the preview follows by itself.)
        modeling.ModelingSizeXInput.Value=120;modeling.ModelingSizeYInput.Value=60;modeling.ModelingSizeZInput.Value=15;
        Assert.Equal(120,document.SizeX);
        modeling.ModelingSizeXInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(modeling)!,0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
        await Until(()=>document.Session.Snapshot.Bodies.Count==1&&!document.IsWorking,()=>"No body after Enter: "+document.ToolStatus);
        Assert.False(document.IsViewportConstructing);
        var box=Assert.IsType<BoxRecipe>(document.Session.Snapshot.Features.Values.Single().Recipe);
        Assert.Equal((120d,60d,15d),(box.X,box.Y,box.Z));
        await Until(()=>viewport.VisibleBodyCount==1);
    });
}
