using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views.Settings;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>
/// The application settings from the real main window (Cadoryx.wpf: ApplicationSettingsWindow, ApplicationSettingsView, RadialMenuSettingsView,
/// ShortcutsSettingsView; WPF tests: ShortcutWindowTests, StartPageXamlTests, ViewerReferenceXamlTests, ShellXamlTests, NotificationSettingsTests).
/// </summary>
[Collection(DialogsCollection.Name)]
public sealed class ApplicationSettingsDialogTests
{
    private static string SettingsFile=>Path.Combine(Environment.GetEnvironmentVariable("CADORYX_USER_DATA")!,"application-settings.json");
    private static (ApplicationSettingsViewModel Settings,ApplicationSettingsWindow Dialog) Opened(Window window)
    {
        Ui.Settle(window);
        var host=DialogHosts.Root!;
        Assert.True(host.IsOpen);
        var settings=Assert.IsType<ApplicationSettingsViewModel>(host.CurrentContent);
        var dialog=Ui.All<ApplicationSettingsWindow>(window).Single();
        Assert.Same(settings,dialog.DataContext);
        return (settings,dialog);
    }

    [AvaloniaFact]
    public async Task TheSettingsOpenInTheDialogHostOnTheRequestedPage()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Ui.Enlarge(window);
                // The start page's button opens the Interaction page, where the navigation is chosen (2026-12-06).
                main.OpenApplicationSettingsCommand.Execute("Interaction");
                var (settings,dialog)=Opened(window);
                Assert.IsType<InteractionApplicationSettingsViewModel>(settings.SelectedSection);
                var combo=Ui.ById<ComboBox>(dialog,"NavigationStyleCombo");
                Assert.True(combo.IsEffectivelyVisible);
                Assert.Equal(settings.Interaction.NavigationStyleOptions.Count,combo.ItemCount);
                Assert.Same(settings.Interaction.SelectedNavigationStyle,combo.SelectedItem);
                Assert.Equal(settings.Interaction.SelectedNavigationStyle!.Hint,Ui.ById<TextBlock>(dialog,"NavigationStyleHint").Text);
                Assert.Contains(Ui.Logical<TextBlock>(dialog),t=>t.Text==Strings.NavigationCommonHint);
                // Choosing another style shows its sentence.
                combo.SelectedItem=settings.Interaction.NavigationStyleOptions[1];Ui.Settle(window);
                Assert.Same(settings.Interaction.NavigationStyleOptions[1],settings.Interaction.SelectedNavigationStyle);
                Assert.Equal(settings.Interaction.NavigationStyleOptions[1].Hint,Ui.ById<TextBlock>(dialog,"NavigationStyleHint").Text);

                // Every page shows its own view in the same dialog; the list on the left chooses it.
                var sections=Ui.Named<ListBox>(dialog.SettingsView,"SectionList");
                Assert.Equal(5,sections.ItemCount);
                sections.SelectedItem=settings.General;Ui.Settle(window);
                Assert.Same(settings.General,settings.SelectedSection);
                var show=Ui.ById<CheckBox>(dialog,"ShowStartPage");
                Assert.Equal(Strings.ShowStartPage,show.Content);Assert.Equal(Strings.ShowStartPageHint,ToolTip.GetTip(show));
                // The frame-rate counter and anti-aliasing are not offered (the viewer cannot switch them), nor a selection mode.
                settings.SelectedSection=settings.Viewport;Ui.Settle(window);
                Assert.Equal(new[]{"DefaultProjection","ShowAxes","ShowViewCube","ViewCubeRotationStep"},
                    Ui.Logical<Control>(dialog).Select(Avalonia.Automation.AutomationProperties.GetAutomationId)
                        .Where(id=>id is "DefaultProjection" or "ShowAxes" or "ShowViewCube" or "ViewCubeRotationStep" or "ShowFramesPerSecond" or "Antialiasing").ToArray());
                settings.SelectedSection=settings.RadialMenu;Ui.Settle(window);Assert.Single(Ui.All<RadialMenuSettingsView>(dialog));
                settings.SelectedSection=settings.Shortcuts;Ui.Settle(window);Assert.Single(Ui.All<ShortcutsSettingsView>(dialog));

                // Cancel closes without saving anything.
                Ui.Click(dialog.CancelButton);
                Assert.False(DialogHosts.Root!.IsOpen);
                Assert.False(File.Exists(SettingsFile));
                // Esc is Cancel's key, in a shortcut's box too: the box takes no Esc for the row's keys.
                main.OpenApplicationSettingsCommand.Execute("Shortcuts");
                (settings,dialog)=Opened(window);
                var box=Ui.All<TextBox>(dialog).First(b=>b.DataContext is ShortcutRowViewModel);var row=(ShortcutRowViewModel)box.DataContext!;var keys=row.Keys;
                Ui.Key(box,Key.Escape);
                Assert.False(DialogHosts.Root!.IsOpen);Assert.Equal(keys,row.Keys);
                Assert.False(File.Exists(SettingsFile));
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task ValuesAreEditedAppliedAndSavedOnlyWhenValid()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Ui.Enlarge(window);
                Assert.True(main.ShowStartPage);
                main.OpenApplicationSettingsCommand.Execute(null);
                var (settings,dialog)=Opened(window);
                Assert.IsType<GeneralApplicationSettingsViewModel>(settings.SelectedSection);
                // The user's clicks reach the page: the start page is turned off.
                Ui.Click(Ui.ById<CheckBox>(dialog,"ShowStartPage"));
                Assert.False(settings.General.ShowStartPage);
                // A colour picked is the ARGB the settings keep.
                Ui.ById<ColorPicker>(dialog,"PrimaryColor").Color=Color.FromUInt32(0xFF336699);Ui.Settle(window);
                Assert.Equal(0xFF336699u,settings.General.PrimaryColor);
                // The MCP port: a whole number field.
                Ui.ById<NumericUpDown>(dialog,"McpHttpPort").Value=40123;Ui.Settle(window);
                Assert.Equal(40123,settings.General.McpHttpPort);
                // The access token is hidden in the box but copied whole.
                var shown=Ui.ById<TextBox>(dialog,"McpHttpRegisterCommand").Text!;
                Assert.DoesNotContain(settings.General.McpHttpToken,shown);
                Assert.Equal(settings.General.McpHttpRegisterCommand,ApplicationSettingsView.CopiedText(Ui.ById<Button>(dialog,"CopyMcpHttpRegisterCommand")));

                settings.SelectedSection=settings.Interaction;Ui.Settle(window);
                Ui.ById<NumericUpDown>(dialog,"OrbitSensitivity").Value=2.5m;Ui.Settle(window);
                Assert.Equal(2.5,settings.Interaction.OrbitSensitivity);

                // Apply saves and applies, and the dialog stays.
                Ui.Click(dialog.ApplyButton);
                Assert.True(File.Exists(SettingsFile));
                var saved=services.GetRequiredService<IApplicationSettingsStore>().Load();
                Assert.False(saved.General.ShowStartPage);Assert.Equal(2.5,saved.Interaction.OrbitSensitivity);Assert.Equal(40123,saved.General.McpHttpPort);
                Assert.Equal(0xFF336699u,saved.General.PrimaryColor);
                Assert.False(main.ApplicationSettings.General.ShowStartPage);
                Assert.True(DialogHosts.Root!.IsOpen);

                // A value out of range: OK says so, shows the page it is on and keeps the dialog open; nothing is saved.
                settings.SelectedSection=settings.General;
                settings.Interaction.OrbitSensitivity=9;Ui.Settle(window);
                Ui.Click(dialog.OkButton);
                Assert.True(DialogHosts.Root!.IsOpen);
                Assert.Same(settings.Interaction,settings.SelectedSection);
                Assert.Equal(Strings.InvalidApplicationSettings,dialog.ValidationText.Text);Assert.True(dialog.ValidationText.IsEffectivelyVisible);
                Assert.Equal(2.5,services.GetRequiredService<IApplicationSettingsStore>().Load().Interaction.OrbitSensitivity);

                // Reset puts the defaults in every page, not in the file.
                Ui.Click(dialog.ResetButton);
                Assert.True(settings.General.ShowStartPage);Assert.Equal(new CadoryxInteractionSettings().OrbitSensitivity,settings.Interaction.OrbitSensitivity);
                Assert.Null(settings.ValidationError);Assert.False(dialog.ValidationText.IsVisible);
                Assert.False(services.GetRequiredService<IApplicationSettingsStore>().Load().General.ShowStartPage);

                // OK with valid values saves and closes.
                settings.Interaction.OrbitSensitivity=1.5;
                Ui.Click(dialog.OkButton);
                Assert.False(DialogHosts.Root!.IsOpen);
                saved=services.GetRequiredService<IApplicationSettingsStore>().Load();
                Assert.True(saved.General.ShowStartPage);Assert.Equal(1.5,saved.Interaction.OrbitSensitivity);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>The keys of the main window's shortcuts (WPF: ShortcutWindowTests, 2026-12-05).</summary>
    [AvaloniaFact]
    public async Task TheShortcutEditorRecordsAndValidatesKeysAndTheWindowBindsThem()
    {
        using var data=new TestUserData();
        // Saved choices from an earlier run, as the WPF test starts: the zoom window moved, printing without keys, F6 for the maximized view.
        var earlier=CadoryxApplicationSettings.CreateDefault();
        earlier.Shortcuts["ZoomWindow"]="Ctrl+Shift+W";earlier.Shortcuts["PrintView"]="";earlier.Shortcuts["MaximizeView"]="F6";
        new Cadoryx.Ava.Services.Application.JsonApplicationSettingsStore().Save(earlier);
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Ui.Enlarge(window);
                Assert.Contains(window.KeyBindings,b=>b.Gesture?.Key==Key.W&&b.Gesture.KeyModifiers==(KeyModifiers.Control|KeyModifiers.Shift)&&ReferenceEquals(b.Command,main.ZoomWindowCommand));
                Assert.DoesNotContain(window.KeyBindings,b=>ReferenceEquals(b.Command,main.PrintViewCommand));
                main.OpenApplicationSettingsCommand.Execute("Shortcuts");
                var (settings,dialog)=Opened(window);
                Assert.Same(settings.Shortcuts,settings.SelectedSection);
                var page=Ui.All<ShortcutsSettingsView>(dialog).Single();
                var boxes=Ui.All<TextBox>(page).Where(b=>b.DataContext is ShortcutRowViewModel).ToArray();
                Assert.Equal(WindowShortcuts.All.Count,boxes.Length);
                ShortcutRowViewModel Row(string id)=>settings.Shortcuts.Rows.Single(r=>r.Shortcut.Id==id);
                TextBox Box(string id)=>boxes.Single(b=>ReferenceEquals(b.DataContext,Row(id)));
                Assert.Equal("Ctrl+Shift+W",Box("ZoomWindow").Text);Assert.Equal("",Box("PrintView").Text);Assert.Equal("Ctrl+N",Box("New").Text);

                // Keys pressed in a row's box become its keys; a letter alone, Tab and a modifier key alone are left to the box and the dialog.
                Assert.True(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.P,KeyModifiers.Control|KeyModifiers.Alt|KeyModifiers.Shift));
                Ui.Settle(window);Assert.Equal("Ctrl+Alt+Shift+P",Box("PrintView").Text);
                Assert.NotNull(Row("PrintView").Error);
                Assert.True(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.F8,KeyModifiers.Shift));
                Ui.Settle(window);Assert.Equal("Shift+F8",Box("PrintView").Text);Assert.Null(Row("PrintView").Error);
                Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.K,KeyModifiers.None));Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.K,KeyModifiers.Shift));
                Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.Tab,KeyModifiers.None));Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.LeftCtrl,KeyModifiers.Control));
                Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.NumPad5,KeyModifiers.Control));Assert.Equal("Shift+F8",Row("PrintView").Keys);

                // The same through the keyboard, in the box: the press is the row's keys and is not typed.
                Ui.Key(Box("PrintView"),Key.F9,RawInputModifiers.Control);
                Assert.Equal("Ctrl+F9",Row("PrintView").Keys);Assert.Equal("Ctrl+F9",Box("PrintView").Text);
                Ui.Key(Box("PrintView"),Key.F8,RawInputModifiers.Shift);
                Assert.Equal("Shift+F8",Row("PrintView").Keys);
                // Ctrl+7 in the New row is the axonometric view's: both rows show the fault, and OK does not close the dialog.
                Ui.Key(Box("New"),Key.D7,RawInputModifiers.Control);
                Assert.Equal("Ctrl+7",Row("New").Keys);
                Ui.Settle(window);
                Assert.Equal(Strings.ShortcutDuplicate,Row("New").Error);Assert.Equal(Strings.ShortcutDuplicate,Row("ViewAxonometric").Error);
                Assert.Contains(Ui.All<TextBlock>(page),t=>t.IsEffectivelyVisible&&t.Text==Strings.ShortcutDuplicate);
                Ui.Click(dialog.OkButton);
                Assert.True(DialogHosts.Root!.IsOpen);Assert.Same(settings.Shortcuts,settings.SelectedSection);
                Assert.Contains(window.KeyBindings,b=>b.Gesture?.Key==Key.N&&b.Gesture.KeyModifiers==KeyModifiers.Control&&ReferenceEquals(b.Command,main.NewCommand));
                // Delete takes a row's keys away; the zoom window's row goes back to its default with its button.
                Ui.Key(Box("New"),Key.Delete);
                Assert.Equal("",Row("New").Keys);
                var reset=Ui.All<Button>(page).Single(b=>ReferenceEquals(b.DataContext,Row("ZoomWindow"))&&ReferenceEquals(b.Command,Row("ZoomWindow").ResetCommand));
                Assert.True(reset.IsEffectivelyEnabled);Ui.Click(reset);
                Assert.Equal("Ctrl+B",Row("ZoomWindow").Keys);Assert.False(reset.IsEffectivelyEnabled);
                Ui.Click(dialog.OkButton);
                Assert.False(DialogHosts.Root!.IsOpen);

                // Applied while the program runs: the window binds anew; saved for the next start.
                Assert.DoesNotContain(window.KeyBindings,b=>ReferenceEquals(b.Command,main.NewCommand));
                Assert.Contains(window.KeyBindings,b=>b.Gesture?.Key==Key.F8&&b.Gesture.KeyModifiers==KeyModifiers.Shift&&ReferenceEquals(b.Command,main.PrintViewCommand));
                Assert.Contains(window.KeyBindings,b=>b.Gesture?.Key==Key.B&&b.Gesture.KeyModifiers==KeyModifiers.Control&&ReferenceEquals(b.Command,main.ZoomWindowCommand));
                Assert.DoesNotContain(window.KeyBindings,b=>b.Gesture?.Key==Key.W&&b.Gesture.KeyModifiers==(KeyModifiers.Control|KeyModifiers.Shift));
                Assert.Equal(new Dictionary<string,string>{["PrintView"]="Shift+F8",["MaximizeView"]="F6",["New"]=""},main.ApplicationSettings.Shortcuts);
                Assert.Equal(new Dictionary<string,string>{["PrintView"]="Shift+F8",["MaximizeView"]="F6",["New"]=""},services.GetRequiredService<IApplicationSettingsStore>().Load().Shortcuts);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>The radial menu page: the slots around the centre, filled and emptied by dragging (WPF: GongSolutions' drag and drop).</summary>
    [AvaloniaFact]
    public async Task RadialSlotsAreFilledAndEmptiedByDraggingAndSaved()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Ui.Enlarge(window);
                main.OpenApplicationSettingsCommand.Execute("RadialMenu");
                var (settings,dialog)=Opened(window);
                var radial=settings.RadialMenu;
                Assert.Same(radial,settings.SelectedSection);
                radial.IsEnabled=true;Ui.Settle(window);
                var view=Ui.All<RadialMenuSettingsView>(dialog).Single();
                var badges=Ui.All<Border>(view).Where(b=>b.Classes.Contains("RadialSlot")).ToArray();
                Assert.Equal(8,badges.Length);
                // Each badge sits at the middle of its sector: the first at the top, the third at the right.
                foreach(var badge in badges)
                {
                    var slot=(RadialSlotViewModel)badge.DataContext!;
                    var (x,y)=RadialSlotPositionConverter.Position(slot.Index);
                    var place=badge.TranslatePoint(default,view.RadialCanvas)!.Value;
                    // Layout rounds the margin to whole pixels.
                    Assert.InRange(place.X-x,-1,1);Assert.InRange(place.Y-y,-1,1);
                }
                Assert.Equal(147,RadialSlotPositionConverter.Position(0).X,3);Assert.Equal(46,RadialSlotPositionConverter.Position(0).Y,3);Assert.Equal(248,RadialSlotPositionConverter.Position(2).X,3);
                Assert.Equal(radial.ActionOptions.Count,Ui.Named<ListBox>(view,"ActionPalette").ItemCount);

                Point Center(Control control)=>control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),window)!.Value;
                void Drag(Point at,RadialMenuSettingsView.RadialDrag drag,DragDropEffects effects)
                {
                    var transfer=new DataTransfer();transfer.Add(DataTransferItem.Create(RadialMenuSettingsView.DragFormat,drag));
                    window.DragDrop(at,RawDragEventType.DragEnter,transfer,effects,RawInputModifiers.None);
                    window.DragDrop(at,RawDragEventType.DragOver,transfer,effects,RawInputModifiers.None);
                    window.DragDrop(at,RawDragEventType.Drop,transfer,effects,RawInputModifiers.None);
                    Ui.Settle(window);
                }
                var page=radial.SelectedPage;var third=page.Slots[2];var fit=radial.ActionOptions.Single(o=>o.Action==CadoryxRadialAction.Fit);
                Border Badge(RadialSlotViewModel slot)=>badges.Single(b=>ReferenceEquals(b.DataContext,slot));
                // An action of the palette dropped on a slot puts it there.
                Drag(Center(Badge(third)),new(null,fit),DragDropEffects.Copy);
                Assert.Same(fit,third.SelectedAction);
                // A slot dropped on another copies its action; dropped on the centre it is emptied.
                var fifth=page.Slots[4];
                Drag(Center(Badge(fifth)),new(third,third.SelectedAction),DragDropEffects.Copy|DragDropEffects.Move);
                Assert.Same(fit,fifth.SelectedAction);Assert.Same(fit,third.SelectedAction);
                Drag(Center(view.DeleteTarget),new(third,third.SelectedAction),DragDropEffects.Copy|DragDropEffects.Move);
                Assert.Equal(CadoryxRadialAction.None,third.SelectedAction.Action);Assert.Same(fit,fifth.SelectedAction);
                // A palette action dropped on the centre does nothing; nothing is outlined after a drop.
                Assert.Equal(DragDropEffects.None,RadialMenuSettingsView.Effects(new(null,fit),null,true));
                Assert.True(RadialMenuSettingsView.InDeleteCircle(new Point(174,174+45)));Assert.False(RadialMenuSettingsView.InDeleteCircle(new Point(174,174+47)));
                Assert.DoesNotContain(Ui.All<Border>(view),b=>b.Classes.Contains("DropHighlight"));

                Ui.Click(dialog.OkButton);
                Assert.False(DialogHosts.Root!.IsOpen);
                var saved=services.GetRequiredService<IApplicationSettingsStore>().Load().RadialMenu;
                Assert.True(saved.IsEnabled);
                Assert.Equal(CadoryxRadialAction.Fit,saved.Get(page.Page)[4]);Assert.Equal(CadoryxRadialAction.None,saved.Get(page.Page)[2]);
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
