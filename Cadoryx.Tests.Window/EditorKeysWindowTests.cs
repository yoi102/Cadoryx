using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (user, of the editors' own Calculate preview, Confirm and Cancel buttons: "要去改"): an editor window shows none of
/// the three. A line in their place names the keys: one Enter previews and keeps, Esc cancels. Here with the real sheet metal
/// editor; the same code serves the other thirteen editors, whose XAML is checked in the UI tests.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static void PressKey(Window window,Key key,bool preview)=>window.RaiseEvent(
        new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,0,key){RoutedEvent=preview?Keyboard.PreviewKeyDownEvent:Keyboard.KeyDownEvent});

    [Fact]
    public Task AnEditorShowsNoPreviewConfirmAndCancelButtonsAndOneEnterPreviewsAndKeeps()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((SheetMetalEditorWindow)window).Editor;await HiddenDesktop.Settle(200);
        // The three buttons are in the window for the keys, and not shown; the button that fits the view is.
        foreach(var name in new[]{"PreviewButton","ConfirmButton","CancelButton"})Assert.False(Find<Button>(window,name).IsVisible,name+" is shown.");
        Assert.True(Find<Button>(window,"FitViewButton").IsVisible);
        Assert.DoesNotContain(Tree(window).OfType<Button>().Where(b=>b.IsVisible),b=>b.Content as string==Strings.CalculatePreview||b.Content as string==Strings.Confirm||b.Content as string==Strings.Cancel);
        // Nor small ✓ / ✕ stand-ins for them (removed at the user's request on 2026-12-05, re-added once, removed again on 2026-12-14).
        Assert.DoesNotContain(Tree(window).OfType<Button>(),b=>b.Content as string is "✓" or "✕");
        // In their place: the line that names the keys.
        var hint=Assert.Single(Tree(window).OfType<TextBlock>(),t=>System.Windows.Automation.AutomationProperties.GetAutomationId(t)=="EditorKeysHint");
        Assert.True(hint.IsVisible);Assert.Equal(Strings.EditorKeysHint,hint.Text);
        Assert.Same(VisualTreeHelperParent(Find<Button>(window,"ConfirmButton")),VisualTreeHelperParent(hint));

        // A value changed, and one Enter: the preview is calculated, and when it is there it is kept. The window closes.
        var grid=Find<DataGrid>(window,"SheetFlangeGrid");
        for(int i=3;i>=1;i--){grid.SelectedIndex=i;await Press(Find<Button>(window,"RemoveFlangeButton"));}
        editor.Flanges[0].EndRadius=9;await HiddenDesktop.Settle();
        Assert.False(editor.CanConfirm);
        Find<TextBox>(window,"SheetOutlineInput").Focus();
        PressKey(window,Key.Enter,preview:true);
        await Until(()=>!window.IsLoaded,()=>"One Enter did not preview and keep: "+editor.Status);
        Assert.Equal(9,Assert.IsType<SheetMetalRecipe>(document.Session.Snapshot.Features.Values.Single().Recipe).Flanges.Single().EndRadius);
    });

    [Fact]
    public Task EscCancelsAnEditorAndEnterDoesNotKeepWhatCannotBePreviewed()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((SheetMetalEditorWindow)window).Editor;await HiddenDesktop.Settle(200);
        // An outline that is none: Enter calculates, the editor says what is wrong, and nothing is kept; the window stays.
        // (The hidden desktop gives no keyboard focus: Enter is handed the box it would be pressed in.)
        var outline=Find<TextBox>(window,"SheetOutlineInput");outline.Text="0,0; 10";Assert.NotEqual("0,0; 10",editor.Outline);
        Assert.True(DialogKeys.Handle(window,outline));
        await Until(()=>!editor.IsWorking&&editor.Status.Length>0,()=>editor.Status);await HiddenDesktop.Settle(200);
        Assert.True(window.IsLoaded);Assert.False(editor.CanConfirm);Assert.Empty(document.Session.Snapshot.Features);
        // The text typed in the box reached the editor before Enter ran.
        Assert.Equal("0,0; 10",editor.Outline);
        Assert.Contains(Tree(window).OfType<TextBlock>(),t=>t.Text==editor.Status&&t.IsVisible);
        // Esc cancels: the window closes and nothing is committed.
        PressKey(window,Key.Escape,preview:false);
        await Until(()=>!window.IsLoaded,()=>"Esc did not cancel the editor.");
        Assert.Empty(document.Session.Snapshot.Features);
    });

    /// <summary>
    /// In every editor the three buttons are not shown and the line that names the keys is: wholly inside the window, not cut
    /// off by its row, and not on top of a button that is shown. (Twelve of the fourteen editors; the assembly pattern and the
    /// choice of a sketch region's source need a document of their own kind and are checked in the XAML only.)
    /// </summary>
    [Theory]
    [InlineData("Extrusion")][InlineData("Sweep")][InlineData("Loft")][InlineData("Parameters")][InlineData("Repetition")][InlineData("Hole")]
    [InlineData("Surface")][InlineData("SheetMetal")][InlineData("Weldment")][InlineData("Shell")][InlineData("LocalFeatures")][InlineData("Datums")][InlineData("ContourFillet")]
    public Task EveryEditorShowsTheLineOfKeysWhollyInsideItsWindow(string editor)=>Show(async ()=>
    {
        var d=editor is "SheetMetal" or "Weldment"?await Document():await Document((Block,"Block"));
        Window window=editor switch
        {
            "Extrusion"=>new ExtrusionEditorWindow(new(d,Kernel)),
            "Sweep"=>new GuidedEditorWindow(new(d,Kernel,Cadoryx.ViewModels.GuidedEditorKind.Sweep)),
            "Loft"=>new GuidedEditorWindow(new(d,Kernel,Cadoryx.ViewModels.GuidedEditorKind.Loft)),
            "Parameters"=>new ParameterEditorWindow(new(d,Kernel)),
            "Repetition"=>new RepetitionEditorWindow(new(d,Kernel)),
            "Hole"=>new HoleEditorWindow(new(d,Kernel)),
            "Surface"=>new SurfaceEditorWindow(new(d,Kernel)),
            "SheetMetal"=>new SheetMetalEditorWindow(new(d,Kernel)),
            "Weldment"=>new WeldmentEditorWindow(new(d,Kernel,Cadoryx.ViewModels.WeldmentMode.Sketch3D)),
            "Shell"=>new FaceFeatureEditorWindow(new(d,Kernel,Cadoryx.ViewModels.FaceFeatureKind.Shell)),
            "LocalFeatures"=>new LocalFeatureWindow(new(d.Session,Kernel)),
            "Datums"=>new DatumEditorWindow(new(d,Kernel)),
            _=>new ContourLocalEditorWindow(new(d,Kernel,Cadoryx.Db.Features.LocalFeatureOperation.Fillet)),
        };
        return(window,d);
    },async (window,_)=>
    {
        await HiddenDesktop.Settle(300);
        var content=(FrameworkElement)window.Content;
        // Places in the window: the title bar's buttons are not inside the content.
        Rect Box(FrameworkElement element)=>element.TransformToAncestor(window).TransformBounds(new Rect(0,0,element.ActualWidth,element.ActualHeight));
        var inside=Box(content);
        // None of the three is shown, by whatever name the window gives them.
        var hidden=Tree(window).OfType<Button>().Where(b=>DialogKeys.GetEnterAction(b)!=DialogEnterAction.None||b.IsCancel).ToArray();
        Assert.Equal(3,hidden.Length);Assert.All(hidden,b=>Assert.False(b.IsVisible,(b.Content as string)+" is shown."));
        Assert.DoesNotContain(Tree(window).OfType<Button>().Where(b=>b.IsVisible),b=>b.Content as string==Strings.CalculatePreview||b.Content as string==Strings.Confirm||b.Content as string==Strings.Cancel);
        // Nor small ✓ / ✕ stand-ins for them (removed at the user's request on 2026-12-05, re-added once, removed again on 2026-12-14).
        Assert.DoesNotContain(Tree(window).OfType<Button>(),b=>b.Content as string is "✓" or "✕");
        // The line that names the keys: shown, all of its text, inside the window.
        var hint=Assert.Single(Tree(window).OfType<TextBlock>(),t=>System.Windows.Automation.AutomationProperties.GetAutomationId(t)=="EditorKeysHint");
        Assert.True(hint.IsVisible&&hint.ActualWidth>40&&hint.ActualHeight>8,$"The line is {hint.ActualWidth:0}x{hint.ActualHeight:0}.");
        Assert.Equal(Strings.EditorKeysHint,hint.Text);
        var box=Box(hint);
        Assert.True(box.Left>=inside.Left-0.5&&box.Top>=inside.Top-0.5&&box.Right<=inside.Right+0.5&&box.Bottom<=inside.Bottom+0.5,
            $"The line lies at {box}; the window's content is {inside}.");
        // Not cut off by the row it is in: every ancestor up to the window gives it its place whole.
        for(var parent=System.Windows.Media.VisualTreeHelper.GetParent(hint) as FrameworkElement;parent is not null&&!ReferenceEquals(parent,content);parent=System.Windows.Media.VisualTreeHelper.GetParent(parent) as FrameworkElement)
        {
            var within=hint.TransformToAncestor(parent).TransformBounds(new Rect(0,0,hint.ActualWidth,hint.ActualHeight));
            if(parent.ClipToBounds||parent is ScrollViewer or ScrollContentPresenter)
                Assert.True(within.Left>=-0.5&&within.Right<=parent.ActualWidth+0.5&&within.Bottom<=parent.ActualHeight+0.5,$"{parent.GetType().Name} cuts the line: {within} in {parent.ActualWidth:0}x{parent.ActualHeight:0}.");
        }
        // The text is not squeezed: it has the width it asks for on one line, or it wraps (then it is taller than one line).
        hint.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));double oneLine=hint.DesiredSize.Width-hint.Margin.Left-hint.Margin.Right;hint.InvalidateMeasure();window.UpdateLayout();
        Assert.True(hint.ActualWidth>=oneLine-1||hint.ActualHeight>hint.FontSize*2,$"The line is {hint.ActualWidth:0} px wide and needs {oneLine:0}.");
        // Not on top of a button that is shown.
        foreach(var button in Tree(window).OfType<Button>().Where(b=>b.IsVisible&&b.ActualWidth>0))
        {var other=Box(button);other.Intersect(box);Assert.True(other.IsEmpty||other.Width<1||other.Height<1,$"The line overlaps the button '{button.Content}'.");}
    });

    private static DependencyObject? VisualTreeHelperParent(DependencyObject element)=>System.Windows.Media.VisualTreeHelper.GetParent(element);
}
