using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Cadoryx.Ava.Views.Dialogs;

/// <summary>A working indicator with a message and an optional Cancel (Cadoryx.wpf/Views/Dialogs/ProgressDialog).</summary>
public partial class ProgressDialog : UserControl
{
    public static readonly StyledProperty<bool> ShowCancelButtonProperty=AvaloniaProperty.Register<ProgressDialog,bool>(nameof(ShowCancelButton));
    public static readonly StyledProperty<ICommand?> CancelCommandProperty=AvaloniaProperty.Register<ProgressDialog,ICommand?>(nameof(CancelCommand));
    public static readonly StyledProperty<string> MessageProperty=AvaloniaProperty.Register<ProgressDialog,string>(nameof(Message),"");
    public bool ShowCancelButton {get=>GetValue(ShowCancelButtonProperty);set=>SetValue(ShowCancelButtonProperty,value);}
    public ICommand? CancelCommand {get=>GetValue(CancelCommandProperty);set=>SetValue(CancelCommandProperty,value);}
    public string Message {get=>GetValue(MessageProperty);set=>SetValue(MessageProperty,value);}
    public ProgressDialog()=>InitializeComponent();
}
