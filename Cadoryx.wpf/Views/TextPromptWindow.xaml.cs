using System.Windows;
using Cadoryx.ViewModels;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

/// <summary>Asks for one line of text over its owner: OK or Enter gives the text, Cancel or Esc gives none.</summary>
public partial class TextPromptWindow : MetroWindow
{
    public TextPromptViewModel Prompt {get;}

    public TextPromptWindow(TextPromptViewModel prompt)
    {
        Prompt=prompt??throw new ArgumentNullException(nameof(prompt));
        InitializeComponent();
        DataContext=prompt;
        Loaded+=(_,_)=>{NoteInput.Focus();NoteInput.SelectAll();};
    }

    /// <summary>The text typed, or null when the window was cancelled.</summary>
    public static string? Ask(Window? owner,string title,string text="")
    {
        var window=new TextPromptWindow(new(title,text)){Owner=owner};
        return window.ShowDialog()==true?window.Prompt.Text.Trim():null;
    }

    private void Ok_Click(object sender,RoutedEventArgs e){if(Prompt.CanAccept)DialogResult=true;}
}
