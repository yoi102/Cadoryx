using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.AI.Contracts;
using Cadoryx.Ava.Views.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// The AI assistant in the real main window (Cadoryx.wpf AiAssistantToolboxView and AiAssistantSettingsWindow): the conversation, Enter sends
/// and Shift+Enter does not, and the settings window keeps a draft that Cancel gives up and Save keeps. Nothing is sent anywhere: LM Studio
/// without a model refuses before it is asked.
/// </summary>
public sealed class AiAssistantPanelTests
{
    [AvaloniaFact]
    public async Task EnterSendsThePromptAndShiftEnterStartsANewLine()
    {
        await using var session=await PanelSession.OpenAsync();
        var model=session.Main.AiAssistant;
        model.Provider=AiAssistantProvider.LmStudio;model.Model="";
        session.Main.AiAssistant.IsOpen=true;
        await PanelSession.Settle();
        var view=session.View<AiAssistantToolboxView>();
        Assert.Same(model,view.DataContext);
        var chat=PanelSession.Named<ListBox>(view,"ChatList");
        Assert.Same(model.Messages,chat.ItemsSource);
        Assert.True(chat.ItemCount>0);

        var prompt=PanelSession.Named<TextBox>(view,"PromptInput");
        prompt.Focus();
        await session.TypeAsync("hello");
        await session.PressAsync(prompt,Key.Enter,Avalonia.Input.RawInputModifiers.Shift);
        Assert.NotEqual(Strings.ResourceManager.GetString("AiSelectLmStudioModel",Strings.Culture),model.ConnectionStatus);
        await session.PressAsync(prompt,Key.Enter);
        // Sent: LM Studio has no model chosen, so the assistant says so instead of asking it.
        await PanelSession.Until(()=>model.ConnectionStatus==Strings.ResourceManager.GetString("AiSelectLmStudioModel",Strings.Culture),"the send to be refused for the model");
        Assert.StartsWith("hello",model.UserInput);
    }

    [AvaloniaFact]
    public async Task TheSettingsWindowKeepsADraftThatCancelGivesUpAndSaveKeeps()
    {
        await using var session=await PanelSession.OpenAsync();
        var model=session.Main.AiAssistant;
        model.Provider=AiAssistantProvider.LmStudio;
        session.Main.AiAssistant.IsOpen=true;
        await PanelSession.Settle();
        var view=session.View<AiAssistantToolboxView>();
        var before=model.Endpoint;

        await session.ClickAsync(PanelSession.Named<Button>(view,"SettingsButton"));
        var settings=await OpenedSettings(session);
        Assert.Same(model,settings.DataContext);
        Assert.True(PanelSession.Named<StackPanel>(settings,"LmStudioSettings").IsVisible);
        Assert.False(PanelSession.Named<StackPanel>(settings,"CodexSettings").IsVisible);
        PanelSession.Named<TextBox>(settings,"EndpointInput").Text="http://localhost:9999/v1";
        await PanelSession.Settle();
        Assert.Equal("http://localhost:9999/v1",model.Endpoint);
        PanelSession.Named<Button>(settings,"CancelButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await PanelSession.Until(()=>!settings.IsVisible,"Cancel to close the settings");
        Assert.Equal(before,model.Endpoint);

        await session.ClickAsync(PanelSession.Named<Button>(view,"SettingsButton"));
        settings=await OpenedSettings(session);
        PanelSession.Named<TextBox>(settings,"EndpointInput").Text="http://localhost:9998/v1";
        await PanelSession.Settle();
        PanelSession.Named<Button>(settings,"SaveButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await PanelSession.Until(()=>!settings.IsVisible,"Save to close the settings");
        Assert.Equal("http://localhost:9998/v1",model.Endpoint);
    }

    private static async Task<AiAssistantSettingsWindow> OpenedSettings(PanelSession session)
    {
        AiAssistantSettingsWindow? found=null;
        await PanelSession.Until(()=>(found=session.Window.OwnedWindows.OfType<AiAssistantSettingsWindow>().LastOrDefault(w=>w.IsVisible)) is not null,"the settings window");
        await PanelSession.Settle();
        return found!;
    }
}
