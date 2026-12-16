using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Cadoryx.Ava.Diagnostics;
using Cadoryx.Ava.Views;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Tests.Ava.Dialogs;
using Cadoryx.Tests.Ava.Panels;
using Xunit;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// 2026-12-16 (the interface review of 2026-12-15): a scroll bar stands beside what it scrolls, as the WPF interface's do
/// (MaterialDesignScrollBarMinimal): a flat 10 px thumb without arrows. Fluent's lay over the content and widened on the pointer, which
/// covered the arrows of the choices and the up and down buttons of the number boxes at the right edge of every editor.
/// </summary>
public sealed class ScrollBarTests
{
    public sealed record Row(string Name,string Value);
    private static Row[] Rows(int count)=>[..Enumerable.Range(1,count).Select(i=>new Row("Row "+i,"Value "+i))];
    private static Rect In(Visual control,Visual root)=>new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(root)!.Value);

    private static DataGrid Table(int rows,double least)
    {
        var table=new DataGrid{ItemsSource=Rows(rows),AutoGenerateColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column};
        foreach(var name in new[]{nameof(Row.Name),nameof(Row.Value)})
            table.Columns.Add(new DataGridTextColumn{Header=name,Binding=new ReflectionBinding(name),Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=least});
        return table;
    }
    /// <summary>Each kind of thing the application scrolls, with <paramref name="count"/> rows in it.</summary>
    private static Control Make(string kind,int count)
    {
        switch(kind)
        {
            case "editor":
                var fields=new StackPanel{Spacing=4};
                for(int i=0;i<count;i++)
                {
                    fields.Children.Add(new ComboBox{ItemsSource=new[]{"One","Two"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch});
                    fields.Children.Add(new NumericUpDown{Value=i});fields.Children.Add(new TextBox{Text="Text "+i});
                    fields.Children.Add(new Button{Content="Button "+i,Classes={"Filled"}});
                }
                return new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            case "list":return new ListBox{ItemsSource=Rows(count).Select(r=>r.Name).ToArray()};
            case "tree":return new TreeView{ItemsSource=Rows(count).Select(r=>r.Name).ToArray()};
            case "text":
                var text=new TextBox{AcceptsReturn=true,Text=string.Join("\n",Rows(count).Select(r=>r.Name))};
                ScrollViewer.SetVerticalScrollBarVisibility(text,ScrollBarVisibility.Auto);return text;
            case "table":return Table(count,0);
            case "wide table":return Table(count,260);
            default:throw new ArgumentOutOfRangeException(nameof(kind),kind,null);
        }
    }

    [AvaloniaTheory]
    [InlineData("editor")]
    [InlineData("list")]
    [InlineData("tree")]
    [InlineData("text")]
    [InlineData("table")]
    [InlineData("wide table")]
    public void TheBarStandsBesideWhatItScrolls(string kind)
    {
        var shown=Make(kind,40);
        var window=new Window{Width=320,Height=240,Content=shown};window.Show();
        try
        {
            Ui.Settle(window);
            var bars=LookSession.Bars(window);
            var (down,at)=Assert.Single(bars,b=>b.Bar.Orientation==Orientation.Vertical);
            Assert.Equal(kind=="wide table"?2:1,bars.Count);
            Assert.Empty(LookSession.UnderBars(window));
            // What is scrolled ends where the bar begins: nothing under it, and no width lost beside it.
            var content=kind.EndsWith("table",StringComparison.Ordinal)?Assert.Single(Ui.All<DataGridRowsPresenter>(shown)):(Control)Assert.Single(Ui.All<ScrollContentPresenter>(shown),p=>p.FindAncestorOfType<ScrollBar>() is null&&
                ReferenceEquals(p.FindAncestorOfType<ScrollViewer>()!.TemplatedParent??p.FindAncestorOfType<ScrollViewer>(),shown));
            Assert.Equal(at.X,In(content,window).Right,3);
            if(kind=="table")
            {
                // The columns share the width up to the bar, the header's as the rows'.
                var last=Ui.All<DataGridCell>(shown).Max(c=>In(c,window).Right);
                Assert.Equal(at.X,last,3);Assert.Equal(at.X,Ui.All<DataGridColumnHeader>(shown).Max(h=>In(h,window).Right),3);
            }
            if(kind=="wide table")
            {
                // Scrolled to the end, the last row stands above the bar across.
                var across=bars.Single(b=>b.Bar.Orientation==Orientation.Horizontal);
                Assert.Equal(across.Rect.Y,In(content,window).Bottom,3);
                var table=(DataGrid)shown;table.ScrollIntoView(table.ItemsSource.Cast<object>().Last(),null);Ui.Settle(window);
                var row=Ui.All<DataGridRow>(shown).Single(r=>r.IsVisible&&r.DataContext is Row {Name:"Row 40"});
                Assert.True(In(row,window).Bottom<=across.Rect.Y+0.5,$"The last row ends at {In(row,window).Bottom}, the bar begins at {across.Rect.Y}.");
                Assert.Empty(LookSession.UnderBars(window));
            }
            // As the WPF interface's: a flat thumb of 10 px in the middle of the bar, no arrows.
            Assert.All(bars,b=>
            {
                Assert.DoesNotContain(Ui.All<RepeatButton>(b.Bar),r=>r.IsEffectivelyVisible&&r.Name is "PART_LineUpButton" or "PART_LineDownButton"&&r.IsVisible);
                var thumb=Assert.Single(Ui.All<Thumb>(b.Bar));
                Assert.Equal(10,b.Bar.Orientation==Orientation.Vertical?thumb.Bounds.Width:thumb.Bounds.Height);
                Assert.Equal(Color.Parse(window.ActualThemeVariant==ThemeVariant.Dark?"#39FFFFFF":"#39000000"),Assert.IsAssignableFrom<ISolidColorBrush>(thumb.Background).Color);
            });
            // With everything in sight there is no bar, and the whole width is the content's.
            if(kind!="wide table")
            {
                window.Content=shown=Make(kind,1);Ui.Settle(window);
                Assert.Empty(LookSession.Bars(window));
                if(kind=="editor")Assert.Equal(window.ClientSize.Width,In(Assert.Single(Ui.All<ComboBox>(shown)),window).Right,3);
            }
        }
        finally{window.Close();}
    }

    /// <summary>The hole's editor, where the review found it: no choice's arrow and no number box's buttons under the bar, scrolled up or down.</summary>
    [AvaloniaFact]
    public async Task TheHoleEditorShowsItsInputsBesideTheBar()
    {
        await using var h=await EditorsA.EditorHarness.StartAsync((new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block"));
        var window=await h.OpenAsync<HoleEditorWindow>(()=>h.Main.EditHolesCommand.ExecuteAsync(null));
        Ui.Settle(window);
        var viewer=Ui.All<ScrollViewer>(window).First(v=>v.TemplatedParent is null&&v.Extent.Height>v.Viewport.Height+1);
        Assert.NotEmpty(LookSession.Bars(window));
        Assert.Contains(Ui.All<ComboBox>(viewer),c=>c.IsEffectivelyVisible);Assert.Contains(Ui.All<NumericUpDown>(viewer),n=>n.IsEffectivelyVisible);
        Assert.Empty(LookSession.UnderBars(window));
        viewer.ScrollToEnd();Ui.Settle(window);
        Assert.Empty(LookSession.UnderBars(window));
    }

    /// <summary>The main window's panels, low enough for their bars: the model tree, the properties of a selected body and the command output.</summary>
    [AvaloniaFact]
    public async Task ThePanelsShowTheirRowsBesideTheBar()
    {
        await using var session=await PanelSession.OpenAsync();
        for(int i=0;i<12;i++)await session.AddBoxAsync("Box "+i,i*50);
        session.Document.Selection.Replace([session.Target("Box 0")]);
        session.Window.Height=620;await PanelSession.Settle();Ui.Settle(session.Window);
        Assert.NotEmpty(LookSession.Bars(session.Window));
        Assert.Empty(LookSession.UnderBars(session.Window));
    }
}
