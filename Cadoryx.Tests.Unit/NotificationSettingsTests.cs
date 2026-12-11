using System.Text.Json;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Xunit;

namespace Cadoryx.Tests;

public sealed class NotificationSettingsTests
{
    [Fact]
    public void LegacyAndInvalidSettingsUseApplicationWindow()
    {
        var legacy=JsonSerializer.Deserialize<CadoryxApplicationSettings>("{\"General\":{\"CultureLcid\":2052}}")!;
        legacy.Normalize();
        Assert.Equal(CadNotificationAnchor.ApplicationWindow,legacy.General.NotificationAnchor);
        legacy.General.NotificationAnchor=(CadNotificationAnchor)999;
        legacy.Normalize();
        Assert.Equal(CadNotificationAnchor.ApplicationWindow,legacy.General.NotificationAnchor);
    }
    /// <summary>The start page opens the settings on the page of the mouse and the keys; elsewhere they open on the first page (2026-12-06).</summary>
    [Fact]
    public void TheSettingsOpenOnTheNamedPageAndOnTheFirstOtherwise()
    {
        var vm=new ApplicationSettingsViewModel(CadoryxApplicationSettings.CreateDefault(),new TestStore(),_=>{});
        Assert.Same(vm.Sections[0],vm.SelectedSection);
        vm.ShowPage("Interaction");Assert.IsType<InteractionApplicationSettingsViewModel>(vm.SelectedSection);
        vm.ShowPage("NoSuchPage");Assert.IsType<InteractionApplicationSettingsViewModel>(vm.SelectedSection);
        vm.ShowPage(null);Assert.IsType<InteractionApplicationSettingsViewModel>(vm.SelectedSection);
    }
    [Fact]
    public void SettingsEditIsIsolatedAndAppliedChoiceSurvivesPersistenceAndReset()
    {
        var settings=CadoryxApplicationSettings.CreateDefault();var store=new TestStore();
        CadoryxApplicationSettings? applied=null;
        var vm=new ApplicationSettingsViewModel(settings,store,value=>applied=value);
        vm.General.SelectedNotificationAnchor=vm.General.NotificationAnchorOptions.Single(o=>o.Anchor==CadNotificationAnchor.WindowsDesktop);
        Assert.Equal(CadNotificationAnchor.ApplicationWindow,settings.General.NotificationAnchor);
        Assert.True(vm.TryApply());
        Assert.Equal(CadNotificationAnchor.WindowsDesktop,applied!.General.NotificationAnchor);
        Assert.Equal(CadNotificationAnchor.WindowsDesktop,store.Load().Clone().General.NotificationAnchor);
        vm.ResetToDefaults();Assert.True(vm.TryApply());
        Assert.Equal(CadNotificationAnchor.ApplicationWindow,store.Load().General.NotificationAnchor);
    }
    [Fact]
    public void McpServiceIsOnByDefaultAndTheChoiceIsSavedCopiedAndReset()
    {
        var legacy=JsonSerializer.Deserialize<CadoryxApplicationSettings>("{\"General\":{\"CultureLcid\":2052}}")!;
        legacy.Normalize();Assert.True(legacy.General.EnableMcpServer);
        var store=new TestStore();CadoryxApplicationSettings? applied=null;
        var vm=new ApplicationSettingsViewModel(CadoryxApplicationSettings.CreateDefault(),store,value=>applied=value);
        Assert.True(vm.General.EnableMcpServer);
        Assert.EndsWith("Cadoryx.Mcp.exe\"",vm.General.McpStdioRegisterCommand);Assert.StartsWith("claude mcp add cadoryx -- \"",vm.General.McpStdioRegisterCommand);
        vm.General.EnableMcpServer=false;Assert.True(vm.TryApply());
        Assert.False(applied!.General.EnableMcpServer);Assert.False(store.Load().Clone().General.EnableMcpServer);
        vm.ResetToDefaults();Assert.True(vm.TryApply());Assert.True(store.Load().General.EnableMcpServer);
    }
    [Fact]
    public void McpHttpTokenIsGeneratedKeptAcrossSavesAndResetsAndOnlyReplacedOnRequest()
    {
        var legacy=JsonSerializer.Deserialize<CadoryxApplicationSettings>("{\"General\":{\"McpHttpPort\":80}}")!;
        legacy.Normalize();
        Assert.False(legacy.General.EnableMcpHttp);Assert.Equal(CadoryxGeneralSettings.DefaultMcpHttpPort,legacy.General.McpHttpPort);
        Assert.True(legacy.General.McpHttpToken.Length>=32);
        var store=new TestStore();
        var vm=new ApplicationSettingsViewModel(legacy,store,_=>{});
        var token=vm.General.McpHttpToken;
        Assert.Equal(legacy.General.McpHttpToken,token);
        Assert.Contains($"http://127.0.0.1:{CadoryxGeneralSettings.DefaultMcpHttpPort}/mcp",vm.General.McpHttpRegisterCommand);
        Assert.Contains("Bearer "+token,vm.General.McpHttpRegisterCommand);
        // The settings show the command with the token hidden until asked; copying takes the full command (2026-12-01).
        Assert.DoesNotContain(token,vm.General.McpHttpRegisterCommandShown);Assert.Contains("Bearer ••••",vm.General.McpHttpRegisterCommandShown);
        vm.General.ShowMcpToken=true;Assert.Equal(vm.General.McpHttpRegisterCommand,vm.General.McpHttpRegisterCommandShown);vm.General.ShowMcpToken=false;
        vm.General.EnableMcpHttp=true;vm.General.McpHttpPort=41000;Assert.True(vm.TryApply());
        Assert.True(store.Load().Clone().General.EnableMcpHttp);Assert.Equal(41000,store.Load().Clone().General.McpHttpPort);Assert.Equal(token,store.Load().Clone().General.McpHttpToken);
        vm.ResetToDefaults();Assert.True(vm.TryApply());
        Assert.False(store.Load().Clone().General.EnableMcpHttp);Assert.Equal(token,store.Load().Clone().General.McpHttpToken);Assert.Equal(CadoryxGeneralSettings.DefaultMcpHttpPort,store.Load().Clone().General.McpHttpPort);
        vm.General.RegenerateMcpTokenCommand.Execute(null);Assert.NotEqual(token,vm.General.McpHttpToken);
        Assert.True(vm.TryApply());Assert.Equal(vm.General.McpHttpToken,store.Load().Clone().General.McpHttpToken);
        vm.General.McpHttpPort=80;Assert.False(vm.TryApply());
    }
    private sealed class TestStore:IApplicationSettingsStore
    {
        private string json="{}";
        public CadoryxApplicationSettings Load()=>JsonSerializer.Deserialize<CadoryxApplicationSettings>(json)!;
        public void Save(CadoryxApplicationSettings settings)=>json=JsonSerializer.Serialize(settings);
    }
}
