using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>Enter in an editor window confirms, or first previews while confirming still needs a preview.</summary>
public sealed class DialogKeysTests
{
    private sealed class Counter(Func<bool>? can=null,Action? run=null) : ICommand
    {
        public int Runs;
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter)=>can?.Invoke()??true;
        public void Execute(object? parameter){Runs++;run?.Invoke();}
        public void Changed()=>CanExecuteChanged?.Invoke(this,EventArgs.Empty);
    }

    private static void Sta(Action body)
    {
        Exception? failure=null;
        var thread=new Thread(()=>{try{body();}catch(Exception e){failure=e;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure is not null)ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);

    [Fact]
    public void EnterPreviewsUntilConfirmIsAvailableThenConfirms()=>Sta(()=>
    {
        bool previewed=false;
        var preview=new Counter();var confirm=new Counter(()=>previewed);
        var field=new TextBox();var notes=new TextBox{AcceptsReturn=true};var other=new Button{Content="Other"};
        var previewButton=new Button{Command=preview};DialogKeys.SetEnterAction(previewButton,DialogEnterAction.Preview);
        var confirmButton=new Button{Command=confirm};DialogKeys.SetEnterAction(confirmButton,DialogEnterAction.Confirm);
        var root=new StackPanel{Children={field,notes,other,previewButton,confirmButton}};

        Assert.True(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,0),(preview.Runs,confirm.Runs));

        previewed=true;confirm.Changed();
        Assert.True(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,1),(preview.Runs,confirm.Runs));

        // Enter stays with a multi-line box and a focused button.
        Assert.False(DialogKeys.Handle(root,notes));
        Assert.False(DialogKeys.Handle(root,other));
        // Unavailable buttons are not run.
        previewed=false;confirm.Changed();
        previewButton.IsEnabled=false;
        Assert.False(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,1),(preview.Runs,confirm.Runs));
    });


    /// <summary>
    /// 2026-12-05 (user, of the editors' Calculate preview, Confirm and Cancel buttons: "要去改"): the buttons are not shown.
    /// They still say which commands the keys run: one Enter previews and keeps, Esc cancels, and a line names the keys.
    /// </summary>
    [Fact]
    public void ButtonsThatAreNotShownAreRunByTheKeysAndOneEnterPreviewsAndKeeps()=>Sta(()=>
    {
        bool previewed=false;Counter confirm=null!;
        var preview=new Counter(()=>true,()=>{previewed=true;confirm.Changed();});confirm=new Counter(()=>previewed);var cancel=new Counter();
        var field=new TextBox();
        var previewButton=new Button{Command=preview,Visibility=Visibility.Collapsed};DialogKeys.SetEnterAction(previewButton,DialogEnterAction.Preview);
        var confirmButton=new Button{Command=confirm,Visibility=Visibility.Collapsed};DialogKeys.SetEnterAction(confirmButton,DialogEnterAction.Confirm);
        var cancelButton=new Button{Command=cancel,IsCancel=true,Visibility=Visibility.Collapsed};
        var fit=new Button{Content="Fit"};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Children={fit,previewButton,confirmButton,cancelButton}};
        var root=new StackPanel{Children={field,actions}};
        root.Measure(new Size(600,200));root.Arrange(new Rect(0,0,600,200));

        // One Enter: the preview is calculated, and being there it is kept.
        Assert.True(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,1,0),(preview.Runs,confirm.Runs,cancel.Runs));
        // With the preview there Enter only keeps.
        Assert.True(DialogKeys.Handle(root,field));Pump();
        Assert.Equal((1,2,0),(preview.Runs,confirm.Runs,cancel.Runs));
        // Esc runs the Cancel button that is not shown.
        Assert.True(DialogKeys.Cancel(root));Assert.Equal(1,cancel.Runs);
        // A Cancel button that is shown is WPF's to run (IsCancel), not ours; one that cannot run is not run.
        cancelButton.Visibility=Visibility.Visible;Assert.False(DialogKeys.Cancel(root));
        cancelButton.Visibility=Visibility.Collapsed;cancelButton.IsEnabled=false;Assert.False(DialogKeys.Cancel(root));Assert.Equal(1,cancel.Runs);
        cancelButton.IsEnabled=true;

        // Buttons inside something that is put away (a section that is collapsed) are not run by the keys.
        actions.Visibility=Visibility.Collapsed;
        Assert.False(DialogKeys.Handle(root,field));Assert.False(DialogKeys.Cancel(root));
        Assert.Equal((1,2,1),(preview.Runs,confirm.Runs,cancel.Runs));
        actions.Visibility=Visibility.Visible;

        // In the place of the buttons a line names the keys: once, before the first of them, after what is still shown.
        DialogKeys.ShowKeysHint(root);DialogKeys.ShowKeysHint(root);
        var hint=Assert.Single(actions.Children.OfType<TextBlock>());
        Assert.Same(DialogKeys.KeysHintTag,hint.Tag);Assert.Contains("Enter",hint.Text);Assert.Contains("Esc",hint.Text);
        Assert.Equal(new UIElement[]{fit,hint,previewButton,confirmButton,cancelButton},actions.Children.Cast<UIElement>());
        // A window whose buttons are shown gets no such line.
        var shown=new StackPanel{Children={new Button{Command=preview}}};DialogKeys.SetEnterAction((Button)shown.Children[0],DialogEnterAction.Preview);
        DialogKeys.ShowKeysHint(shown);Assert.Empty(shown.Children.OfType<TextBlock>());
    });

    [Fact]
    public void APreviewCalculatedInTheBackgroundIsKeptWhenItHasCome()=>Sta(()=>
    {
        bool previewed=false;Counter confirm=null!;var gate=new TaskCompletionSource();
        var preview=new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(async ()=>{await gate.Task;previewed=true;confirm.Changed();});
        confirm=new Counter(()=>previewed);
        var previewButton=new Button{Command=preview,Visibility=Visibility.Collapsed};DialogKeys.SetEnterAction(previewButton,DialogEnterAction.Preview);
        var confirmButton=new Button{Command=confirm,Visibility=Visibility.Collapsed};DialogKeys.SetEnterAction(confirmButton,DialogEnterAction.Confirm);
        var field=new TextBox();var root=new StackPanel{Children={field,previewButton,confirmButton}};

        Assert.True(DialogKeys.Handle(root,field));Pump();
        // The preview is still being calculated: nothing is kept yet.
        Assert.True(preview.IsRunning);Assert.Equal(0,confirm.Runs);
        gate.SetResult();
        for(int i=0;i<50&&confirm.Runs==0;i++)Wait(TimeSpan.FromMilliseconds(20));
        Assert.Equal(1,confirm.Runs);
    });

    [Fact]
    public void TheValueBeingTypedIsToldBeforeEnterRuns()=>Sta(()=>
    {
        var model=new Typed();
        var field=new TextBox();field.SetBinding(TextBox.TextProperty,new System.Windows.Data.Binding(nameof(Typed.Text)){Source=model});
        field.Text="42";Assert.Null(model.Text);
        DialogKeys.CommitFocused(field);
        Assert.Equal("42",model.Text);
        // Enter belongs to a multi-line box, a focused button, an open list and a table.
        Assert.True(DialogKeys.KeepsKey(new TextBox{AcceptsReturn=true}));Assert.True(DialogKeys.KeepsKey(new Button()));Assert.True(DialogKeys.KeepsKey(new DataGrid()));
        Assert.False(DialogKeys.KeepsKey(field));Assert.False(DialogKeys.KeepsKey(null));
    });
    private sealed class Typed{public string? Text{get;set;}}
    private sealed class Editor : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public void Change()=>PropertyChanged?.Invoke(this,new("Width"));
    }
    private static void Wait(TimeSpan time)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=time};timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void ALiveChangePreviewsOnceAfterAShortWait()=>Sta(()=>
    {
        bool previewed=false;var editor=new Editor();
        var preview=new Counter();var confirm=new Counter(()=>previewed);
        var previewButton=new Button{Command=preview};DialogKeys.SetEnterAction(previewButton,DialogEnterAction.Preview);
        var confirmButton=new Button{Command=confirm};DialogKeys.SetEnterAction(confirmButton,DialogEnterAction.Confirm);
        var root=new StackPanel{DataContext=editor,Children={previewButton,confirmButton}};
        var live=new DialogKeys.LivePreview(root,TimeSpan.FromMilliseconds(30));

        // A view-model change without user input (e.g. the preview's own status) does nothing.
        editor.Change();Wait(TimeSpan.FromMilliseconds(120));
        Assert.Equal(0,preview.Runs);

        live.Arm();editor.Change();editor.Change();
        Assert.Equal(0,preview.Runs);
        Wait(TimeSpan.FromMilliseconds(150));
        Assert.Equal(1,preview.Runs);Assert.Equal(1,live.Runs);

        // Once previewed (confirm available), further edits are left to the user's Enter or Confirm.
        previewed=true;confirm.Changed();
        live.Arm();editor.Change();Wait(TimeSpan.FromMilliseconds(150));
        Assert.Equal(1,preview.Runs);Assert.Equal(0,confirm.Runs);

        // After the window closes nothing is armed or run any more.
        previewed=false;confirm.Changed();live.Stop();
        live.Arm();editor.Change();Wait(TimeSpan.FromMilliseconds(150));live.Fire();
        Assert.Equal(1,preview.Runs);
    });

    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XName EnterAction=XNamespace.Get("clr-namespace:Cadoryx.wpf.Controls")+"DialogKeys.EnterAction";
    private static string ViewPath(string view,[CallerFilePath] string source="")=>
        Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views",view+".xaml");

    // The sketch window keeps its own Enter (solve and preview) handling.
    public static TheoryData<string> PreviewedEditors=>new()
    {
        "AssemblyRepetitionEditorWindow","ContourLocalEditorWindow","DatumEditorWindow","ExtrusionEditorWindow",
        "FaceFeatureEditorWindow","GuidedEditorWindow","HoleEditorWindow","ThreadFeatureEditorWindow","LocalFeatureWindow","ParameterEditorWindow",
        "RepetitionEditorWindow","SheetMetalEditorWindow","SketchRegionSourceSelectionWindow","SurfaceEditorWindow",
        "WeldmentEditorWindow",
    };

    [Theory][MemberData(nameof(PreviewedEditors))]
    public void EditorWindowsMarkTheirPreviewAndConfirmButtonsForEnter(string view)
    {
        var buttons=XDocument.Load(ViewPath(view)).Descendants(Presentation+"Button").ToList();
        XElement Of(string command)=>Assert.Single(buttons,b=>(string?)b.Attribute("Command")==$"{{Binding {command}}}");
        var preview=Of("PreviewCommand");var confirm=Of(view=="SketchRegionSourceSelectionWindow"?"ApplyCommand":"ConfirmCommand");var cancel=Of("CancelCommand");
        Assert.Equal("Preview",(string?)preview.Attribute(EnterAction));
        Assert.Equal("Confirm",(string?)confirm.Attribute(EnterAction));
        Assert.Equal("True",(string?)cancel.Attribute("IsCancel"));
        // 2026-12-05 (user: "要去改"): none of the three is shown. They say which commands Enter and Esc run; the editor's other
        // buttons (fit the view, add a row) are shown as before.
        Assert.All(new[]{preview,confirm,cancel},button=>Assert.Equal("Collapsed",(string?)button.Attribute("Visibility")));
        Assert.DoesNotContain(buttons.Except([preview,confirm,cancel]),button=>(string?)button.Attribute("Visibility")=="Collapsed"&&button.Attribute("Command") is null&&button.Attribute("Click") is null);
        Assert.DoesNotContain(buttons.Except([preview,confirm,cancel]),button=>((string?)button.Attribute("Content"))?.Contains("LangKeys.CalculatePreview")==true||
            ((string?)button.Attribute("Content"))?.EndsWith("LangKeys.Confirm}}")==true||((string?)button.Attribute("Content"))?.EndsWith("LangKeys.Cancel}}")==true);
    }

    [Theory][InlineData("Strings.resx")][InlineData("Strings.zh-CN.resx")][InlineData("Strings.ja-JP.resx")]
    public void TheLineInPlaceOfTheButtonsNamesTheKeysInEveryLanguage(string file)
    {
        var data=XDocument.Load(Path.Combine(Path.GetDirectoryName(ViewPath("x"))!,"..","..","Cadoryx.Lang","Strings",file)).Root!.Elements("data").Single(d=>(string?)d.Attribute("name")=="EditorKeysHint");
        string text=(string)data.Element("value")!;Assert.Contains("Enter",text);Assert.Contains("Esc",text);
    }
}
