using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;
using Xunit;
using Ui=Cadoryx.Tests.Ava.Dialogs.Ui;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>The looks of the WPF interface's buttons: Material Design's styles as its views give them.</summary>
public enum ButtonLook
{
    /// <summary>No look of the WPF interface's: Fluent's grey button.</summary>
    Plain,
    /// <summary>MaterialDesignRaisedButton, the implicit Button style: filled with the primary colour.</summary>
    Filled,
    /// <summary>MaterialDesignOutlinedButton (PanelSecondaryButton): the primary's edge and text.</summary>
    Outlined,
    /// <summary>MaterialDesignFlatButton: the primary's text.</summary>
    Flat,
    /// <summary>MaterialDesignFlatSecondaryButton: the secondary's text.</summary>
    FlatSecondary,
    /// <summary>MaterialDesignToolButton: a small icon button in the tool bar's text colour.</summary>
    Tool,
    /// <summary>A style of its own (the ribbon's, MahApps' window commands): not one of these.</summary>
    Other,
}

/// <summary>
/// The classes that give a button the look of its WPF counterpart (Cadoryx.Avalonia/Themes/Panels.axaml and the views' own styles), and
/// checks of a window's buttons against them.
/// </summary>
public static class ButtonLooks
{
    public static readonly IReadOnlyDictionary<string,ButtonLook> Classes=new Dictionary<string,ButtonLook>
    {
        ["Filled"]=ButtonLook.Filled,["EditorButton"]=ButtonLook.Filled,["RowButton"]=ButtonLook.Filled,["MainAction"]=ButtonLook.Filled,["accent"]=ButtonLook.Filled,
        ["PanelSecondary"]=ButtonLook.Outlined,["StartAction"]=ButtonLook.Outlined,
        ["Flat"]=ButtonLook.Flat,["SecondaryAction"]=ButtonLook.Flat,["TreeSearchAction"]=ButtonLook.Flat,
        ["FlatSecondary"]=ButtonLook.FlatSecondary,
        ["Tool"]=ButtonLook.Tool,
    };
    /// <summary>The look the classes give; Plain when none of them is a look's.</summary>
    public static ButtonLook Of(IEnumerable<string> classes)=>classes.Select(c=>Classes.TryGetValue(c,out var look)?look:ButtonLook.Plain).FirstOrDefault(l=>l!=ButtonLook.Plain);

    /// <summary>The colours of a theme the looks are drawn in, as the WPF interface resolves them (its look pictures' brushes).</summary>
    public sealed record Palette(Color Primary,Color OnPrimary,Color Secondary)
    {
        public static readonly Palette Light=new(Color.Parse("#3F51B5"),Colors.White,Color.Parse("#007AC1"));
        public static readonly Palette Dark=new(Color.Parse("#7F86F2"),Colors.Black,Color.Parse("#03A9F4"));
    }

    private static Color ColourOf(IBrush? brush)=>Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    public static ContentPresenter Presenter(Visual button)=>button.GetVisualDescendants().OfType<ContentPresenter>().First(p=>p.Name=="PART_ContentPresenter");
    private static string Describe(Button button)=>
        $"{button.Name??Avalonia.Automation.AutomationProperties.GetAutomationId(button)??button.Content?.ToString()} [{string.Join(' ',button.Classes)}]";

    /// <summary>The buttons a window's views declare (not those inside another control's template, nor derived buttons such as the ribbon's).</summary>
    public static Button[] Declared(Visual root)=>
        Ui.All<Button>(root).Where(b=>b.GetType()==typeof(Button)&&b.TemplatedParent is null).ToArray();

    /// <summary>Every button the views of <paramref name="root"/> declare has one of the WPF interface's looks.</summary>
    public static Button[] AssertNonePlain(Visual root,Func<Button,bool>? except=null)
    {
        var buttons=Declared(root).Where(b=>!(except?.Invoke(b)??false)).ToArray();
        Assert.NotEmpty(buttons);
        var plain=buttons.Where(b=>Of(b.Classes)==ButtonLook.Plain).ToArray();
        Assert.True(plain.Length==0,"Buttons without the look of their WPF counterpart: "+string.Join(", ",plain.Select(Describe)));
        return buttons;
    }

    /// <summary>
    /// In the light and the dark theme: every button the views of <paramref name="root"/> declare has a look of the WPF interface's, and each
    /// one shown is drawn so (by its class, through the view's own styles); at least <paramref name="least"/> of each look are shown.
    /// <paramref name="named"/> are the buttons a test knows the WPF look of, checked by name.
    /// </summary>
    public static void AssertWindowLooks(Visual root,IReadOnlyDictionary<ButtonLook,int> least,params (Button Button,ButtonLook Look)[] named)
    {
        var app=Application.Current!;var before=app.RequestedThemeVariant;
        var top=TopLevel.GetTopLevel(root)??throw new Xunit.Sdk.XunitException("The view is not in a window.");
        try
        {
            foreach(var (variant,palette) in new[]{(Avalonia.Styling.ThemeVariant.Light,Palette.Light),(Avalonia.Styling.ThemeVariant.Dark,Palette.Dark)})
            {
                app.RequestedThemeVariant=variant;Ui.Settle(top);
                var shown=AssertNonePlain(root).Where(b=>b.IsEffectivelyVisible).ToArray();
                foreach(var (button,look) in named){Assert.Equal(look,Of(button.Classes));AssertDrawn(button,look,palette);}
                foreach(var button in shown)
                    if(Of(button.Classes) is var look and (ButtonLook.Filled or ButtonLook.Outlined or ButtonLook.Flat or ButtonLook.FlatSecondary))AssertDrawn(button,look,palette);
                foreach(var (look,count) in least)
                    Assert.True(shown.Count(b=>Of(b.Classes)==look)>=count,$"Fewer than {count} {look} buttons shown: "+string.Join(", ",shown.Select(Describe)));
            }
        }
        finally{app.RequestedThemeVariant=before;Ui.Settle(top);}
    }

    /// <summary>The button is drawn as its look is in the WPF interface, in the colours of <paramref name="palette"/>.</summary>
    public static void AssertDrawn(Button button,ButtonLook look,Palette palette)
    {
        var presenter=Presenter(button);
        string who=Describe(button);
        switch(look)
        {
            case ButtonLook.Filled:
                // Still the primary while it cannot run, the whole button at 38 %.
                Assert.True(palette.Primary==ColourOf(presenter.Background),who+": "+presenter.Background);
                Assert.True(palette.OnPrimary==ColourOf(presenter.Foreground),who+": "+presenter.Foreground);
                // On Material Design's raised shadow (darkened on the pointer or the keyboard focus; the style's value, which a transition
                // reaches in 180 ms).
                var shadow=presenter.GetBaseValue(ContentPresenter.BoxShadowProperty).Value;
                Assert.True(shadow==Cadoryx.Ava.Themes.ButtonShadows.Raised||shadow==Cadoryx.Ava.Themes.ButtonShadows.Darkened,who+": shadow "+shadow);
                break;
            case ButtonLook.Outlined:
                Assert.True(ColourOf(presenter.Background).A==0||button.IsPointerOver,who+": "+presenter.Background);
                Assert.True(palette.Primary==ColourOf(presenter.BorderBrush),who+": "+presenter.BorderBrush);
                Assert.True(palette.Primary==ColourOf(presenter.Foreground),who+": "+presenter.Foreground);
                Assert.Equal(new Thickness(1),presenter.BorderThickness);
                break;
            case ButtonLook.Flat:
                Assert.True(palette.Primary==ColourOf(presenter.Foreground),who+": "+presenter.Foreground);
                break;
            case ButtonLook.FlatSecondary:
                Assert.True(palette.Secondary==ColourOf(presenter.Foreground),who+": "+presenter.Foreground);
                Assert.True(ColourOf(presenter.Background).A==0||button.IsPointerOver,who+": "+presenter.Background);
                break;
            default:throw new ArgumentOutOfRangeException(nameof(look),look,null);
        }
        if(look is ButtonLook.Filled or ButtonLook.Outlined or ButtonLook.Flat or ButtonLook.FlatSecondary)
            Assert.True(Math.Abs(button.Opacity-(button.IsEffectivelyEnabled?1:0.38))<1e-6,who+": opacity "+button.Opacity);
    }
}
