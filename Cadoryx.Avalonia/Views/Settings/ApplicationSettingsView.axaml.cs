using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Cadoryx.Ava.Views.Settings;

/// <summary>The pages of the application settings (Cadoryx.wpf/Views/Settings/ApplicationSettingsView).</summary>
public partial class ApplicationSettingsView : UserControl
{
    public ApplicationSettingsView()
    {
        InitializeComponent();
        // The copy buttons are in the General page's template; their clicks come here.
        AddHandler(Button.ClickEvent,OnCopyClicked);
    }

    /// <summary>The text a copy button copies: the full registration command (the HTTP one with its access token, which the box hides).</summary>
    internal static string? CopiedText(object? source)=>source is Button {Tag:string {Length:>0} text} button&&
        AutomationProperties.GetAutomationId(button) is "CopyMcpStdioRegisterCommand" or "CopyMcpHttpRegisterCommand"?text:null;

    private async void OnCopyClicked(object? sender,RoutedEventArgs e)
    {
        if(CopiedText(e.Source) is not {} text||TopLevel.GetTopLevel(this)?.Clipboard is not {} clipboard)return;
        e.Handled=true;
        // A clipboard another program holds open refuses the text; the command stays in the box to be copied by hand.
        try{await clipboard.SetTextAsync(text);}
        catch(Exception error) when(error is System.Runtime.InteropServices.ExternalException or InvalidOperationException or UnauthorizedAccessException){}
    }
}
