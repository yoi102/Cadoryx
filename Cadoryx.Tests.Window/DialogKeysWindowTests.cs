using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The live preview of an editor window starts only from the user's own change. A selection the program makes (a list reloaded by the view model,
/// a choice set in code) is not one, even while the keyboard focus is somewhere else in the window.
/// </summary>
[Collection("Hidden desktop")]
public sealed class DialogKeysWindowTests(HiddenDesktop desktop)
{
    private sealed class Counter:ICommand
    {
        public int Runs;
        public event EventHandler? CanExecuteChanged{add{}remove{}}
        public bool CanExecute(object? parameter)=>true;
        public void Execute(object? parameter)=>Runs++;
    }
    private sealed class Editor:System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public void Change()=>PropertyChanged?.Invoke(this,new("Status"));
    }

    [Fact]
    public Task ASelectionMadeByTheProgramDoesNotStartTheLivePreview()=>desktop.Run(async ()=>
    {
        var preview=new Counter();var editor=new Editor();
        var field=new TextBox();var choice=new ComboBox{ItemsSource=new[]{"Near","Far","Other"}};
        var button=new Button{Content="Preview",Command=preview};DialogKeys.SetEnterAction(button,DialogEnterAction.Preview);
        var window=new Window{Width=300,Height=200,DataContext=editor,Content=new StackPanel{Children={field,choice,button}}};
        try
        {
            window.Show();window.Activate();await HiddenDesktop.Settle(50);
            Assert.True(field.Focus());await HiddenDesktop.Settle();
            Assert.True(window.IsKeyboardFocusWithin);

            // As after "Load surfaces": the view model replaces the choices and the value reaches it afterwards.
            choice.SelectedIndex=1;editor.Change();await HiddenDesktop.Settle(DialogKeys.LivePreview.DefaultDelay.Milliseconds+400);
            Assert.Equal(0,preview.Runs);

            // The user's own choice in the list still previews once after the short wait.
            Assert.True(choice.Focus());choice.SelectedIndex=2;editor.Change();await HiddenDesktop.Settle(DialogKeys.LivePreview.DefaultDelay.Milliseconds+400);
            Assert.Equal(1,preview.Runs);
        }
        finally{window.Close();}
    });
}
