using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// Asks for one line of text over its owner (Cadoryx.wpf/Views/TextPromptWindow.xaml.cs): OK or Enter gives the text, Cancel or Esc gives
/// none. WPF's ShowDialog returned when the window closed; Avalonia's completes a task.
/// </summary>
public partial class TextPromptWindow : Window
{
    public TextPromptViewModel Prompt {get;}

    public TextPromptWindow():this(new TextPromptViewModel("")){}
    public TextPromptWindow(TextPromptViewModel prompt)
    {
        Prompt=prompt??throw new ArgumentNullException(nameof(prompt));
        InitializeComponent();
        DataContext=prompt;
        Opened+=(_,_)=>{NoteInput.Focus();NoteInput.SelectAll();};
    }

    /// <summary>The text typed, or null when the window was cancelled. Without an owner the window is shown on its own and awaited.</summary>
    public static async Task<string?> AskAsync(Window? owner,string title,string text="")
    {
        var window=new TextPromptWindow(new(title,text));
        bool accepted;
        if(owner is {IsVisible:true})accepted=await window.ShowDialog<bool>(owner);
        else
        {
            var closed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed+=(_,_)=>closed.TrySetResult(window.accepted);
            window.Show();
            accepted=await closed.Task;
        }
        return accepted?window.Prompt.Text.Trim():null;
    }

    private bool accepted;
    /// <summary>Closes with the text when there is one (OK, or Enter).</summary>
    internal void Accept(){if(!Prompt.CanAccept)return;accepted=true;Close(true);}
    private void Ok_Click(object? sender,RoutedEventArgs e)=>Accept();
    private void Cancel_Click(object? sender,RoutedEventArgs e){accepted=false;Close(false);}
}
