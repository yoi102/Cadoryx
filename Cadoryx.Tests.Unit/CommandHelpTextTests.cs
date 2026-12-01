using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Cadoryx.CommandLine;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// HELP on the command line describes each command in the language of the interface (2026-12-01); command names and JSON fields are
/// keywords and stay, and the English answer that agents and logs read is unchanged.
/// </summary>
public sealed class CommandHelpTextTests
{
    private static Dictionary<string,string> Texts(string file,[CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.Lang","Strings",file)).Root!.Elements("data")
            .ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);

    [Fact]
    public void EveryCommandHasItsDescriptionInAllThreeLanguages()
    {
        var commands=new CadCommandLineService().Commands;
        Assert.True(commands.Count>50,commands.Count.ToString(CultureInfo.InvariantCulture));
        var english=Texts("Strings.resx");
        foreach(var command in commands)Assert.Equal(command.Description,english["CommandHelp"+command.Name]);
        foreach(var file in new[]{"Strings.zh-CN.resx","Strings.ja-JP.resx"})
        {
            var translated=Texts(file);
            Assert.All(commands,c=>Assert.True(translated.TryGetValue("CommandHelp"+c.Name,out var text)&&text.Length>0&&text!=c.Description,file+" "+c.Name));
        }
    }

    [Fact]
    public async Task HelpAnswersInEnglishAndTheWindowShowsTheInterfaceLanguage()
    {
        var service=new CadCommandLineService();
        var all=await service.ExecuteAsync("HELP",null,null,CancellationToken.None);
        Assert.True(all.Success);Assert.Equal(service.Commands.Count,all.Help!.Count);
        Assert.Contains("TOOL BOX|CYLINDER|SPHERE|CONE|TORUS|WEDGE — Start a mouse-driven solid construction in the viewport.",all.Message);
        var one=await service.ExecuteAsync("HELP TOOL",null,null,CancellationToken.None);
        var tool=Assert.Single(one.Help!);
        var culture=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
        try{Assert.Equal("TOOL BOX|CYLINDER|SPHERE|CONE|TORUS|WEDGE — 在视口中用鼠标创建实体。",CommandHelpText.Line(tool));}
        finally{CultureInfo.CurrentUICulture=culture;}
    }
}
