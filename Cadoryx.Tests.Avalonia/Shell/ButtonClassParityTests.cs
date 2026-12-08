using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// 2026-12-08: every button an Avalonia view declares has the look its WPF counterpart has. In the WPF interface a plain button is Material
/// Design's filled one (its implicit Button style) and some views make the outlined PanelSecondaryButton the style of all their buttons;
/// here a plain button is Fluent's grey one, and a style for every Button would also reach the buttons inside other controls' templates, so
/// each button names a class (Themes/Panels.axaml). 236 buttons were still Fluent grey. Each Avalonia view's buttons are paired with those of
/// its WPF view (Cadoryx.wpf/Views, the same name) by what they run (automation id, name, command, click handler, then their text), and the
/// look of the WPF one (its style, through the styles it is based on, or the view's implicit button style) must be the look of the class.
/// </summary>
public sealed class ButtonClassParityTests
{
    private static readonly XNamespace Wpf="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Ava="https://github.com/avaloniaui";
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";

    private sealed record ButtonOf(string File,int Line,ButtonLook Look,string[] Keys,string Text);

    private static string? Attribute(XElement element,string name)=>
        element.Attributes().FirstOrDefault(a=>a.Name.LocalName==name&&(a.Name.Namespace==XNamespace.None||a.Name.Namespace==X))?.Value;
    private static string? KeyOf(string? reference)
    {
        if(reference is null)return null;
        if(Regex.IsMatch(reference,@"\{x:Type (\w+:)?(Button|ButtonBase)\}"))return "{x:Type Button}";
        var match=Regex.Match(reference,@"^\{(StaticResource|DynamicResource) ([\w.]+)\}$");
        return match.Success?match.Groups[2].Value:null;
    }

    /// <summary>What a button runs and says, normalized so that the two interfaces' spellings meet.</summary>
    private static string[] KeysOf(XElement button)
    {
        var keys=new List<string>();
        if(Attribute(button,"AutomationProperties.AutomationId") is {} id)keys.Add("A:"+id);
        if((Attribute(button,"Name")) is {} name)keys.Add("N:"+name);
        if(Attribute(button,"Command") is {} command&&Regex.Matches(command,@"(\w+Command)\b") is {Count:>0} commands)
            keys.Add("C:"+commands[^1].Groups[1].Value);
        if(Attribute(button,"Click") is {} click)keys.Add("K:"+click);
        if(Attribute(button,"Content") is {} content)
        {
            var text=Regex.Match(content,@"LangKeys\.(\w+)") is {Success:true} lang?"T:"+lang.Groups[1].Value
                :Regex.Match(content,@"^\{Binding (\w+)") is {Success:true} bound?"B:"+bound.Groups[1].Value:"S:"+content;
            keys.Add(text);
        }
        if(Attribute(button,"IsCancel")=="True")keys.Add("IsCancel");
        return [..keys];
    }

    /// <summary>The keyed Button styles of a WPF file and what each is based on.</summary>
    private static Dictionary<string,string?> StylesOf(XDocument document)=>
        document.Descendants(Wpf+"Style").Where(s=>Attribute(s,"Key") is not null&&Attribute(s,"TargetType") is {} type&&type.Contains("Button"))
            .GroupBy(s=>Attribute(s,"Key")!).ToDictionary(g=>g.Key,g=>KeyOf(Attribute(g.First(),"BasedOn")));

    private static ButtonLook Resolve(string? key,IReadOnlyDictionary<string,string?> styles,int depth=0)=>key switch
    {
        null or "{x:Type Button}" or "MaterialDesignRaisedButton"=>ButtonLook.Filled,
        "MaterialDesignOutlinedButton"=>ButtonLook.Outlined,
        "MaterialDesignFlatButton"=>ButtonLook.Flat,
        "MaterialDesignFlatSecondaryButton"=>ButtonLook.FlatSecondary,
        "MaterialDesignToolButton"=>ButtonLook.Tool,
        _ when depth<8&&styles.TryGetValue(key,out var basedOn)&&basedOn is not null=>Resolve(basedOn,styles,depth+1),
        _=>ButtonLook.Other,
    };

    private static List<ButtonOf> WpfButtons(string path,IReadOnlyDictionary<string,string?> appStyles)
    {
        var document=XDocument.Load(path,LoadOptions.SetLineInfo);
        var styles=new Dictionary<string,string?>(appStyles);
        foreach(var (key,basedOn) in StylesOf(document))styles[key]=basedOn;
        // A view's implicit Button style: a Style without a key in its resources (not a button's own Button.Style).
        var implicitStyle=document.Descendants(Wpf+"Style").FirstOrDefault(s=>Attribute(s,"Key") is null&&s.Parent?.Name.LocalName.EndsWith(".Resources")==true
            &&Attribute(s,"TargetType") is "Button" or "{x:Type Button}");
        string? implicitKey=implicitStyle is null?null:KeyOf(Attribute(implicitStyle,"BasedOn"))??"<own>";
        var buttons=new List<ButtonOf>();
        foreach(var button in document.Descendants(Wpf+"Button"))
        {
            ButtonLook look;
            var own=button.Element(Wpf+"Button.Style")?.Element(Wpf+"Style");
            if(KeyOf(Attribute(button,"Style")) is {} key)look=Resolve(key,styles);
            else if(own is not null)look=Resolve(KeyOf(Attribute(own,"BasedOn"))??"<own>",styles);
            else if(button.Ancestors().Any(a=>a.Name.LocalName is "WindowCommands" or "ToolBar"))look=ButtonLook.Other;
            else look=implicitKey is null?ButtonLook.Filled:Resolve(implicitKey,styles);
            buttons.Add(new(path,((IXmlLineInfo)button).LineNumber,look,KeysOf(button),button.ToString().Split('\n')[0].Trim()));
        }
        return buttons;
    }

    private static List<ButtonOf> AvaloniaButtons(string path)
    {
        var document=XDocument.Load(path,LoadOptions.SetLineInfo);
        return document.Descendants(Ava+"Button").Select(b=>new ButtonOf(path,((IXmlLineInfo)b).LineNumber,
            ButtonLooks.Of((Attribute(b,"Classes")??"").Split(' ',StringSplitOptions.RemoveEmptyEntries)),KeysOf(b),b.ToString().Split('\n')[0].Trim())).ToList();
    }

    /// <summary>Pairs each Avalonia button with the first WPF button of its view not yet paired that runs the same (then says the same).</summary>
    private static List<(ButtonOf Avalonia,ButtonOf? Wpf)> Pair(List<ButtonOf> avalonia,List<ButtonOf> wpf)
    {
        var used=new HashSet<ButtonOf>(ReferenceEqualityComparer.Instance);
        var pairs=avalonia.Select(a=>(Avalonia:a,Wpf:(ButtonOf?)null)).ToList();
        foreach(var kinds in new[]{new[]{"A:","N:","C:","K:"},new[]{"T:","B:","S:"},new[]{"IsCancel"}})
            for(int i=0;i<pairs.Count;i++)
            {
                if(pairs[i].Wpf is not null)continue;
                var keys=pairs[i].Avalonia.Keys.Where(k=>kinds.Any(k.StartsWith)).ToArray();
                var match=wpf.FirstOrDefault(w=>!used.Contains(w)&&w.Keys.Intersect(keys).Any());
                if(match is null)continue;
                used.Add(match);pairs[i]=(pairs[i].Avalonia,match);
            }
        return pairs;
    }

    [Fact]
    public void EveryButtonOfTheViewsHasTheLookOfItsWpfCounterpart()
    {
        var repository=ShellUi.Repository();
        var avaloniaRoot=Path.Combine(repository,"Cadoryx.Avalonia");
        var appStyles=StylesOf(XDocument.Load(Path.Combine(repository,"Cadoryx.wpf","App.xaml")));
        var files=Directory.EnumerateFiles(Path.Combine(avaloniaRoot,"Views"),"*.axaml",SearchOption.AllDirectories).Append(Path.Combine(avaloniaRoot,"MainWindow.axaml"));
        var wrong=new List<string>();var unpaired=new List<string>();
        int paired=0,looks=0;
        foreach(var file in files)
        {
            var relative=Path.GetRelativePath(avaloniaRoot,file);
            var wpfFile=Path.Combine(repository,"Cadoryx.wpf",Path.ChangeExtension(relative,".xaml"));
            var avalonia=AvaloniaButtons(file);
            if(avalonia.Count==0)continue;
            Assert.True(File.Exists(wpfFile),"No WPF view for "+relative);
            foreach(var (a,w) in Pair(avalonia,WpfButtons(wpfFile,appStyles)))
            {
                string where=$"{relative}:{a.Line}";
                if(w is null){unpaired.Add($"{where} {a.Text}");continue;}
                paired++;
                if(w.Look is ButtonLook.Other){if(a.Look!=ButtonLook.Plain&&a.Look!=ButtonLook.Tool)wrong.Add($"{where}: WPF {w.Look} (line {w.Line}), here {a.Look}");continue;}
                looks++;
                if(a.Look!=w.Look)wrong.Add($"{where}: WPF {w.Look} (line {w.Line}), here {a.Look}: {a.Text}");
            }
        }
        Assert.True(wrong.Count==0,"Buttons whose class is not the look of their WPF counterpart:\n"+string.Join("\n",wrong));
        Assert.True(unpaired.Count==0,"Buttons without a WPF counterpart:\n"+string.Join("\n",unpaired));
        // Not a vacuous pairing: the views' 461 buttons, all but the main window's icon with a look of WPF's.
        Assert.True(paired>=455&&looks>=450,$"{paired} paired, {looks} with a look");
    }
}
