using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views.Settings;
using Xunit;
using Ui=Cadoryx.Tests.Ava.Dialogs.Ui;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// The look that the published application's pictures (2026-12-08) showed wrong: the dark windows, dialogs and panels were Fluent's black
/// where the WPF interface draws its MaterialDesign background (#323232), its docking background (#252729) and panel cards (#1C1E21 edged
/// #141517); and a number box 90 px wide, as many are, had about 4 px left for its number beside Fluent's wide up and down buttons.
/// </summary>
public sealed class ThemeLookTests
{
    private static Color ColourOf(IBrush? brush)=>Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    [AvaloniaFact]
    public async Task InTheDarkThemeTheWindowsPanelsAndDialogsHaveTheWpfColours()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            var before=Application.Current!.RequestedThemeVariant;
            try
            {
                Application.Current.RequestedThemeVariant=ThemeVariant.Dark;Ui.Settle(window);
                Assert.Equal(Color.Parse("#252729"),ColourOf(window.Background));
                // The open side panels are cards with an edge.
                var cards=window.Dock.GetVisualDescendants().OfType<Border>().Where(b=>b.IsVisible&&b.BorderThickness==new Thickness(1)&&b.CornerRadius==new CornerRadius(4)).ToArray();
                Assert.NotEmpty(cards);
                Assert.All(cards,c=>{Assert.Equal(Color.Parse("#1C1E21"),ColourOf(c.Background));Assert.Equal(Color.Parse("#141517"),ColourOf(c.BorderBrush));});
                // Another window, and the settings window, stand on the MaterialDesign background.
                var settings=new ApplicationSettingsWindow();
                var other=new Window{Width=900,Height=700,Content=settings};other.Show();Ui.Settle(other);
                try
                {
                    Assert.Equal(Color.Parse("#323232"),ColourOf(other.Background));
                    Assert.Equal(Color.Parse("#323232"),ColourOf(settings.Background));
                }
                finally{other.Close();}
                // The light theme keeps its own: the docking theme's light grey (2026-12-08; it was white, LightThemeLookTests).
                Application.Current.RequestedThemeVariant=ThemeVariant.Light;Ui.Settle(window);
                Assert.Equal(Color.Parse("#F2F2F2"),ColourOf(window.Background));
            }
            finally{Application.Current.RequestedThemeVariant=before;window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public void ANumberBoxAsWideAsTheWpfOnesHasRoomForItsNumber()
    {
        var box=new NumericUpDown{Width=90,Value=0.125m,FormatString="0.###"};
        var window=new Window{Width=300,Height=120,Content=new StackPanel{Children={box}}};
        window.Show();Ui.Settle(window);
        try
        {
            var buttons=box.GetVisualDescendants().OfType<RepeatButton>().ToArray();
            Assert.Equal(2,buttons.Length);
            Assert.All(buttons,b=>Assert.Equal(22,b.Bounds.Width,0.5));
            var text=box.GetVisualDescendants().OfType<TextBox>().Single();
            double room=text.Bounds.Width-text.Padding.Left-text.Padding.Right-text.BorderThickness.Left-text.BorderThickness.Right;
            Assert.True(room>=30,$"the number has {room:0.#} px");
        }
        finally{window.Close();}
    }

    /// <summary>
    /// 2026-12-16: the heading of a section stands on its panel's ground in every state, as in the WPF interface. Fluent gives the states
    /// grounds of their own: in the dark theme every heading the pointer passed became a black band, and one that could not be used was a
    /// black block (the drawing window's frame zones).
    /// </summary>
    [AvaloniaFact]
    public void ASectionsHeaderStandsOnItsPanelInEveryState()
    {
        Expander open=new(){Header="Open",IsExpanded=true,Content=new TextBlock{Text="Inside"}},closed=new(){Header="Closed"},unusable=new(){Header="Not now",IsEnabled=false};
        var window=new Window{Width=300,Height=300,Content=new StackPanel{Children={open,closed,unusable}}};
        var before=Application.Current!.RequestedThemeVariant;
        window.Show();
        try
        {
            var found=new List<string>();
            foreach(var theme in new[]{ThemeVariant.Dark,ThemeVariant.Light})
            {
                Application.Current.RequestedThemeVariant=theme;Ui.Settle(window);
                void Check(Expander section,string state)
                {
                    Ui.Settle(window);
                    var header=section.GetVisualDescendants().OfType<ToggleButton>().Single(b=>b.Name=="ExpanderHeader");
                    var ground=header.GetVisualDescendants().OfType<Border>().Single(b=>b.Name=="ToggleButtonBackground");
                    if(ground.Background is not null&&ColourOf(ground.Background).A>0)found.Add($"{theme}, {state}: {ColourOf(ground.Background)}");
                }
                foreach(var section in new[]{open,closed,unusable})Check(section,(string)section.Header!);
                foreach(var section in new[]{open,closed})
                {
                    var at=section.TranslatePoint(new(60,12),window)!.Value;
                    window.MouseMove(at,RawInputModifiers.None);Check(section,section.Header+", pointer over");
                    window.MouseDown(at,MouseButton.Left,RawInputModifiers.None);Check(section,section.Header+", pressed");
                    window.MouseMove(new(280,290),RawInputModifiers.LeftMouseButton);window.MouseUp(new(280,290),MouseButton.Left,RawInputModifiers.None);
                }
            }
            Assert.True(found.Count==0,string.Join(Environment.NewLine,found));
        }
        finally{Application.Current.RequestedThemeVariant=before;window.Close();}
    }

    /// <summary>
    /// Windows and menus take the font of the interface's language, as WPF's composite font does: in Japanese the kana and kanji come from a
    /// Japanese font, not from the Chinese one Avalonia's fallback found (the published application's Japanese pictures, 2026-12-08).
    /// </summary>
    [AvaloniaFact]
    public void TheWindowsTakeTheFontOfTheInterfacesLanguage()
    {
        var culture=System.Globalization.CultureInfo.CurrentUICulture;
        var window=new Window{Width=300,Height=120,Content=new TextBlock{Text="ダークテーマを使用"}};
        window.Show();Ui.Settle(window);
        try
        {
            Cadoryx.Ava.Themes.UiFonts.Apply(new System.Globalization.CultureInfo("ja-JP"));Ui.Settle(window);
            Assert.Equal(["Segoe UI","Yu Gothic UI","Meiryo UI","Meiryo","MS UI Gothic"],window.FontFamily.FamilyNames.ToArray());
            Assert.Equal(window.FontFamily,((TextBlock)window.Content!).FontFamily);
            // The font manager's fallbacks decide the font of the characters Segoe UI lacks (shaped with Skia in ParityRenderingTests).
            Assert.Equal(["Yu Gothic UI","Meiryo UI","Meiryo","MS UI Gothic"],Cadoryx.Ava.Themes.UiFonts.Fallbacks.Select(f=>f.FontFamily.Name).ToArray());
            Cadoryx.Ava.Themes.UiFonts.Apply(new System.Globalization.CultureInfo("zh-CN"));Ui.Settle(window);
            Assert.Equal(["Segoe UI","Microsoft YaHei UI","Microsoft YaHei","SimSun"],window.FontFamily.FamilyNames.ToArray());
            Assert.Equal(["Microsoft YaHei UI","Microsoft YaHei","SimSun"],Cadoryx.Ava.Themes.UiFonts.Fallbacks.Select(f=>f.FontFamily.Name).ToArray());
            Cadoryx.Ava.Themes.UiFonts.Apply(new System.Globalization.CultureInfo("en-US"));Ui.Settle(window);
            Assert.Equal(FontFamily.Default,window.FontFamily);
            Assert.Empty(Cadoryx.Ava.Themes.UiFonts.Fallbacks);
        }
        finally{Cadoryx.Ava.Themes.UiFonts.Apply(culture);window.Close();}
    }
}
