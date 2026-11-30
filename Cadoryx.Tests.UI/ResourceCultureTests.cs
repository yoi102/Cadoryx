using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Every interface text is read in the language chosen in the settings (Strings.Culture). A lookup without it follows the
/// calling thread's culture instead, which on 2026-11-30 left 46 labels (document settings, local features, standard parts,
/// weldments, sheet metal, history diagnostics and others) in English beside Chinese ones.
/// </summary>
public sealed class ResourceCultureTests
{
    private static string Root([CallerFilePath] string source="")=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!,".."));
    private static readonly Regex Lookup=new(@"ResourceManager\.GetString\((?<a>(?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)",RegexOptions.Compiled);

    [Fact]
    public void EveryResourceLookupInTheApplicationNamesTheInterfaceCulture()
    {
        var root=Root();
        var missing=Directory.EnumerateFiles(root,"*.cs",SearchOption.AllDirectories)
            .Where(f=>!Regex.IsMatch(Path.GetRelativePath(root,f),@"(^|[\\/])(bin|obj|\.local|artifacts|Cadoryx\.Tests[^\\/]*|tools)[\\/]")&&!f.EndsWith(".Designer.cs"))
            .SelectMany(f=>File.ReadLines(f).Select((line,i)=>(File:f,Line:i+1,Text:line)))
            .SelectMany(l=>Lookup.Matches(l.Text).Select(m=>(l.File,l.Line,Argument:m.Groups["a"].Value)))
            // A culture is passed as the second argument, outside any nested call.
            .Where(m=>Depth0Commas(m.Argument)==0)
            .Select(m=>$"{Path.GetRelativePath(root,m.File)}:{m.Line}: GetString({m.Argument})").ToList();
        Assert.True(missing.Count==0,"Resource lookups without the interface culture:\n"+string.Join("\n",missing));
    }

    private static int Depth0Commas(string text)
    {
        int depth=0,commas=0;bool quoted=false;
        foreach(var c in text)
        {
            if(c=='"')quoted=!quoted;
            else if(quoted)continue;
            else if(c is '(' or '{' or '[')depth++;
            else if(c is ')' or '}' or ']')depth--;
            else if(c==','&&depth==0)commas++;
        }
        return commas;
    }
}
