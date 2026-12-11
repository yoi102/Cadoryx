using System.ComponentModel;
using System.Globalization;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The main window shell as a Chinese-speaking user meets it (2026-11-27): settings that are saved are also used, the command and AI panels speak
/// the interface language, a language change reaches every document and panel, and each modeling tool starts from its own sizes and name.
/// </summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed partial class MainWindowAttachmentFailureTests
{
    private static readonly CultureInfo Chinese=CultureInfo.GetCultureInfo("zh-CN");

    [Fact]
    public async Task NewDocumentsTakeTheHoverHighlightSetting()
    {
        var settings=new CadoryxApplicationSettings();settings.Interaction.EnablePreselection=false;
        await using var f=new Fixture(settings);
        await New(f.Main);
        Assert.False(f.Main.ActiveDocument!.Review.HighlightWhileHover);
    }

    /// <summary>
    /// 2026-12-04: a plain click always selects one thing (Ctrl toggles, Shift adds, Alt removes). The "Multiple" mode, in which a plain
    /// click toggled, is gone; settings files that saved it (or the older "Window") read as Single, and the choice is no longer offered.
    /// </summary>
    [Theory]
    [InlineData(CadoryxSelectionMode.Multiple)]
    [InlineData(CadoryxSelectionMode.Window)]
    public void ASavedMultipleOrWindowSelectionModeReadsAsSingleAndIsNotOffered(CadoryxSelectionMode saved)
    {
        var settings=new CadoryxApplicationSettings();settings.Interaction.SelectionMode=saved;
        settings.Normalize();Assert.Equal(CadoryxSelectionMode.Single,settings.Interaction.SelectionMode);
        Assert.Null(typeof(InteractionApplicationSettingsViewModel).GetProperty("SelectionModeOptions"));
        Assert.Null(typeof(InteractionApplicationSettingsViewModel).GetProperty("SelectedSelectionMode"));
    }

    [Fact]
    public async Task TheCommandPanelWritesItsLinesInTheInterfaceLanguage()
    {
        var previousUi=CultureInfo.CurrentUICulture;var previousStrings=Cadoryx.Lang.Strings.Strings.Culture;
        try
        {
            CultureInfo.CurrentUICulture=Chinese;Cadoryx.Lang.Strings.Strings.Culture=null;
            await using var f=new Fixture();
            await New(f.Main);
            await f.Main.StartToolCommand.ExecuteAsync("Box");
            var tool=f.Main.CommandLine.Entries[^1];
            Assert.Equal("当前工具：长方体",tool.Text);Assert.Equal("Action",tool.Kind);Assert.Equal("操作",tool.KindLabel);
            f.Main.SetViewCommand.Execute("Front");Assert.Equal("视图：前视",f.Main.CommandLine.Entries[^1].Text);
            f.Main.FitViewCommand.Execute(null);Assert.Equal("适应窗口",f.Main.CommandLine.Entries[^1].Text);
            f.Main.RememberCommand(f.Main.FitViewCommand,null,"适应窗口");f.Main.RepeatLastCommandCommand.Execute(null);
            Assert.Equal("重复：适应窗口",f.Main.CommandLine.Entries[^1].Text);
            Assert.DoesNotContain(f.Main.CommandLine.Entries,e=>e.Text.StartsWith("Active document",StringComparison.Ordinal)||e.Text.StartsWith("Type HELP",StringComparison.Ordinal));
            Assert.Equal("错误",new Cadoryx.ViewModels.Toolboxes.CadTerminalEntry(DateTime.Now,"Error","x").KindLabel);
            f.Main.ActiveDocument!.CancelViewportConstruction();
        }
        finally{CultureInfo.CurrentUICulture=previousUi;Cadoryx.Lang.Strings.Strings.Culture=previousStrings;}
    }

    [Fact]
    public async Task AReadOnlyDocumentSaysWhyNoBodyIsDrawn()
    {
        var previousUi=CultureInfo.CurrentUICulture;var previousStrings=Cadoryx.Lang.Strings.Strings.Culture;
        try
        {
            CultureInfo.CurrentUICulture=Chinese;Cadoryx.Lang.Strings.Strings.Culture=null;
            await using var f=new Fixture();
            await f.Main.OpenPathAsync(await f.Input("native"));
            var document=f.Main.ActiveDocument!;Assert.True(document.IsReadOnly);
            await f.Main.StartToolCommand.ExecuteAsync("Cylinder");
            Assert.False(document.IsViewportConstructing);
            Assert.Equal("此文档为只读，不能在其中绘制新实体。",document.ToolStatus);Assert.Equal(document.ToolStatus,f.Main.StatusText);
        }
        finally{CultureInfo.CurrentUICulture=previousUi;Cadoryx.Lang.Strings.Strings.Culture=previousStrings;}
    }

    [Fact]
    public async Task ALanguageChangeReachesEveryDocumentAndPanel()
    {
        var previousUi=CultureInfo.CurrentUICulture;var previousStrings=Cadoryx.Lang.Strings.Strings.Culture;
        try
        {
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("en-US");Cadoryx.Lang.Strings.Strings.Culture=null;
            await using var f=new Fixture();
            await New(f.Main);var first=f.Main.ActiveDocument!;await New(f.Main);var second=f.Main.ActiveDocument!;
            Assert.Equal("Box",first.ObjectName);
            var changed=new List<string?>();first.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName);
            CultureInfo.CurrentUICulture=Chinese;f.Main.ChangeCultureCommand.Execute("2052");
            // The document that is not active is refreshed too, not only the active one.
            Assert.Contains(nameof(CadDocumentViewModel.SizeXLabel),changed);Assert.Contains(nameof(CadDocumentViewModel.ViewportDrawingHint),changed);
            Assert.All(new[]{first,second},d=>{Assert.Equal("长方体",d.ObjectName);Assert.Equal("选择工具以开始。",d.ToolStatus);});
            Assert.Equal("属性",f.Main.Properties.Title);Assert.Equal("消息",f.Main.Messages.Title);Assert.Equal("命令",f.Main.CommandLine.Title);
            var assistant=f.Main.AiAssistant;Assert.Equal("AI 助手",assistant.Title);Assert.Equal("就绪",assistant.ConnectionStatus);
            var line=assistant.Messages[^1];Assert.Equal("系统",line.RoleLabel);Assert.Equal("System",line.Role);Assert.StartsWith("活动文档：",line.Content);
        }
        finally{CultureInfo.CurrentUICulture=previousUi;Cadoryx.Lang.Strings.Strings.Culture=previousStrings;}
    }

    [Fact]
    public async Task EachPrimitiveStartsFromItsOwnSizesAndItsNameInTheInterfaceLanguage()
    {
        var previousUi=CultureInfo.CurrentUICulture;var previousStrings=Cadoryx.Lang.Strings.Strings.Culture;
        try
        {
            CultureInfo.CurrentUICulture=Chinese;Cadoryx.Lang.Strings.Strings.Culture=null;
            await using var f=new Fixture();
            await New(f.Main);var document=f.Main.ActiveDocument!;
            Assert.Equal("长方体",document.ObjectName);Assert.Equal("宽度 X（mm）",document.SizeXLabel);
            document.ToolKind="Cylinder";
            Assert.Equal("圆柱体",document.ObjectName);Assert.Equal((15d,40d),(document.SizeX,document.SizeZ));Assert.Equal("半径（mm）",document.SizeXLabel);
            document.ToolKind="Cone";Assert.Equal(0,document.SizeYMinimum);Assert.Equal(0,document.SizeY);
            document.ToolKind="Torus";Assert.Equal(0.001,document.SizeYMinimum);Assert.Equal((30d,8d),(document.SizeX,document.SizeY));
            document.ToolKind="Box";Assert.Equal(0.001,document.SizeYMinimum);Assert.Equal((40d,30d,20d),(document.SizeX,document.SizeY,document.SizeZ));
            // A name the user typed is kept when the tool changes; starting a tool again gives the tool's name.
            document.ObjectName="我的零件";document.ToolKind="Sphere";Assert.Equal("我的零件",document.ObjectName);
            document.ToolKind="Extrude";Assert.Equal(20,document.SizeZ);Assert.Equal("我的零件",document.ObjectName);
            document.StartTool("Wedge");Assert.Equal("楔形",document.ObjectName);document.CancelViewportConstruction();
        }
        finally{CultureInfo.CurrentUICulture=previousUi;Cadoryx.Lang.Strings.Strings.Culture=previousStrings;}
    }

    [Fact]
    public async Task TheSelectionLevelCanChangeOnlyWhileTheViewAllowsIt()
    {
        await using var f=new Fixture();
        await New(f.Main);var document=f.Main.ActiveDocument!;
        var changed=new List<string?>();document.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName);
        Assert.True(document.CanChangeSelectionLevel);
        document.StartTool("Box");Assert.True(document.IsViewportConstructing);
        Assert.False(document.CanChangeSelectionLevel);Assert.Contains(nameof(CadDocumentViewModel.CanChangeSelectionLevel),changed);
        changed.Clear();document.CancelViewportConstruction();
        Assert.True(document.CanChangeSelectionLevel);Assert.Contains(nameof(CadDocumentViewModel.CanChangeSelectionLevel),changed);
    }
}
