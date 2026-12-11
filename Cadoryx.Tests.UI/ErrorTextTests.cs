using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The error texts of Cadoryx.Lang/Errors: each area has the same keys in English, Chinese and Japanese, every key carries its
/// area, the translations use the same placeholders as the English format, and every key the code raises exists.
/// </summary>
public sealed partial class ErrorTextTests
{
    private static readonly string[] Areas=["Db","Kernel","IO","Commands","Ui"];
    private static readonly string[] Cultures=["","zh-CN","ja-JP"];
    private static string Root([CallerFilePath] string source="")=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!,".."));

    private static Dictionary<string,string> Texts(string area,string culture)
    {
        string file=Path.Combine(Root(),"Cadoryx.Lang","Errors","Errors"+area+(culture.Length>0?"."+culture:"")+".resx");
        return XDocument.Load(file).Root!.Elements("data").ToDictionary(d=>(string)d.Attribute("name")!,d=>(string?)d.Element("value")??"");
    }
    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")] private static partial Regex Placeholder();
    private static string[] Placeholders(string text)=>Placeholder().Matches(text).Select(m=>m.Groups[1].Value).Distinct().Order().ToArray();

    public static TheoryData<string> AreaData()=>[.. Areas];

    [Theory][MemberData(nameof(AreaData))]
    public void EveryAreaHasTheSameKeysAndPlaceholdersInEveryLanguage(string area)
    {
        var english=Texts(area,"");
        Assert.All(english.Keys,key=>Assert.StartsWith(area+".",key,StringComparison.Ordinal));
        foreach(var culture in Cultures.Skip(1))
        {
            var translated=Texts(area,culture);
            Assert.Equal(english.Keys.Order(),translated.Keys.Order());
            var wrong=english.Where(e=>!Placeholders(e.Value).SequenceEqual(Placeholders(translated[e.Key]))||translated[e.Key].Trim().Length==0).Select(e=>e.Key).ToArray();
            Assert.True(wrong.Length==0,$"{area} {culture}: placeholders differ or text empty for "+string.Join(", ",wrong.Take(20)));
        }
    }

    [GeneratedRegex(@"(?:CadMessage\.Failure|new\s+CadMessage)\(\s*""((?:Db|Kernel|IO|Commands|Ui)\.[A-Za-z0-9_.]+)""")] private static partial Regex RaisedKey();

    internal static IEnumerable<string> EnumerateApplicationSourceFiles(string root)
    {
        var pending=new Stack<string>();
        pending.Push(root);
        while(pending.Count>0)
        {
            var current=pending.Pop();
            foreach(var file in Directory.EnumerateFiles(current,"*.cs"))
                yield return file;
            foreach(var dir in Directory.EnumerateDirectories(current))
            {
                var name=Path.GetFileName(dir);
                if(name is "bin" or "obj" or ".git" or ".claude" or ".local" or "artifacts" or "integrations" or "tools" or "TestResults"
                   ||name.StartsWith("Cadoryx.Tests",StringComparison.Ordinal))
                    continue;
                pending.Push(dir);
            }
        }
    }

    [Fact]
    public void EveryErrorKeyTheCodeRaisesHasItsText()
    {
        var known=Areas.SelectMany(a=>Texts(a,"").Keys).ToHashSet(StringComparer.Ordinal);
        var missing=EnumerateApplicationSourceFiles(Root())
            .SelectMany(f=>RaisedKey().Matches(File.ReadAllText(f)).Select(m=>(File:Path.GetRelativePath(Root(),f),Key:m.Groups[1].Value)))
            .Where(x=>!known.Contains(x.Key)).Select(x=>x.File+": "+x.Key).Distinct().ToArray();
        Assert.True(missing.Length==0,"Error keys without a text:\n"+string.Join("\n",missing.Take(40)));
    }
}
