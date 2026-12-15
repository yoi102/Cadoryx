using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Avalonia.Data;
using Cadoryx.Ava.Converters;
using Cadoryx.Db;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// 2026-12-16: a drop-down list does not write "nothing chosen" to its view model. Avalonia's list clears its SelectedValue whenever it
/// gets its items (its window or panel is made, another document is shown in the panel, the view model makes the list again), and a two-way
/// binding wrote that as null before the value came back. Found by hand in the published application as the full-round editor that
/// followed every new fillet of edges; the same write set an extrusion's draft angle and thin wall back to 0 when its result was chosen,
/// took the target part and the layer of new bodies from a document that was not shown for a moment
/// (<see cref="Panels.PartBasicsPanelTests"/>) and took the copied face from a sweep that was opened again
/// (<see cref="EditorsB.PreviewedEditorTests"/>). <see cref="ListValueConverter.Chosen"/> on the binding keeps the null from the view model.
/// A list bound by its row (SelectedItem) lets go of the row when it gets other rows; where the rows are the shown document's, that was
/// written to the document shown before, whose tool lost its sketch profile, so those bindings have the converter too.
/// </summary>
public sealed class ListValueBindingTests
{
    private const string Converter="Converter={x:Static cv:ListValueConverter.Chosen}";
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";

    private static IEnumerable<(string Name,string Text)> Views()
    {
        var root=Path.Combine(ShellUi.Repository(),"Cadoryx.Avalonia");
        foreach(var file in Directory.EnumerateFiles(root,"*.axaml",SearchOption.AllDirectories))
        {
            var relative=Path.GetRelativePath(root,file).Replace('\\','/');
            if(relative.StartsWith("bin/",StringComparison.Ordinal)||relative.StartsWith("obj/",StringComparison.Ordinal))continue;
            yield return(relative,File.ReadAllText(file));
        }
    }

    [Fact]
    public void EverySelectedValueBindingOfTheViewsKeepsNothingChosenFromItsViewModel()
    {
        var without=new List<string>();int bindings=0,files=0,rows=0;
        foreach(var (view,text) in Views())
        {
            // The attribute, on however many lines its value is written.
            var found=Regex.Matches(text,@"\bSelectedValue\s*=\s*""([^""]*)""");
            if(found.Count>0)files++;
            foreach(Match match in found)
            {
                bindings++;
                if(match.Groups[1].Value.Contains(Converter,StringComparison.Ordinal))continue;
                int line=text.AsSpan(0,match.Index).Count('\n')+1;
                without.Add($"{view}:{line}: {match.Value}");
            }
            // The row of a list whose rows are the shown document's (the Properties panel's tool form, bound through Document).
            foreach(Match match in Regex.Matches(text,@"\bSelectedItem\s*=\s*""(\{Binding\s+Document\.[^""]*)"""))
            {
                rows++;
                if(match.Groups[1].Value.Contains(Converter,StringComparison.Ordinal))continue;
                int line=text.AsSpan(0,match.Index).Count('\n')+1;
                without.Add($"{view}:{line}: {match.Value}");
            }
            // The element form would bind without the scan seeing it.
            Assert.DoesNotContain(".SelectedValue>",text);Assert.DoesNotContain(".SelectedItem>",text);
        }
        // The profile, the extrusion's datum plane, the revolve axis, the helix's plane and the spring's profile.
        Assert.True(rows>=5,$"Only {rows} SelectedItem bindings through Document were found.");
        // 85 bindings in 27 views when this was written: the scan reads the views it is meant to read.
        Assert.True(bindings>=85&&files>=27,$"Only {bindings} SelectedValue bindings in {files} views were found.");
        Assert.True(without.Count==0,$"These lists write \"nothing chosen\" to their view models as null; add {Converter} to the binding:\n"+string.Join("\n",without));
    }

    /// <summary>
    /// A row whose value is null ("none", "along the normals") cannot be chosen in a list bound by its value: the converter takes its null for
    /// nothing chosen. Such a list is bound by its row, as the sweep's surface and the way faces are moved are (SupportKindChoice, MoveKindChoice).
    /// </summary>
    [Fact]
    public void NoListBoundByItsValueHasARowWithoutOne()
    {
        var rowsWithout=new List<string>();int lists=0,optional=0;
        foreach(var (view,text) in Views())
            foreach(var list in XDocument.Parse(text,LoadOptions.SetLineInfo).Descendants().Where(e=>e.Attribute("SelectedValue") is not null))
            {
                lists++;
                var at=$"{view}:{((IXmlLineInfo)list).LineNumber}: {list.Attribute("SelectedValue")!.Value}";
                // A property that always has a value has no row for null either.
                if(!MayBeNull(Bound(list,"SelectedValue",at)))continue;
                optional++;
                var items=Bound(list,"ItemsSource",at).PropertyType;
                var row=items.GetInterfaces().Append(items).First(i=>i.IsGenericType&&i.GetGenericTypeDefinition()==typeof(IEnumerable<>)).GetGenericArguments()[0];
                var value=Regex.Match(list.Attribute("SelectedValueBinding")?.Value??"",@"^\{Binding\s+([A-Za-z0-9_.]+)\s*[,}]");
                Assert.True(value.Success,at+": the value of its rows is not a plain property; check by hand that none is null.");
                if(MayBeNull(Property(row,value.Groups[1].Value,at)))rowsWithout.Add(at);
            }
        // 85 lists when this was written; the part, the layer and the material of new bodies and the like can be without a value.
        Assert.True(lists>=85&&optional>=4,$"Only {lists} lists were found, {optional} of them for a value that can be null.");
        Assert.True(rowsWithout.Count==0,"These lists have rows whose value can be null, which their binding cannot choose; bind SelectedItem to the row:\n"+string.Join("\n",rowsWithout));
    }

    /// <summary>The view model's property a binding of a list names, by the data type of the place the list is in.</summary>
    private static PropertyInfo Bound(XElement list,string attribute,string at)
    {
        var binding=list.Attribute(attribute)?.Value??"";
        if(Regex.Match(binding,@"\(\(([\w:]+)\)DataContext\)\.([A-Za-z0-9_.]+)") is {Success:true} parent)return Property(Named(list,parent.Groups[1].Value,at),parent.Groups[2].Value,at);
        var path=Regex.Match(binding,@"^\{Binding\s+([A-Za-z0-9_.]+)\s*[,}]");
        Assert.True(path.Success,$"{at}: {attribute} is \"{binding}\", which this test cannot read.");
        return Property(Context(list,at),path.Groups[1].Value,at);
    }
    private static Type Context(XElement element,string at)
    {
        if(element.Attribute(Xaml+"DataType")?.Value is {} type)return Named(element,type,at);
        Assert.True(element.Parent is not null,at+": no data type.");
        var outer=Context(element.Parent!,at);
        return Regex.Match(element.Attribute("DataContext")?.Value??"",@"^\{Binding\s+([A-Za-z0-9_.]+)\s*[,}]") is {Success:true} path?Property(outer,path.Groups[1].Value,at).PropertyType:outer;
    }
    private static Type Named(XElement element,string name,string at)
    {
        var parts=name.Split(':');var space=parts.Length>1?element.GetNamespaceOfPrefix(parts[0])?.NamespaceName:null;
        var full=Regex.Replace(space??"",@"^(using:|clr-namespace:)([^;]*).*$","$2")+"."+parts[^1];
        return new[]{typeof(CadDocumentViewModel),typeof(CadLayer),typeof(ListValueConverter)}.Select(t=>t.Assembly.GetType(full)).FirstOrDefault(t=>t is not null)
            ??throw new Xunit.Sdk.XunitException($"{at}: no type {full} for {name}.");
    }
    private static PropertyInfo Property(Type type,string path,string at)
    {
        PropertyInfo? property=null;
        foreach(var name in path.Split('.'))
        {
            property=type.GetProperty(name)??throw new Xunit.Sdk.XunitException($"{at}: {type.Name} has no {name}.");
            type=property.PropertyType;
        }
        return property!;
    }
    private static bool MayBeNull(PropertyInfo property)=>property.PropertyType.IsValueType?Nullable.GetUnderlyingType(property.PropertyType) is not null:
        new NullabilityInfoContext().Create(property).ReadState==NullabilityState.Nullable;

    [Fact]
    public void AChoiceGoesBothWaysAndNothingChosenDoesNotGoToTheViewModel()
    {
        var converter=ListValueConverter.Chosen;var culture=CultureInfo.InvariantCulture;
        Assert.Equal("Edges",converter.Convert("Edges",typeof(object),null,culture));
        // A view model that has no value yet shows no row chosen.
        Assert.Null(converter.Convert(null,typeof(object),null,culture));
        Assert.Equal("FullRound",converter.ConvertBack("FullRound",typeof(string),null,culture));
        Assert.Equal(3,converter.ConvertBack(3,typeof(int),null,culture));
        Assert.Same(BindingOperations.DoNothing,converter.ConvertBack(null,typeof(string),null,culture));
    }
}
