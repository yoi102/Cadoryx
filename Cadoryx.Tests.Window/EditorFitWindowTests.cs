using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Antelcat.I18N.WPF;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>Editor windows laid out in Simplified Chinese: table headers are not cut off, windows fit the work area and disabled inputs stay disabled.</summary>
public sealed partial class EditorWindowTests
{
    private Task InChinese(Func<Task<(Window Window,CadDocumentViewModel Document)>> open,Func<Window,CadDocumentViewModel,Task> steps)=>InLanguage("zh-CN",open,steps);
    /// <summary>
    /// Runs one window in <paramref name="language"/> (markup, view model text and, as the application sets it with them, the language the
    /// elements take their Chinese and Japanese fonts for) and puts the language back afterwards.
    /// </summary>
    private async Task InLanguage(string language,Func<Task<(Window Window,CadDocumentViewModel Document)>> open,Func<Window,CadDocumentViewModel,Task> steps)
    {
        CultureInfo? ui=null;
        static void Change(CultureInfo culture){CultureInfo.CurrentUICulture=culture;I18NExtension.Culture=culture;Cadoryx.wpf.Services.Application.InterfaceLanguage.Apply(culture);}
        await desktop.Run(()=>{ui=CultureInfo.CurrentUICulture;Change(CultureInfo.GetCultureInfo(language));});
        try{await Show(open,steps);}
        finally{await desktop.Run(()=>Change(ui!));}
    }
    /// <summary>The words of a header that do not fit its width on one line (a cut-off header shows an ellipsis or is clipped).</summary>
    private static IEnumerable<string> CutOffHeaders(DataGrid grid)
    {
        double dpi=VisualTreeHelper.GetDpi(grid).PixelsPerDip;
        foreach(var header in Tree(grid).OfType<DataGridColumnHeader>().Where(h=>h.Column is not null))
            foreach(var text in Tree(header).OfType<TextBlock>().Where(t=>t.IsVisible&&t.Text.Length>0))
            {
                var width=new FormattedText(text.Text,CultureInfo.CurrentUICulture,text.FlowDirection,new Typeface(text.FontFamily,text.FontStyle,text.FontWeight,text.FontStretch),
                    text.FontSize,Brushes.Black,dpi).WidthIncludingTrailingWhitespace;
                if(width>text.ActualWidth+0.5)yield return $"{text.Text} ({width:0.#} > {text.ActualWidth:0.#})";
            }
    }

    [Fact]
    public Task TheFlangeTableHeadersAreNotCutOffInChinese()=>InChinese(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,_)=>
    {
        var grid=Find<DataGrid>(window,"SheetFlangeGrid");
        Assert.Equal(8,Tree(grid).OfType<DataGridColumnHeader>().Count(h=>h.Column is not null));
        Assert.Contains(Tree(grid).OfType<TextBlock>(),t=>t.Text=="起点让位");
        Assert.Empty(CutOffHeaders(grid));
        await Press(Find<Button>(window,"CancelButton"));
    });

    [Fact]
    public Task TheMechanismWindowFitsTheWorkAreaAndNamesItsColumnsInChinese()=>InChinese(async ()=>
    {var d=await Document((Block,"Block"),(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));return(new MechanismEditorWindow(new(d,Kernel)),d);},async (window,_)=>
    {
        var area=SystemParameters.WorkArea;
        Assert.True(window.Top>=area.Top-0.5&&window.Top+window.ActualHeight<=area.Bottom+0.5,$"{window.Top}+{window.ActualHeight} outside {area}");
        await Press(Find<Button>(window,"AddJointButton"));
        var joints=Find<DataGrid>(window,"JointGrid");
        Assert.Contains(Tree(joints).OfType<TextBlock>(),t=>t.Text=="原点 X (mm)");
        Assert.DoesNotContain(Tree(joints).OfType<TextBlock>(),t=>t.Text is "Ox" or "Ax" or "Dx");
        Assert.Contains(Tree(Find<DataGrid>(window,"CoordinateGrid")).OfType<TextBlock>(),t=>t.Text=="°");
        Assert.Equal(" (°)",Find<TextBlock>(window,"StudyFromUnit").Text);
        await Press(Find<Button>(window,"CloseButton"));
    });

    [Fact]
    public Task TheGridInputsAreOffForACircularArray()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new RepetitionEditorWindow(new(d,Kernel)),d);},async (window,_)=>
    {
        var editor=((RepetitionEditorWindow)window).Editor;
        Assert.True(Find<MahApps.Metro.Controls.NumericUpDown>(window,"SecondCountInput").IsEnabled);
        editor.Kind=RepetitionKind.Circular;await HiddenDesktop.Settle();
        Assert.False(Find<MahApps.Metro.Controls.NumericUpDown>(window,"SecondCountInput").IsEnabled);Assert.False(Find<MahApps.Metro.Controls.NumericUpDown>(window,"SecondStepInput").IsEnabled);
        Assert.Equal(2,Find<MahApps.Metro.Controls.NumericUpDown>(window,"CountInput").Minimum);
        await Press(Find<Button>(window,"CancelButton"));
    });
}
