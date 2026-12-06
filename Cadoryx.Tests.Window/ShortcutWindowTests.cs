using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (FreeCAD's Customize, Keyboard; the last of the candidates left): the keys the user gives to the main window's
/// shortcuts are bound at start and when the settings are applied, work in the 3D view too, and show in the tooltips, the
/// File menu and the search of the commands.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheUsersShortcutsAreBoundPassedOnByTheViewAndShown()=>InMainWindow(settings=>
    {
        settings.General.CultureLcid=2052;
        // Saved before this start: another key for the zoom window, none for printing, F6 for the first shortcut of "maximize view".
        settings.Shortcuts["ZoomWindow"]="Ctrl+Shift+W";settings.Shortcuts["PrintView"]="";settings.Shortcuts["MaximizeView"]="F6";
    },async (window,main,_)=>
    {
        var host=await Ready(window);var document=main.ActiveDocument!;
        var pane=Tree(window).OfType<ViewportPane>().First();
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();
        // The bindings of the table; the dock adds the keys of its panels (Ctrl+` of the command line) beside them.
        KeyBinding[] Bindings()=>[..window.InputBindings.OfType<KeyBinding>().Where(WindowShortcutBindings.IsFromTable)];
        KeyBinding? Bound(Key key,ModifierKeys modifiers)=>Bindings().SingleOrDefault(b=>b.Key==key&&b.Modifiers==modifiers);
        ButtonBase Button(string id)=>Logical(ribbon).OfType<ButtonBase>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)==id);
        MenuItem FileItem(string id)=>Logical(window.LeftWindowCommands!).OfType<MenuItem>().Single(m=>System.Windows.Automation.AutomationProperties.GetAutomationId(m)==id);
        try
        {
            // At start: one binding for each shortcut that has keys, the user's in place of the defaults.
            Assert.True(WindowShortcuts.All.Count-1==Bindings().Length,string.Join(" ",Bindings().Select(b=>b.Modifiers+"+"+b.Key))+" | saved: "+string.Join(",",main.ApplicationSettings.Shortcuts.Select(p=>p.Key+"="+p.Value)));
            Assert.Same(main.ZoomWindowCommand,Bound(Key.W,ModifierKeys.Control|ModifierKeys.Shift)?.Command);Assert.Null(Bound(Key.B,ModifierKeys.Control));
            Assert.Null(Bound(Key.P,ModifierKeys.Control));Assert.DoesNotContain(Bindings(),b=>ReferenceEquals(b.Command,main.PrintViewCommand));
            Assert.Same(main.ToggleViewMaximizedCommand,Bound(Key.F6,ModifierKeys.None)?.Command);Assert.Null(Bound(Key.F11,ModifierKeys.None));
            // The second shortcut of that command and all the others are as they were.
            Assert.Same(main.ToggleViewMaximizedCommand,Bound(Key.Space,ModifierKeys.Control)?.Command);
            Assert.Same(main.NewCommand,Bound(Key.N,ModifierKeys.Control)?.Command);
            Assert.Equal("Front",Bound(Key.D1,ModifierKeys.Control)?.CommandParameter);Assert.Same(main.SetViewCommand,Bound(Key.D1,ModifierKeys.Control)?.Command);
            Assert.NotNull(Bound(Key.F3,ModifierKeys.None));Assert.NotNull(Bound(Key.Oem3,ModifierKeys.Control));
            // The keys that are text editing keys too stay out of text boxes' way.
            Assert.IsType<TextSafeKeyGesture>(Bound(Key.C,ModifierKeys.Control)!.Gesture);Assert.IsType<TextSafeKeyGesture>(Bound(Key.Z,ModifierKeys.Control)!.Gesture);

            // The 3D view passes the user's keys on (F6, virtual key 0x75), and a held function key acts once.
            Assert.True(OcctViewportHost.IsPassedToWindow(0x75,0));Assert.True(OcctViewportHost.ActsOnceWhileHeld(0x75,0));
            Assert.False(OcctViewportHost.IsPassedToWindow(0x76,0));Assert.False(OcctViewportHost.ActsOnceWhileHeld(0x5A,2));
            Assert.Contains((0x57,3),OcctViewportHost.WindowKeys);Assert.DoesNotContain((0x42,2),OcctViewportHost.WindowKeys);Assert.Contains((0x25,4),OcctViewportHost.WindowKeys);
            pane.Shortcut(new(0x75,0));await HiddenDesktop.Settle(200);Assert.True(main.IsViewMaximized);
            // F11 has no shortcut any more: pressed in the view it does nothing.
            pane.Shortcut(new(0x7A,0));await HiddenDesktop.Settle(100);Assert.True(main.IsViewMaximized);
            pane.Shortcut(new(0x75,0));await HiddenDesktop.Settle(200);Assert.False(main.IsViewMaximized);
            pane.Shortcut(new(0x57,3));await HiddenDesktop.Settle(80);Assert.True(document.IsZoomWindowPending);
            pane.Shortcut(new(0x57,3));await HiddenDesktop.Settle(80);Assert.False(document.IsZoomWindowPending);
            pane.Shortcut(new(0x42,2));await HiddenDesktop.Settle(80);Assert.False(document.IsZoomWindowPending);

            // Shown: the ribbon's tooltips, the File menu, and the search of the commands.
            Assert.Equal("Ctrl+Shift+W",ShortcutHint.GetGesture(Button("ZoomWindowButton")));
            Assert.Null(ShortcutHint.GetGesture(Button("PrintViewButton")));Assert.Equal("",FileItem("FilePrintView").InputGestureText);
            Assert.Equal("F6",ShortcutHint.GetGesture(Logical(window.MainStatusBar).OfType<ButtonBase>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="StatusMaximizeView")));Assert.Equal("F3",ShortcutHint.GetGesture(Button("SearchCommandsButton")));
            // A button whose keys are the 3D view's own keeps its hint.
            Assert.Equal("Shift+F",ShortcutHint.GetGesture(Button("WalkViewToggle")));Assert.Equal("L",ShortcutHint.GetGesture(Button("LassoSelectToggle")));
            var commands=CommandPalette.Collect(window.SearchRoots,window.KeysOf);
            Assert.Equal("Ctrl+Shift+W",commands.Single(c=>ReferenceEquals(c.Command,main.ZoomWindowCommand)).Gesture);
            Assert.Null(commands.Single(c=>ReferenceEquals(c.Command,main.PrintViewCommand)).Gesture);

            // The settings: the real dialog, its page of the shortcuts and the rows it draws.
            main.OpenApplicationSettingsCommand.Execute(null);
            MaterialDesignThemes.Wpf.DialogSession? Session()=>MaterialDesignThemes.Wpf.DialogHost.GetDialogSession(Cadoryx.ViewModels.Services.Platform.ViewServiceIdentifiers.RootDialogHost);
            await Until(()=>Session()?.Content is ApplicationSettingsWindow);await HiddenDesktop.Settle(300);
            var dialog=Assert.IsType<ApplicationSettingsWindow>(Session()!.Content);
            var settings=Assert.IsType<ApplicationSettingsViewModel>(dialog.DataContext);
            settings.SelectedSection=settings.Shortcuts;await HiddenDesktop.Settle(300);
            var page=Tree(dialog).OfType<ShortcutsSettingsView>().Single();
            var boxes=Tree(page).OfType<TextBox>().Where(b=>b.DataContext is ShortcutRowViewModel).ToArray();
            Assert.Equal(WindowShortcuts.All.Count,boxes.Length);
            ShortcutRowViewModel Row(string id)=>settings.Shortcuts.Rows.Single(r=>r.Shortcut.Id==id);
            TextBox Box(string id)=>boxes.Single(b=>ReferenceEquals(b.DataContext,Row(id)));
            Assert.Equal("Ctrl+Shift+W",Box("ZoomWindow").Text);Assert.Equal("",Box("PrintView").Text);Assert.Equal("Ctrl+N",Box("New").Text);
            // Keys pressed in a row's box become its keys; a letter alone, Tab and a modifier key alone are left to the box and the dialog.
            Assert.True(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.P,ModifierKeys.Control|ModifierKeys.Alt|ModifierKeys.Shift));Assert.Equal("Ctrl+Alt+Shift+P",Box("PrintView").Text);
            Assert.NotNull(Row("PrintView").Error);
            Assert.True(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.F8,ModifierKeys.Shift));Assert.Equal("Shift+F8",Box("PrintView").Text);Assert.Null(Row("PrintView").Error);
            Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.K,ModifierKeys.None));Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.K,ModifierKeys.Shift));
            Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.Tab,ModifierKeys.None));Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.LeftCtrl,ModifierKeys.Control));
            Assert.False(ShortcutsSettingsView.TakeKeys(Row("PrintView"),Key.NumPad5,ModifierKeys.Control));Assert.Equal("Shift+F8",Row("PrintView").Keys);
            Assert.True(ShortcutsSettingsView.TakeKeys(Row("New"),Key.D7,ModifierKeys.Control));Assert.Equal("Ctrl+7",Row("New").Keys);
            // That is the axonometric view's: both rows show the fault in the dialog, and OK does not close it.
            await HiddenDesktop.Settle(100);
            Assert.Equal(Strings.ShortcutDuplicate,Row("New").Error);Assert.Equal(Strings.ShortcutDuplicate,Row("ViewAxonometric").Error);
            Assert.Contains(Tree(page).OfType<TextBlock>(),t=>t.IsVisible&&t.Text==Strings.ShortcutDuplicate);
            Assert.False(settings.TryApply());Assert.NotNull(Bound(Key.N,ModifierKeys.Control));
            // Delete takes a row's keys away; the zoom window goes back to its default with its button.
            Assert.True(ShortcutsSettingsView.TakeKeys(Row("New"),Key.Delete,ModifierKeys.None));Assert.Equal("",Row("New").Keys);
            Row("ZoomWindow").ResetCommand.Execute(null);
            Assert.True(settings.TryApply());await HiddenDesktop.Settle(200);
            Session()!.Close(bool.TrueString);await Until(()=>Session() is null);await HiddenDesktop.Settle(200);

            // Applied while the program runs: the window binds anew, the view passes the new keys on, the tooltips follow.
            Assert.Null(Bound(Key.N,ModifierKeys.Control));Assert.DoesNotContain(Bindings(),b=>ReferenceEquals(b.Command,main.NewCommand));
            Assert.Same(main.ZoomWindowCommand,Bound(Key.B,ModifierKeys.Control)?.Command);Assert.Null(Bound(Key.W,ModifierKeys.Control|ModifierKeys.Shift));
            Assert.Same(main.PrintViewCommand,Bound(Key.F8,ModifierKeys.Shift)?.Command);
            Assert.True(OcctViewportHost.IsPassedToWindow(0x77,1));Assert.DoesNotContain((0x57,3),OcctViewportHost.WindowKeys);Assert.DoesNotContain((0x4E,2),OcctViewportHost.WindowKeys);
            Assert.Equal("Ctrl+B",ShortcutHint.GetGesture(Button("ZoomWindowButton")));Assert.Equal("Shift+F8",ShortcutHint.GetGesture(Button("PrintViewButton")));
            Assert.Equal("Shift+F8",FileItem("FilePrintView").InputGestureText);
            int documents=main.Documents.Count;pane.Shortcut(new(0x4E,2));await HiddenDesktop.Settle(200);Assert.Equal(documents,main.Documents.Count);
            pane.Shortcut(new(0x42,2));await HiddenDesktop.Settle(80);Assert.True(document.IsZoomWindowPending);
            pane.Shortcut(new(27,0));await HiddenDesktop.Settle(80);Assert.False(document.IsZoomWindowPending);
            // Saved: the next start has them.
            Assert.Equal(new Dictionary<string,string>{["PrintView"]="Shift+F8",["MaximizeView"]="F6",["New"]=""},main.ApplicationSettings.Shortcuts);
        }
        finally{OcctViewportHost.WindowKeys=[];}
    });
}
