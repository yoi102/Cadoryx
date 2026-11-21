using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>Ctrl+A/C/V/Z/Y on the main window must not act on the model while the user is typing.</summary>
public sealed class TextSafeKeyGestureTests
{
    private sealed class Run : ICommand
    {
        public event EventHandler? CanExecuteChanged{add{}remove{}}
        public bool CanExecute(object? parameter)=>true;public void Execute(object? parameter){}
    }
    private static void Sta(Action body)
    {
        Exception? failure=null;
        var thread=new Thread(()=>{try{body();}catch(Exception e){failure=e;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure is not null)ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void TextEditingShortcutsBecomeTextSafeAndOthersStay()=>Sta(()=>
    {
        var window=new StackPanel();var command=new Run();
        window.InputBindings.Add(new KeyBinding(command,Key.V,ModifierKeys.Control));
        window.InputBindings.Add(new KeyBinding(command,Key.Z,ModifierKeys.Control|ModifierKeys.Shift));
        window.InputBindings.Add(new KeyBinding(command,Key.D1,ModifierKeys.Control));
        window.InputBindings.Add(new KeyBinding(command,Key.A,ModifierKeys.Control|ModifierKeys.Shift|ModifierKeys.Alt));
        TextSafeKeyGesture.Apply(window);
        var gestures=window.InputBindings.OfType<KeyBinding>().Select(b=>b.Gesture).ToArray();
        Assert.IsType<TextSafeKeyGesture>(gestures[0]);Assert.IsType<TextSafeKeyGesture>(gestures[1]);
        Assert.IsNotType<TextSafeKeyGesture>(gestures[2]);Assert.IsNotType<TextSafeKeyGesture>(gestures[3]);
        Assert.Equal(Key.Z,((KeyGesture)gestures[1]).Key);Assert.Same(command,((KeyBinding)window.InputBindings[1]).Command);
    });

    [Fact]
    public void TextBoxesAndEditableComboBoxesCountAsTyping()=>Sta(()=>
    {
        var inner=new TextBlock();var box=new TextBox{IsReadOnly=true};
        var panel=new StackPanel{Children={inner,box,new Button()}};
        Assert.True(TextSafeKeyGesture.IsTextInput(box));
        Assert.False(TextSafeKeyGesture.IsTextInput(inner));
        Assert.False(TextSafeKeyGesture.IsTextInput(panel.Children[2]));
        Assert.True(TextSafeKeyGesture.IsTextInput(new ComboBox{IsEditable=true}));
        Assert.False(TextSafeKeyGesture.IsTextInput(new ComboBox()));
        Assert.True(TextSafeKeyGesture.IsTextInput(new PasswordBox()));
        Assert.False(TextSafeKeyGesture.IsTextInput(null));
    });
}
