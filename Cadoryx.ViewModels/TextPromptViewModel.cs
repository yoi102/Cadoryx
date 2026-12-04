using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>One line of text asked of the user in a small window (the text of a markup note).</summary>
public sealed partial class TextPromptViewModel(string title,string initial="",int maximumLength=400) : ObservableObject
{
    public string Title {get;}=title;
    public int MaximumLength {get;}=maximumLength;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(CanAccept))] private string text=initial;
    /// <summary>Text that is only blanks is no text.</summary>
    public bool CanAccept=>!string.IsNullOrWhiteSpace(Text);
}
