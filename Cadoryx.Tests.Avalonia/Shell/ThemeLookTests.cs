using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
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
                // The light theme keeps its own.
                Application.Current.RequestedThemeVariant=ThemeVariant.Light;Ui.Settle(window);
                Assert.Equal(Colors.White,ColourOf(window.Background));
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
}
