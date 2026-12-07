using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.Db.Features;
using HarfBuzzSharp;
using SkiaSharp;
using Xunit;

namespace Cadoryx.Tests.Ava.Parity;

/// <summary>
/// The outlines of a sketch text are placed as WPF's text layout places them (Cadoryx.wpf/Views/SketchEditorWindow.xaml.cs, FormattedText):
/// shaped by HarfBuzz, so a font's kerning pulls "AV" together. Arial, which Windows has, kerns the pair.
/// </summary>
public sealed class SketchTextKerningTests
{
    private const string Kerned="Arial";
    private static double Width(IReadOnlyList<IReadOnlyList<Point2d>> outlines)=>
        outlines.SelectMany(o=>o).Max(p=>p.X)-outlines.SelectMany(o=>o).Min(p=>p.X);

    [Fact]
    public void AVIsNarrowerThanAAndVSideBySide()
    {
        using var typeface=SKTypeface.FromFamilyName(Kerned);
        Assert.Equal(Kerned,typeface.FamilyName);
        // HarfBuzz moves V towards A: the pair advances less than the two letters; with kerning turned off, exactly as much.
        double a=SketchTextOutlines.Shape("A",typeface).Sum(g=>g.Advance),v=SketchTextOutlines.Shape("V",typeface).Sum(g=>g.Advance);
        var pair=SketchTextOutlines.Shape("AV",typeface);
        Assert.Equal(2,pair.Length);
        Assert.True(pair.Sum(g=>g.Advance)<a+v-1,$"AV advances {pair.Sum(g=>g.Advance):0.###}, A and V {a+v:0.###} (em 100).");
        Assert.Equal(a+v,SketchTextOutlines.Shape("AV",typeface,Feature.Parse("-kern")).Sum(g=>g.Advance),6);
        // The outlines at a cap height of 10 mm: "AV" is narrower than "A" and "V" each as wide as it is.
        double together=Width(SketchTextOutlines.Of("AV",10,Kerned));
        double apart=Width(SketchTextOutlines.Of("A",10,Kerned))+Width(SketchTextOutlines.Of("V",10,Kerned));
        Assert.True(together<apart-.5,$"AV {together:0.###} mm, A + V {apart:0.###} mm.");
        // The same letters in the other order are kerned too, and a pair the font does not kern keeps its advances.
        Assert.True(Width(SketchTextOutlines.Of("VA",10,Kerned))<apart-.5);
        double h=SketchTextOutlines.Shape("H",typeface).Sum(g=>g.Advance);
        Assert.Equal(2*h,SketchTextOutlines.Shape("HH",typeface).Sum(g=>g.Advance),6);
    }

    [Fact]
    public void TheShapedTextKeepsItsHeightBaselineAndFallbackFonts()
    {
        var outlines=SketchTextOutlines.Of("AV",5,Kerned);
        Assert.True(outlines.Count>=3,$"{outlines.Count} outlines.");
        double top=outlines.SelectMany(o=>o).Max(p=>p.Y),bottom=outlines.SelectMany(o=>o).Min(p=>p.Y);
        Assert.InRange(top,3.5,6.5);Assert.InRange(bottom,-0.5,0.5);
        // A character the font does not have comes from another font, shaped in that font.
        Assert.NotEmpty(SketchTextOutlines.Of("A草",5,Kerned));
        Assert.True(Width(SketchTextOutlines.Of("A草",5,Kerned))>Width(SketchTextOutlines.Of("A",5,Kerned))+2);
    }
}
