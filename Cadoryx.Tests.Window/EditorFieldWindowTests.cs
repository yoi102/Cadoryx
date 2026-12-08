using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>At its least width the machining window still has room for the operations; at its usual size the tool buttons are in view.</summary>
    [Fact]
    public Task TheMachiningWindowKeepsItsColumnsAndToolButtonsInView()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new CamEditorWindow(new(d,Kernel)),d);},async (window,_)=>
    {
        foreach(var name in new[]{"AddSetupButton","AddMillButton","AddDrillToolButton"})await Press(Find<Button>(window,name));
        await HiddenDesktop.Settle(100);
        var remove=Find<Button>(window,"RemoveToolButton");var column=(ScrollViewer)VisualTreeHelperAncestor(remove,typeof(ScrollViewer));
        double bottom=remove.TranslatePoint(new Point(0,remove.ActualHeight),column).Y;
        Assert.True(bottom<=column.ViewportHeight+0.5,$"The tool buttons end at {bottom}, below the visible {column.ViewportHeight}.");
        window.Width=window.MinWidth;await HiddenDesktop.Settle(100);
        Assert.True(Find<DataGrid>(window,"OperationGrid").ActualWidth>=200,"The operations column has no room at the least width.");
        Assert.True(Find<DataGrid>(window,"ToolGrid").ActualWidth>=200);
    });
    private static DependencyObject VisualTreeHelperAncestor(DependencyObject start,Type type)
    {
        for(var node=System.Windows.Media.VisualTreeHelper.GetParent(start);node is not null;node=System.Windows.Media.VisualTreeHelper.GetParent(node))if(type.IsInstanceOfType(node))return node;
        throw new Xunit.Sdk.XunitException("No "+type.Name+" above "+start);
    }

    /// <summary>A pressure has no vector and a force no pressure: those cells are not edited, so nothing typed into them is dropped without a word.</summary>
    [Fact]
    public Task ALoadCellItsKindIgnoresIsNotEdited()=>Show(async ()=>
    {
        var d=await Document();var steel=new CadMaterial(MaterialId.New(),"Steel",7.85e-6){Engineering=new(){YoungsModulusMPa=210000,PoissonRatio=.3,YieldStrengthMPa=355}};
        await d.Session.ExecuteAsync(ResourceCommands.AddMaterial(steel));await d.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,20,10,RigidTransform3d.Identity),"Arm",material:steel.Id));
        return(new StaticStudyWindow(new(d,Kernel)),d);
    },async (window,_)=>
    {
        var study=((StaticStudyWindow)window).Study;await Until(()=>study.Faces.Count==6,()=>study.Status);
        study.Faces[0].IsSelected=true;await Press(Find<Button>(window,"AddPressureButton"));
        study.Faces[1].IsSelected=true;await Press(Find<Button>(window,"AddForceButton"));await HiddenDesktop.Settle();
        var grid=Find<DataGrid>(window,"LoadGrid");
        bool Edits(StaticLoadViewModel load,string member)
        {
            grid.CurrentCell=new DataGridCellInfo(load,grid.Columns.Single(c=>c.SortMemberPath==member));
            bool editing=grid.BeginEdit();grid.CancelEdit();return editing;
        }
        var pressure=study.Loads.Single(l=>l.Kind==StudyLoadKind.Pressure);var force=study.Loads.Single(l=>l.Kind==StudyLoadKind.Force);
        Assert.False(Edits(pressure,"VectorX"));Assert.True(Edits(pressure,"Pressure"));
        Assert.False(Edits(force,"Pressure"));Assert.True(Edits(force,"VectorZ"));
        Assert.All(grid.Columns.Skip(2),c=>Assert.Matches("MPa|m/s²",(string)c.Header));
    });

    private static readonly MethodInfo DrawingNumber=typeof(TechnicalDrawingWindow).GetMethod("Number",BindingFlags.NonPublic|BindingFlags.Static)!;
    private static readonly MethodInfo DrawingScale=typeof(TechnicalDrawingWindow).GetMethod("Scale",BindingFlags.NonPublic|BindingFlags.Static)!;
    /// <summary>A press and release on the drawing window's sheet at <paramref name="at"/> (sheet millimetres), as the pointer makes them.</summary>
    private static Task ClickPaper(Window window,Point2d at)=>
        (Task)typeof(TechnicalDrawingWindow).GetMethod("ClickPaperAsync",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,[at])!;
    private static object? Call(MethodInfo method,TextBox box)
    {
        try{return method.Invoke(null,[box]);}
        catch(TargetInvocationException error) when(error.InnerException is not null){throw error.InnerException;}
    }

    /// <summary>A new view is named after its kind in the language of the window ("剖视 2", not "Section 2").</summary>
    [Fact]
    public Task ANewDrawingViewIsNamedInTheWindowLanguage()
    {
        CultureInfo? previous=null;
        return Show(async ()=>
        {
            previous=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
            var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);
        },async (window,document)=>
        {
            try
            {
                await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1);await HiddenDesktop.Settle(100);
                var kinds=Find<ComboBox>(window,"KindChoice");kinds.SelectedIndex=0;await HiddenDesktop.Settle();
                // 2026-12-09: the view is placed with a click on the sheet.
                await Press(Find<Button>(window,"AddViewButton"));await ClickPaper(window,new(140,100));
                await Until(()=>document.Session.Snapshot.DrawingSheets.Values.Single().Views.Length==1,()=>Find<TextBlock>(window,"Status").Text);
                var view=document.Session.Snapshot.DrawingSheets.Values.Single().Views.Single();
                Assert.Equal(Strings.ResourceManager.GetString("DrawingView"+view.Kind,CultureInfo.GetCultureInfo("zh-CN"))+" 1",view.Name);
                Assert.NotEqual(view.Kind+" 1",view.Name);
            }
            finally{CultureInfo.CurrentUICulture=previous!;}
        });
    }

    /// <summary>A number the drawing window cannot read is refused with the name of its box; a scale may be typed as 1:2.</summary>
    [Fact]
    public Task TheDrawingNamesTheBoxOfAWrongNumberAndReadsRatios()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);},async (window,_)=>
    {
        var x=Find<TextBox>(window,"AnnotationX");x.Text="abc";
        var refused=Assert.Throws<CadValidationException>(()=>Call(DrawingNumber,x));
        Assert.NotEqual(Strings.DrawingNumberInvalid,refused.Message);
        Assert.Contains(Strings.DrawingTextPosition,refused.Message);Assert.Contains(Strings.DrawingFieldX,refused.Message);
        var columns=Find<TextBox>(window,"FrameZoneColumns");columns.Text="";
        Assert.Contains(Strings.DrawingZoneColumns,Assert.Throws<CadValidationException>(()=>Call(DrawingNumber,columns)).Message);
        var scale=Find<TextBox>(window,"ViewScale");
        foreach(var (text,value) in new[]{("1:2",.5),("2 : 1",2d),("1：5",.2),(0.25.ToString(CultureInfo.CurrentCulture),.25)}){scale.Text=text;Assert.Equal(value,(double)Call(DrawingScale,scale)!,12);}
        foreach(var wrong in new[]{"1:0","0","-1","a:b","1:2:3"}){scale.Text=wrong;Assert.Contains(Strings.DrawingScale,Assert.Throws<CadValidationException>(()=>Call(DrawingScale,scale)).Message);}
    });
}
