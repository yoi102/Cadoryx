using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

public sealed class PdmVaultMenuTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);

    [Fact] public void TheFileMenuOpensTheVault()
    {
        var item=Assert.Single(XDocument.Load(Source("Cadoryx.wpf/MainWindow.xaml")).Descendants(Presentation+"MenuItem"),m=>(string?)m.Attribute("Command")=="{Binding OpenVaultCommand}");
        Assert.Contains("LangKeys.Vault",(string?)item.Attribute("Header"));
        Assert.NotNull(typeof(MainWindowViewModel).GetProperty("OpenVaultCommand"));
    }

    [Theory][InlineData("Strings.resx")][InlineData("Strings.zh-CN.resx")][InlineData("Strings.ja-JP.resx")]
    public void EveryVaultTextIsInEveryLanguage(string file)
    {
        var keys=XDocument.Load(Source("Cadoryx.Lang/Strings/"+file)).Descendants("data").Where(d=>!string.IsNullOrWhiteSpace((string?)d.Element("value"))).Select(d=>(string)d.Attribute("name")!).ToHashSet();
        var used=System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Source("Cadoryx.ViewModels/PdmVaultViewModel.cs"))," *[LF]\\(\"(\\w+)\"").Select(m=>m.Groups[1].Value)
            .Concat(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Source("Cadoryx.wpf/Views/PdmVaultWindow.xaml")),@"LangKeys\.(\w+)").Select(m=>m.Groups[1].Value)).Distinct().ToArray();
        Assert.True(used.Length>50);Assert.Empty(used.Except(keys));
    }
}
