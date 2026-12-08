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
        // Not a vacuous pairing: the views' 447 buttons (2026-12-09: the drawing window's Apply and move buttons are gone, D3), all but the
        // main window's icon with a look of WPF's.
        Assert.True(paired>=441&&looks>=436,$"{paired} paired, {looks} with a look");
    }

    // ---- Sizes -------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The sizes compared: what makes a button as tall and as wide as its WPF counterpart, the room around it, where it and its content stand
    /// in its room (WPF's button stretches, Fluent's stands left and in the middle) and its corners (Material Design's ButtonAssist.CornerRadius).
    /// </summary>
    private static readonly string[] SizeProperties=["Height","MinHeight","Width","MinWidth","Padding","Margin","HorizontalAlignment","VerticalAlignment","HorizontalContentAlignment","VerticalContentAlignment","CornerRadius"];
    private static readonly IReadOnlyDictionary<string,string> Unset=new Dictionary<string,string>{["Height"]="NaN",["MinHeight"]="0",["Width"]="NaN",["MinWidth"]="0"};
    /// <summary>
    /// Material Design 5.4.0's button styles as WPF resolves them (.local/evidence/avalonia-buttonsize-20261208/tools/mdshadow.ps1): the raised,
    /// flat, outlined and flat secondary ones 32 high with 16,4 inside; the tool button 4 all round; corners of 2; WPF's button stretched.
    /// </summary>
    private static readonly IReadOnlyDictionary<string,IReadOnlyDictionary<string,string>> MaterialDesignSizes=new Dictionary<string,IReadOnlyDictionary<string,string>>
    {
        ["{x:Type Button}"]=new Dictionary<string,string>{["Height"]="32",["Padding"]="16,4,16,4",["CornerRadius"]="2,2,2,2",["HorizontalAlignment"]="Stretch",["VerticalAlignment"]="Stretch",["HorizontalContentAlignment"]="Center",["VerticalContentAlignment"]="Center"},
        ["MaterialDesignRaisedButton"]=new Dictionary<string,string>{["Height"]="32",["Padding"]="16,4,16,4",["CornerRadius"]="2,2,2,2",["HorizontalAlignment"]="Stretch",["VerticalAlignment"]="Stretch",["HorizontalContentAlignment"]="Center",["VerticalContentAlignment"]="Center"},
        ["MaterialDesignFlatButton"]=new Dictionary<string,string>{["Height"]="32",["Padding"]="16,4,16,4",["CornerRadius"]="2,2,2,2",["HorizontalAlignment"]="Stretch",["VerticalAlignment"]="Stretch",["HorizontalContentAlignment"]="Center",["VerticalContentAlignment"]="Center"},
        ["MaterialDesignOutlinedButton"]=new Dictionary<string,string>{["Height"]="32",["Padding"]="16,4,16,4",["CornerRadius"]="2,2,2,2",["HorizontalAlignment"]="Stretch",["VerticalAlignment"]="Stretch",["HorizontalContentAlignment"]="Center",["VerticalContentAlignment"]="Center"},
        ["MaterialDesignFlatSecondaryButton"]=new Dictionary<string,string>{["Height"]="32",["Padding"]="16,4,16,4",["CornerRadius"]="2,2,2,2",["HorizontalAlignment"]="Stretch",["VerticalAlignment"]="Stretch",["HorizontalContentAlignment"]="Center",["VerticalContentAlignment"]="Center"},
        ["MaterialDesignToolButton"]=new Dictionary<string,string>{["Height"]="32",["Padding"]="4,4,4,4",["CornerRadius"]="2,2,2,2",["HorizontalAlignment"]="Stretch",["VerticalAlignment"]="Stretch",["HorizontalContentAlignment"]="Center",["VerticalContentAlignment"]="Center"},
    };
    /// <summary>Fluent's button (Avalonia 12): its padding is ButtonPadding, 8,5,8,6, its corners ControlCornerRadius, 3, left and in the middle, its content stretched both ways
    /// (LightThemeLookTests checks these).</summary>
    private static readonly IReadOnlyDictionary<string,string> FluentSizes=new Dictionary<string,string>
        {["Padding"]="8,5,8,6",["CornerRadius"]="3,3,3,3",["HorizontalAlignment"]="Left",["VerticalAlignment"]="Center",["HorizontalContentAlignment"]="Stretch",["VerticalContentAlignment"]="Stretch"};

    /// <summary>The compared property an attribute or a setter names: Material Design's ButtonAssist.CornerRadius is the corners.</summary>
    private static string PropertyOf(string name)
    {
        name=name[(name.IndexOf(':')+1)..];
        return name=="ButtonAssist.CornerRadius"?"CornerRadius":name;
    }

    private static string? Normalize(string property,string value)
    {
        value=value.Trim();
        if(value.StartsWith('{'))return null;
        if(property.EndsWith("Alignment",StringComparison.Ordinal))return value;
        if(property is "Padding" or "Margin" or "CornerRadius")
        {
            var parts=value.Split([',',' '],StringSplitOptions.RemoveEmptyEntries).Select(p=>double.Parse(p,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            double[] all=parts.Length switch{1=>[parts[0],parts[0],parts[0],parts[0]],2=>[parts[0],parts[1],parts[0],parts[1]],4=>parts,_=>throw new FormatException(value)};
            return string.Join(",",all.Select(p=>p.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        return value is "Auto" or "NaN"?"NaN":double.Parse(value,System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The compared sizes a style's own setters give (not its triggers').</summary>
    private static Dictionary<string,string> SettersOf(XElement style,XNamespace ns)
    {
        var sizes=new Dictionary<string,string>();
        foreach(var setter in style.Elements(ns+"Setter"))
            if(Attribute(setter,"Property") is {} name&&PropertyOf(name) is var property&&SizeProperties.Contains(property)&&Attribute(setter,"Value") is {} value&&Normalize(property,value) is {} size)
                sizes[property]=size;
        return sizes;
    }

    private sealed record WpfStyle(string? BasedOn,Dictionary<string,string> Setters);

    private static Dictionary<string,WpfStyle> SizeStylesOf(XDocument document)=>
        document.Descendants(Wpf+"Style").Where(s=>Attribute(s,"Key") is not null&&Attribute(s,"TargetType") is {} type&&type.Contains("Button"))
            .GroupBy(s=>Attribute(s,"Key")!).ToDictionary(g=>g.Key,g=>new WpfStyle(KeyOf(Attribute(g.First(),"BasedOn")),SettersOf(g.First(),Wpf)));

    /// <summary>The sizes a WPF style gives, through the styles it is based on down to Material Design's; null for a style of its own.</summary>
    private static Dictionary<string,string>? SizesOf(string? key,IReadOnlyDictionary<string,WpfStyle> styles,int depth=0)
    {
        key??="{x:Type Button}";
        if(MaterialDesignSizes.TryGetValue(key,out var md))return new(md);
        if(depth>=8||!styles.TryGetValue(key,out var style))return null;
        var sizes=style.BasedOn is null?null:SizesOf(style.BasedOn,styles,depth+1);
        if(sizes is null)return null;
        foreach(var (property,value) in style.Setters)sizes[property]=value;
        return sizes;
    }

    private sealed record Sized(int Line,string[] Keys,Dictionary<string,string>? Sizes,HashSet<string> Bound);

    private static Dictionary<string,string> Own(XElement button,HashSet<string> bound)
    {
        var sizes=new Dictionary<string,string>();
        foreach(var attribute in button.Attributes())
            if(PropertyOf(attribute.Name.LocalName) is var property&&SizeProperties.Contains(property)&&(attribute.Name.Namespace==XNamespace.None||property=="CornerRadius"))
            {if(Normalize(property,attribute.Value) is {} size)sizes[property]=size;else bound.Add(property);}
        return sizes;
    }

    private static List<Sized> WpfSizes(string path,IReadOnlyDictionary<string,WpfStyle> appStyles)
    {
        var document=XDocument.Load(path,LoadOptions.SetLineInfo);
        var styles=new Dictionary<string,WpfStyle>(appStyles);
        foreach(var (key,style) in SizeStylesOf(document))styles[key]=style;
        var implicitStyle=document.Descendants(Wpf+"Style").FirstOrDefault(s=>Attribute(s,"Key") is null&&s.Parent?.Name.LocalName.EndsWith(".Resources")==true
            &&Attribute(s,"TargetType") is "Button" or "{x:Type Button}");
        var list=new List<Sized>();
        foreach(var button in document.Descendants(Wpf+"Button"))
        {
            Dictionary<string,string>? sizes;
            var own=button.Element(Wpf+"Button.Style")?.Element(Wpf+"Style");
            if(KeyOf(Attribute(button,"Style")) is {} key)sizes=SizesOf(key,styles);
            else if(own is not null)sizes=Apply(SizesOf(KeyOf(Attribute(own,"BasedOn"))??"<own>",styles),SettersOf(own,Wpf));
            else if(button.Ancestors().Any(a=>a.Name.LocalName is "WindowCommands" or "ToolBar"))sizes=null;
            else if(implicitStyle is not null)sizes=Apply(SizesOf(KeyOf(Attribute(implicitStyle,"BasedOn"))??"<own>",styles),SettersOf(implicitStyle,Wpf));
            else sizes=SizesOf(null,styles);
            var bound=new HashSet<string>();
            sizes=Apply(sizes,Own(button,bound));
            list.Add(new(((IXmlLineInfo)button).LineNumber,KeysOf(button),sizes,bound));
        }
        return list;
    }

    private static Dictionary<string,string>? Apply(Dictionary<string,string>? sizes,Dictionary<string,string> over)
    {
        if(sizes is null)return null;
        foreach(var (property,value) in over)sizes[property]=value;
        return sizes;
    }

    /// <summary>A style of a view or of Themes/Panels.axaml for buttons of some classes: "Button.A, Button.B.C", nothing more.</summary>
    private sealed record AvaloniaStyle(string[][] Classes,Dictionary<string,string> Setters);

    private static readonly Regex SimpleButtonSelector=new(@"^Button((?:\.[A-Za-z_]\w*)+)$",RegexOptions.CultureInvariant);

    /// <summary>
    /// The styles for buttons of some classes that set a compared size, in their order; <paramref name="other"/> collects the selectors that
    /// may reach a button but are not of that kind and set a compared size.
    /// </summary>
    private static List<AvaloniaStyle> AvaloniaStylesOf(XDocument document,List<string> other)
    {
        var styles=new List<AvaloniaStyle>();
        foreach(var style in document.Descendants(Ava+"Style"))
        {
            if(Attribute(style,"Selector") is not {} selector)continue;
            var setters=SettersOf(style,Ava);
            if(setters.Count==0)continue;
            var parts=selector.Split(',').Select(p=>p.Trim()).ToArray();
            var simple=parts.Select(p=>SimpleButtonSelector.Match(p)).ToArray();
            if(simple.All(m=>m.Success))
                styles.Add(new([..simple.Select(m=>m.Groups[1].Value.Split('.',StringSplitOptions.RemoveEmptyEntries))],setters));
            else if(Regex.IsMatch(selector,@"(^|[\s>,(])Button\b|:is\(Button\)"))other.Add(selector);
        }
        return styles;
    }

    private static Dictionary<string,string> Resolve(IEnumerable<AvaloniaStyle> styles,string[] classes,Dictionary<string,string> sizes)
    {
        foreach(var style in styles)
            if(style.Classes.Any(set=>set.All(classes.Contains)))
                foreach(var (property,value) in style.Setters)sizes[property]=value;
        return sizes;
    }

    /// <summary>
    /// 2026-12-08: every button an Avalonia view declares is as tall and as wide as its WPF counterpart and has the same room around it: its
    /// height, least height, width, least width, padding and margin, as its own attributes, its view's styles and its class
    /// (Themes/Panels.axaml) give them, are those its WPF counterpart's attributes, styles and Material Design's style give it. Before, the
    /// filled and flat buttons had Fluent's padding (8,5,8,6) and no height; Material Design's are 32 high with 16,4 inside. The ribbon's buttons are sized by its own pseudo-classes
    /// (MainRibbonView.axaml) and are left out, as are buttons of a style of their own in the WPF interface (window commands, tool bars).
    /// WPF's panels have no spacing: the room between buttons is their margins, so a button here does not stand in a panel with spacing.
    /// </summary>
    [Fact]
    public void EveryButtonOfTheViewsHasTheSizeOfItsWpfCounterpart()
    {
        var repository=ShellUi.Repository();
        var avaloniaRoot=Path.Combine(repository,"Cadoryx.Avalonia");
        var appStyles=SizeStylesOf(XDocument.Load(Path.Combine(repository,"Cadoryx.wpf","App.xaml")));
        var themeOther=new List<string>();
        var theme=AvaloniaStylesOf(XDocument.Load(Path.Combine(avaloniaRoot,"Themes","Panels.axaml")),themeOther);
        Assert.True(themeOther.Count==0,"Button styles of Themes/Panels.axaml that this test cannot follow: "+string.Join("; ",themeOther));
        var files=Directory.EnumerateFiles(Path.Combine(avaloniaRoot,"Views"),"*.axaml",SearchOption.AllDirectories).Append(Path.Combine(avaloniaRoot,"MainWindow.axaml"));
        var wrong=new List<string>();var unfollowed=new List<string>();
        int compared=0,values=0;
        foreach(var file in files)
        {
            var relative=Path.GetRelativePath(avaloniaRoot,file);
            var document=XDocument.Load(file,LoadOptions.SetLineInfo);
            var buttons=document.Descendants(Ava+"Button").ToList();
            if(buttons.Count==0)continue;
            var other=new List<string>();
            var styles=AvaloniaStylesOf(document,other);
            if(relative==Path.Combine("Views","MainRibbonView.axaml"))continue;
            if(other.Count>0){unfollowed.Add(relative+": "+string.Join("; ",other));continue;}
            var wpf=WpfSizes(Path.Combine(repository,"Cadoryx.wpf",Path.ChangeExtension(relative,".xaml")),appStyles);
            var avalonia=buttons.Select(b=>new ButtonOf(file,((IXmlLineInfo)b).LineNumber,ButtonLook.Plain,KeysOf(b),b.ToString().Split('\n')[0].Trim())).ToList();
            var counterparts=new Dictionary<ButtonOf,Sized>(ReferenceEqualityComparer.Instance);
            var wpfButtons=wpf.Select(sized=>new ButtonOf("",sized.Line,ButtonLook.Plain,sized.Keys,"")).ToList();
            for(int i=0;i<wpf.Count;i++)counterparts[wpfButtons[i]]=wpf[i];
            var pairs=Pair(avalonia,wpfButtons);
            for(int i=0;i<pairs.Count;i++)
            {
                var (a,w)=pairs[i];
                if(w is null||counterparts[w].Sizes is not {} expected)continue;
                var element=buttons[i];
                var classes=(Attribute(element,"Classes")??"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
                var bound=new HashSet<string>(counterparts[w].Bound);
                var own=Own(element,bound);
                var sizes=Resolve(styles,classes,Resolve(theme,classes,new(FluentSizes)));
                foreach(var (property,value) in own)sizes[property]=value;
                compared++;
                if(element.Parent is {} parent&&new[]{"Spacing","ItemSpacing","LineSpacing","ColumnSpacing","RowSpacing"}.Select(s=>Attribute(parent,s)).FirstOrDefault(s=>s is not null&&s!="0") is {} spacing)
                    wrong.Add($"{relative}:{a.Line} the spacing {spacing} of its {parent.Name.LocalName}: WPF gives margins (line {w.Line}): {a.Text}");
                foreach(var property in SizeProperties)
                {
                    if(bound.Contains(property))continue;
                    values++;
                    string here=sizes.TryGetValue(property,out var h)?h:Unset.GetValueOrDefault(property,"0,0,0,0");
                    string there=expected.TryGetValue(property,out var t)?t:Unset.GetValueOrDefault(property,"0,0,0,0");
                    if(here!=there)wrong.Add($"{relative}:{a.Line} {property}: WPF {there} (line {w.Line}), here {here}: {a.Text}");
                }
            }
        }
        Assert.True(unfollowed.Count==0,"Button styles this test cannot follow:\n"+string.Join("\n",unfollowed));
        Assert.True(wrong.Count==0,$"{wrong.Count} button sizes that are not their WPF counterpart's:\n"+string.Join("\n",wrong));
        Assert.True(compared>=400&&values>=2000,$"{compared} buttons, {values} sizes compared");
    }
}
