using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Cadoryx.Commands.Drawings;
using Cadoryx.ViewModels;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>The drawing window's choice of where automatic dimensions measure hole positions from.</summary>
public sealed class DrawingHoleOriginTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string WindowXaml([CallerFilePath] string source="")=>
        Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views","TechnicalDrawingWindow.xaml");

    [Fact]
    public void TheChoicesAreTheFourOriginsWithTheLowFacesFirst()
    {
        var all=DrawingHoleOriginOptions.All;
        Assert.Equal(new DrawingHoleOrigin?[]{DrawingHoleOrigin.LowFaces,DrawingHoleOrigin.HighFaces,DrawingHoleOrigin.NearestFaces,null},
            all.Select(o=>o.Origin));
        // Every choice is named in each interface language, differently from the others.
        foreach(var culture in new[]{"en-US","zh-CN","ja-JP"}.Select(CultureInfo.GetCultureInfo))
        {
            var names=new[]{"DrawingHoleOriginLow","DrawingHoleOriginHigh","DrawingHoleOriginNearest","DrawingHoleOriginPicked",
                "AutoDimensionPickReference","AutoDimensionHoleOrigin"}.Select(k=>Strings.ResourceManager.GetString(k,culture)).ToArray();
            Assert.All(names,n=>Assert.False(string.IsNullOrWhiteSpace(n)));
            Assert.Equal(names.Length,names.Distinct().Count());
        }
    }

    [Fact]
    public void ThePickedFacesChoiceAsksForAPickAndTheOthersIgnorePicks()
    {
        var all=DrawingHoleOriginOptions.All;
        // No choice yet: the default (left and bottom faces).
        Assert.Equal((DrawingHoleOrigin.LowFaces,0,(string?)null),Shape(DrawingHoleOriginOptions.Resolve(null,null,null)));
        foreach(var option in all.Where(o=>o.Origin is not null))
            Assert.Equal((option.Origin!.Value,0,(string?)null),Shape(DrawingHoleOriginOptions.Resolve(option,null,null)));
        // The picked-faces choice with nothing picked: no dimensioning, a message asking for a pick.
        var (_,references,problem)=DrawingHoleOriginOptions.Resolve(all[^1],null,null);
        Assert.Empty(references);Assert.Equal(Strings.AutoDimensionPickReference,problem);
        static (DrawingHoleOrigin,int,string?) Shape((DrawingHoleOrigin Origin,IReadOnlyList<Cadoryx.Db.Assemblies.AssemblyDatumReference> References,string? Problem) r)=>
            (r.Origin,r.References.Count,r.Problem);
    }

    [Fact]
    public void TheWindowListsTheChoicesByName()
    {
        var box=XDocument.Load(WindowXaml()).Descendants(Presentation+"ComboBox")
            .Single(e=>(string?)e.Attribute(Xaml+"Name")=="HoleOriginChoice");
        // DisplayMemberPath is not checked by WPF: it must name a property of the option record.
        Assert.NotNull(typeof(DrawingHoleOriginOption).GetProperty((string)box.Attribute("DisplayMemberPath")!));
        Assert.Equal("DrawingAutoDimensionHoleOrigin",(string?)box.Attribute(XName.Get("AutomationProperties.AutomationId")));
    }
}
