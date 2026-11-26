using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.IO;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Services.Dialogs;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Dialogs;
using MaterialDesignThemes.Wpf;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Editors that keep their changes until Save ask before their window closes (2026-11-27): the Close button, Esc and the title bar all ask,
/// an unchanged editor closes without a word, and the static study asks before another body takes its fixtures and loads.
/// </summary>
public sealed partial class EditorWindowTests
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")] private static extern nint Send(nint window,uint message,nint w,nint l);
    /// <summary>Esc as the keyboard gives it: a key-down through the input manager to the focused element, where the cancel button takes it.</summary>
    private static void Escape(Window window)
    {
        window.Activate();
        var focus=Tree(window).OfType<Control>().First(c=>c.Focusable&&c.IsVisible&&c.IsEnabled&&c is TextBox or Button);
        Assert.True(focus.Focus(),"Nothing in the window takes the keyboard focus.");
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent});
    }
    private static void CloseFromTitleBar(Window window)=>Send(new WindowInteropHelper(window).Handle,0x0010,0,0);
    private sealed class Settings:IApplicationSettingsStore
    {
        public CadoryxApplicationSettings Load()=>new();
        public void Save(CadoryxApplicationSettings settings){}
    }

    [Fact]
    public Task MachiningAsksBeforeItsChangesAreLostByCloseEscOrTheTitleBar()
    {
        var dialogs=new TestDialogService();
        return Show(async ()=>{var d=await Document((Block,"Block"));return(new CamEditorWindow(new(d,Kernel,dialogs:dialogs)),d);},async (window,document)=>
        {
            var editor=((CamEditorWindow)window).Editor;await HiddenDesktop.Settle(50);
            Assert.False(editor.HasUnsavedChanges);
            await Press(Find<Button>(window,"AddSetupButton"));await Until(()=>editor.Geometries.Count>0,()=>editor.Status);
            Assert.True(editor.HasUnsavedChanges);
            await Press(Find<Button>(window,"CloseButton"));await HiddenDesktop.Settle();
            var asked=Assert.Single(dialogs.Questions);Assert.True(window.IsLoaded);
            Assert.StartsWith("Editor.",asked.Host);Assert.Equal(editor.DialogIdentifier,asked.Host);
            Escape(window);await HiddenDesktop.Settle();Assert.Equal(2,dialogs.Questions.Count);Assert.True(window.IsLoaded);
            dialogs.SaveReply=_=>Task.FromResult(SaveDecision.Discard);
            CloseFromTitleBar(window);await Until(()=>!window.IsLoaded);
            Assert.Equal(3,dialogs.Questions.Count);Assert.True(document.Session.Snapshot.Cam.IsEmpty);
        });
    }

    [Fact]
    public Task AnUnchangedMechanismClosesWithoutAQuestionAndAChangedOneIsSavedOnSave()
    {
        var dialogs=new TestDialogService();
        async Task<(Window,CadDocumentViewModel)> Open(CadDocumentViewModel? reuse=null)
        {
            var d=reuse??await Document((Block,"Block"),(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));
            return(new MechanismEditorWindow(new(d,Kernel,dialogs)),d);
        }
        return Show(()=>Open(),async (window,document)=>
        {
            Escape(window);await Until(()=>!window.IsLoaded);Assert.Empty(dialogs.Questions);
            var again=(MechanismEditorWindow)(await Open(document)).Item1;again.ShowActivated=false;again.Show();await HiddenDesktop.Settle(50);
            try
            {
                await Press(Find<Button>(again,"AddJointButton"));Assert.True(again.Editor.HasUnsavedChanges);
                dialogs.SaveReply=_=>Task.FromResult(SaveDecision.Save);
                await Press(Find<Button>(again,"CloseButton"));await Until(()=>!again.IsLoaded);
                Assert.Single(dialogs.Questions);Assert.Single(document.Session.Snapshot.Mechanisms.Joints);
            }
            finally{if(again.IsLoaded){dialogs.SaveReply=_=>Task.FromResult(SaveDecision.Discard);again.Close();}}
        });
    }

    [Fact]
    public Task TheConfigurationTableAsksAndCancelKeepsTheWindowOpen()
    {
        var dialogs=new TestDialogService();
        return Show(async ()=>
        {
            var d=await Document((Block,"Block"));var width=new CadParameter(Guid.NewGuid(),"width",ParameterDimension.Length,"30 mm");
            await d.Session.ExecuteAsync(new SetParametersCommand(new([width],[])));
            return(new ConfigurationEditorWindow(new(d,Kernel,new CadDocumentStorage(),dialogs:dialogs)),d);
        },async (window,document)=>
        {
            var editor=((ConfigurationEditorWindow)window).Editor;
            await Press(Find<Button>(window,"AddConfigurationButton"));Assert.True(editor.HasUnsavedChanges);
            await Press(Find<Button>(window,"CloseConfigurationsButton"));await HiddenDesktop.Settle();
            Assert.Single(dialogs.Questions);Assert.True(window.IsLoaded);
            // Once saved, nothing is lost and nothing is asked.
            await Press(Find<Button>(window,"SaveConfigurationsButton"));await Until(()=>!editor.IsWorking);
            Assert.Single(document.Session.Snapshot.Configurations.Configurations);Assert.False(editor.HasUnsavedChanges);
            await Press(Find<Button>(window,"CloseConfigurationsButton"));await Until(()=>!window.IsLoaded);Assert.Single(dialogs.Questions);
        });
    }

    private static async Task<CadDocumentViewModel> StudyDocument()
    {
        var d=await Document();var steel=new CadMaterial(MaterialId.New(),"Steel",7.85e-6){Engineering=new(){YoungsModulusMPa=210000,PoissonRatio=.3,YieldStrengthMPa=355}};
        await d.Session.ExecuteAsync(ResourceCommands.AddMaterial(steel));
        await d.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,20,10,RigidTransform3d.Identity),"Arm",material:steel.Id));
        await d.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(30,30,30,RigidTransform3d.Translate(100,0,0)),"Block",material:steel.Id));
        return d;
    }

    /// <summary>Before 2026-11-27 another body in the picker took the fixtures and loads away without a word.</summary>
    [Fact]
    public Task TheStaticStudyAsksBeforeAnotherBodyTakesItsFixturesAndLoads()
    {
        var dialogs=new TestDialogService();
        return Show(async ()=>{var d=await StudyDocument();return(new StaticStudyWindow(new(d,Kernel,dialogs:dialogs)),d);},async (window,document)=>
        {
            var study=((StaticStudyWindow)window).Study;await Until(()=>study.Faces.Count==6,()=>study.Status);
            var first=study.SelectedBody!;var other=study.Bodies.Single(b=>b!=first);
            study.Faces[0].IsSelected=true;await Press(Find<Button>(window,"AddFixtureButton"));Assert.Single(study.Fixtures);
            var picker=Find<ComboBox>(window,"StudyBodyPicker");
            picker.SelectedItem=other;await HiddenDesktop.Settle();
            var asked=Assert.Single(dialogs.Questions);Assert.Equal(study.DialogIdentifier,asked.Host);Assert.Contains("1",asked.Message);
            Assert.Equal(first,study.SelectedBody);Assert.Equal(first,picker.SelectedItem);Assert.Single(study.Fixtures);

            dialogs.ConfirmReply=_=>Task.FromResult(true);
            picker.SelectedItem=other;await HiddenDesktop.Settle();
            Assert.Equal(2,dialogs.Questions.Count);Assert.Equal(other,study.SelectedBody);Assert.Empty(study.Fixtures);
            // Without fixtures or loads there is nothing to lose: no question, and a new study without them closes at once.
            picker.SelectedItem=first;await HiddenDesktop.Settle();Assert.Equal(2,dialogs.Questions.Count);Assert.Equal(first,study.SelectedBody);
            await Press(Find<Button>(window,"CloseButton"));await Until(()=>!window.IsLoaded);Assert.Equal(2,dialogs.Questions.Count);
        });
    }

    [Fact]
    public Task AStudyWithAFixtureThatWasNeverSavedAsksAndDiscardLeavesTheDocumentAlone()
    {
        var dialogs=new TestDialogService{SaveReply=_=>Task.FromResult(SaveDecision.Discard)};
        return Show(async ()=>{var d=await StudyDocument();return(new StaticStudyWindow(new(d,Kernel,dialogs:dialogs)),d);},async (window,document)=>
        {
            var study=((StaticStudyWindow)window).Study;await Until(()=>study.Faces.Count==6,()=>study.Status);
            study.Faces[0].IsSelected=true;await Press(Find<Button>(window,"AddFixtureButton"));Assert.True(study.HasUnsavedChanges);
            Escape(window);await Until(()=>!window.IsLoaded);
            Assert.Contains(study.Name,Assert.Single(dialogs.Questions).Message);Assert.Empty(document.Session.Snapshot.StaticStudies);
        });
    }

    /// <summary>The question is the application's own dialog, shown in the dialog host of the editor window above the editor.</summary>
    [Fact]
    public Task TheQuestionIsShownInTheEditorWindowByTheDialogService()
    {
        var dialogs=new DialogService(new Settings(),new CadMessageLog());
        return Show(async ()=>{var d=await Document((Block,"Block"));return(new CamEditorWindow(new(d,Kernel,dialogs:dialogs)),d);},async (window,document)=>
        {
            var editor=((CamEditorWindow)window).Editor;await HiddenDesktop.Settle(50);
            await Press(Find<Button>(window,"AddMillButton"));Assert.True(editor.HasUnsavedChanges);
            await Press(Find<Button>(window,"CloseButton"));
            await Until(()=>DialogHost.GetDialogSession(editor.DialogIdentifier) is not null);
            var question=Assert.IsType<ConfirmationDialog>(DialogHost.GetDialogSession(editor.DialogIdentifier)!.Content);
            var host=Tree(window).OfType<DialogHost>().Single();Assert.Equal(editor.DialogIdentifier,host.Identifier);Assert.True(host.IsOpen);Assert.True(window.IsLoaded);
            Assert.Contains(Cadoryx.Lang.Strings.Strings.Cam,((TextBlock)question.FindName("MessageText")).Text);
            var discard=(Button)question.FindName("DiscardButton");
            ((IInvokeProvider)new ButtonAutomationPeer(discard).GetPattern(PatternInterface.Invoke)!).Invoke();
            await Until(()=>!window.IsLoaded);Assert.Empty(document.Session.Snapshot.Cam.Tools);
        });
    }
}
