using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Xunit;

namespace Cadoryx.Tests;

[CollectionDefinition("Interface language",DisableParallelization=true)]
public sealed class InterfaceLanguageCollection;

/// <summary>
/// 2026-12-16: a step has its name in the user's language in the undo list and in the command log. The drawing commands, the external
/// parts and the assembly arrays showed theirs in English in a Chinese or Japanese window.
/// </summary>
[Collection("Interface language")]
public sealed partial class CommandStepNameTests
{
    [GeneratedRegex(@"[\u3040-\u30ff\u4e00-\u9fff]")] private static partial Regex Cjk();
    [GeneratedRegex(@"[A-Za-z]{3,}")] private static partial Regex EnglishWord();
    private static string Root([CallerFilePath] string source="")=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!,".."));

    private static T In<T>(string culture,Func<T> read)
    {
        var ui=CultureInfo.CurrentUICulture;var strings=Strings.Culture;
        try{CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(culture);Strings.Culture=null;return read();}
        finally{CultureInfo.CurrentUICulture=ui;Strings.Culture=strings;}
    }

    /// <summary>The name a factory gives its command, with every argument empty, or with every argument there.</summary>
    private static string? NameOf(MethodInfo factory,bool full)
    {
        try{return ((ICadDocumentCommand)factory.Invoke(null,[..factory.GetParameters().Select(p=>Argument(p.ParameterType,full))])!).Name;}
        // A factory that looks at what it is given refuses an empty one; what it is called is asked of the other ones.
        catch(TargetInvocationException){return null;}
    }
    private static object? Argument(Type type,bool full)
    {
        // A name the caller gives is already in the user's language; English words written around it are found all the same.
        if(type==typeof(string))return "名称";
        if(type==typeof(bool))return full;
        if(Nullable.GetUnderlyingType(type) is {} inner)return full?Activator.CreateInstance(inner):null;
        if(type.IsValueType)return Activator.CreateInstance(type);
        if(type.IsGenericType&&typeof(IEnumerable).IsAssignableFrom(type)&&type.GetGenericArguments() is [var item]&&type.IsAssignableFrom(item.MakeArrayType()))return Array.CreateInstance(item,0);
        return null;
    }
    private static MethodInfo[] Factories()=>[..typeof(DocumentEdits).Assembly.GetTypes().Where(t=>t is{IsAbstract:true,IsSealed:true})
        .SelectMany(t=>t.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.DeclaredOnly))
        .Where(m=>!m.IsGenericMethod&&typeof(ICadDocumentCommand).IsAssignableFrom(m.ReturnType))];

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    public void EveryStepIsNamedInTheUsersLanguage(string culture)
    {
        var english=new List<string>();int named=0;var drawings=new HashSet<string>();
        foreach(var factory in Factories())
            foreach(bool full in new[]{false,true})
            {
                if(In(culture,()=>NameOf(factory,full)) is not {} name)continue;
                named++;if(factory.DeclaringType!.Namespace==typeof(TechnicalDrawingCommands).Namespace)drawings.Add(factory.DeclaringType.Name+"."+factory.Name);
                if(!Cjk().IsMatch(name)||EnglishWord().IsMatch(name))english.Add(factory.DeclaringType.Name+"."+factory.Name+": "+name);
            }
        Assert.True(english.Count==0,string.Join(Environment.NewLine,english));
        Assert.True(named>=150,named.ToString(CultureInfo.InvariantCulture));
        // Every drawing command there is, but the two that look at the drawing they are given first.
        Assert.True(drawings.Count>=50,drawings.Count.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The commands that are classes of their own and take no name from their caller.</summary>
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    public void EveryCommandClassNamesItselfInTheUsersLanguage(string culture)
    {
        var english=new List<string>();int named=0;
        foreach(var type in typeof(DocumentEdits).Assembly.GetTypes().Where(t=>t is{IsClass:true,IsAbstract:false}&&typeof(ICadDocumentCommand).IsAssignableFrom(t)))
        {
            string? name;
            try{name=In(culture,()=>((ICadDocumentCommand)RuntimeHelpers.GetUninitializedObject(type)).Name);}
            catch(NullReferenceException){continue;} // the name of the command it carries out
            if(string.IsNullOrEmpty(name))continue;  // the name its caller gives it
            named++;
            if(!Cjk().IsMatch(name)||EnglishWord().IsMatch(name))english.Add(type.FullName+": "+name);
        }
        Assert.True(english.Count==0,string.Join(Environment.NewLine,english));
        Assert.True(named>=35,named.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>A step is not called the same for adding, changing and removing: the list tells what is taken back.</summary>
    [Fact]
    public void TheNameSaysWhatWasDone()
    {
        Guid sheet=Guid.NewGuid(),id=Guid.NewGuid();
        string[] Names(string culture)=>In(culture,()=>new[]
        {
            DrawingAnnotationCommands.PutDatum(sheet,null!).Name,DrawingAnnotationCommands.PutDatum(sheet,null!,true).Name,
            TechnicalDrawingCommands.AddDimension(sheet,null!).Name,TechnicalDrawingCommands.ReselectDimension(sheet,null!).Name,
            DrawingHoleTableCommands.Put(sheet,null!).Name,DrawingHoleTableCommands.Put(sheet,null!,true).Name,
            DrawingAnnotationCommands.SetPartsTable(sheet,new Point2d(1,2)).Name,DrawingAnnotationCommands.SetPartsTable(sheet,null).Name,
            DrawingTemplateCommands.PutField(sheet,null!).Name,DrawingTemplateCommands.PutField(sheet,null!,true).Name,
            TechnicalDrawingCommands.DeleteView(sheet,id).Name,ExternalPartCommands.Detach(default).Name,AssemblyRepetitionCommands.Detach(id).Name
        });
        Assert.Equal(["添加制造标注","编辑制造标注","添加图纸尺寸","重选图纸尺寸基准","添加孔表","编辑孔表","放置零件表","移除零件表",
            "添加图纸自定义栏位","编辑图纸自定义栏位","删除图纸视图","解除外部零件链接","解除装配实例阵列"],Names("zh-CN"));
        Assert.Equal(["Add manufacturing annotation","Edit manufacturing annotation","Add drawing dimension","Reselect drawing dimension","Add hole table",
            "Edit hole table","Place parts table","Remove parts table","Add custom drawing field","Edit custom drawing field","Delete drawing view",
            "Detach external part","Detach assembly array"],Names("en-US"));
        Assert.Equal(13,Names("ja-JP").Distinct().Count());
    }

    /// <summary>A gear is inserted under its name in the user's language; the part is called the same in every language.</summary>
    [Fact]
    public void AGearIsInsertedUnderItsNameInTheUsersLanguage()
    {
        string[] Names(string culture)=>In(culture,()=>new[]{StandardPartKind.SpurGear,StandardPartKind.Rack,StandardPartKind.HexBolt}
            .Select(kind=>new InsertStandardPartCommand(new(kind),RigidTransform3d.Identity).Name).ToArray());
        Assert.Equal(["直齿圆柱齿轮 m2 z20","齿条 m2 ×20","ISO 4017 M8×30"],Names("zh-CN"));
        Assert.Equal(["平歯車 m2 z20","ラック m2 ×20","ISO 4017 M8×30"],Names("ja-JP"));
        Assert.Equal(["Spur gear m2 z20","Gear rack m2 ×20","ISO 4017 M8×30"],Names("en-US"));
    }

    /// <summary>No command in the program is given an English name in the code itself, wherever it is made.</summary>
    [Fact]
    public void NoNameIsWrittenInTheCode()
    {
        var literal=LiteralName();var found=new List<string>();int files=0;
        foreach(var project in Directory.GetDirectories(Root(),"Cadoryx.*").Where(d=>!Path.GetFileName(d).StartsWith("Cadoryx.Tests",StringComparison.Ordinal)))
            foreach(var file in Directory.EnumerateFiles(project,"*.cs",SearchOption.AllDirectories))
            {
                var relative=Path.GetRelativePath(Root(),file).Replace('\\','/');
                // The programs that check the product make documents of their own.
                if(relative.Contains("/obj/")||relative.Contains("/bin/")||relative.Contains("/Diagnostics/"))continue;
                var text=File.ReadAllText(file);files++;
                if(!text.Contains("DocumentCommand",StringComparison.Ordinal))continue;
                foreach(Match match in literal.Matches(text))
                    found.Add(relative+":"+(text.AsSpan(0,match.Index).Count('\n')+1).ToString(CultureInfo.InvariantCulture)+": "+match.Value);
            }
        Assert.True(found.Count==0,string.Join(Environment.NewLine,found));
        Assert.True(files>500,files.ToString(CultureInfo.InvariantCulture));
        // What the expression is to find.
        Assert.Matches(literal,"new EditDocumentCommand(\"Add sheet note\",document=>");
        Assert.Matches(literal,"new EditDocumentCommand(replace?\"Edit bend table\":\"Add bend table\",document=>");
        Assert.Matches(literal,"new EditDocumentCommand(\r\n        \"Add sheet note\",document=>");
        Assert.Matches(literal,"public string Name=>\"Create drawing view\";");
        Assert.Matches(literal,"public string Name=>remove?\"Delete\":\"Edit\";");
        Assert.Matches(literal,"public string Name => \"Model \"+action;");
        Assert.DoesNotMatch(literal,"new EditDocumentCommand(CommandText.Of(\"DrawingAddNoteStep\",\"Add sheet note\"),document=>");
    }
    [GeneratedRegex("""(?:new\s+EditDocumentCommand\s*\(|\bstring\s+Name\s*=>)\s*(?:[\w.!]+\s*\?\s*)?\$?"[^"]*""")] private static partial Regex LiteralName();
}
