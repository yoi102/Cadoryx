using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

public sealed class CommandPaletteTests
{
    private sealed class Run : ICommand
    {
        public event EventHandler? CanExecuteChanged{add{}remove{}}
        public bool CanExecute(object? parameter)=>true;
        public void Execute(object? parameter){}
    }
    private static void Sta(Action body)
    {
        Exception? failure=null;
        var thread=new Thread(()=>{try{body();}catch(Exception e){failure=e;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure is not null)ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Theory]
    [InlineData("Extrude boss","ext",true)][InlineData("Extrude boss","BOSS ext",true)]
    [InlineData("Extrude boss","cut",false)][InlineData("拉伸凸台","拉伸",true)][InlineData("Fillet","",true)]
    public void EveryWordOfTheQueryMustAppear(string name,string query,bool expected)=>
        Assert.Equal(expected,CommandPalette.Matches(name,query));

    [Fact]
    public void CommandsOnClosedTabsAreFoundOnceEach()=>Sta(()=>
    {
        var shared=new Run();var fillet=new Run();
        var tabs=new TabControl{Items=
        {
            new TabItem{Content=new StackPanel{Children={new Button{Command=shared,ToolTip="Box",CommandParameter="Box"},new Button{Content="no command"}}}},
            new TabItem{Content=new StackPanel{Children={new Button{Command=fillet,ToolTip="Fillet"},new Button{Command=shared,ToolTip="Box again",CommandParameter="Box"}}}},
        }};
        var found=CommandPalette.Collect(tabs);
        Assert.Equal(new[]{"Box","Fillet"},found.Select(c=>c.Name));
        Assert.Same(fillet,found[1].Command);Assert.Equal("Box",found[0].Parameter);
    });

    /// <summary>
    /// 2026-12-05: the commands of a menu that a button opens were not found (shadows, ground, the lights), nor those of the
    /// window's File menu; and the list did not show a command's keys.
    /// </summary>
    [Fact]
    public void TheCommandsOfAButtonsMenuAndOfAMenuAreFoundWithTheirKeys()=>Sta(()=>
    {
        var box=new Run();var shadows=new Run();var light=new Run();var save=new Run();var zoom=new Run();
        var opensMenu=new Button{ToolTip="Effects",ContextMenu=new ContextMenu{Items=
        {
            new MenuItem{Header="Shadows",Command=shadows},
            new Separator(),
            new MenuItem{Header="Light",Items={new MenuItem{Header="Sun from the left",Command=light,CommandParameter="SunLeft"},new MenuItem{Header="Sun from the top",Command=light,CommandParameter="SunTop"}}},
            new MenuItem{Header="No command"},
        }}};
        var boxButton=new Button{Command=box,ToolTip="Box"};ShortcutHint.SetGesture(boxButton,"B");
        var ribbon=new StackPanel{Children={boxButton,opensMenu,new Button{Command=zoom,ToolTip="Zoom window"}}};
        var menu=new Menu{Items={new MenuItem{Header="File",Items=
        {
            new MenuItem{Header="Save",Command=save,InputGestureText="Ctrl+S"},
            // The ribbon has it too: it is listed once, under the name met first.
            new MenuItem{Header="Box from the menu",Command=box},
        }}}};
        var found=CommandPalette.Collect([ribbon,menu],(command,parameter)=>ReferenceEquals(command,zoom)?"Ctrl+B":ReferenceEquals(command,box)?"never asked":null);

        Assert.Equal(new[]{"Box","Save","Shadows","Sun from the left","Sun from the top","Zoom window"},found.Select(c=>c.Name));
        // The control's own keys first (the ribbon's hint, the menu's gesture text), the window's otherwise, none when it has none.
        Assert.Equal(new[]{"B","Ctrl+S",null,null,null,"Ctrl+B"},found.Select(c=>c.Gesture));
        Assert.Equal(new object?[]{null,null,null,"SunLeft","SunTop",null},found.Select(c=>c.Parameter));
        Assert.Same(shadows,found[2].Command);
        // A menu not opened yet is given the button it belongs to, as opening it does: its data comes through that.
        Assert.Same(opensMenu,opensMenu.ContextMenu.PlacementTarget);
        // The one-root form still finds buttons only under that root, and has no keys to ask for.
        Assert.Equal(new[]{"Box","Shadows","Sun from the left","Sun from the top","Zoom window"},CommandPalette.Collect(ribbon).Select(c=>c.Name));
        Assert.Null(CommandPalette.Collect(ribbon).Single(c=>c.Name=="Zoom window").Gesture);
    });

    [Fact]
    public void ARowShowsTheNameAndTheKeys()=>Sta(()=>
    {
        var template=CommandPalette.RowTemplate();
        Assert.Equal(typeof(PaletteCommand),template.DataType);
        string?[] Shown(PaletteCommand command)
        {
            var presenter=new ContentPresenter{ContentTemplate=template,Content=command};
            presenter.Measure(new System.Windows.Size(400,40));presenter.Arrange(new System.Windows.Rect(0,0,400,40));
            var row=Assert.IsType<DockPanel>(System.Windows.Media.VisualTreeHelper.GetChild(presenter,0));
            var texts=row.Children.OfType<TextBlock>().ToArray();Assert.Equal(3,texts.Length);
            // The keys stand at the right, then whether it can run now (G5, 2026-12-09); the name takes the rest.
            Assert.Equal(Dock.Right,DockPanel.GetDock(texts[0]));Assert.Equal(Dock.Right,DockPanel.GetDock(texts[1]));
            return [..texts.Select(t=>t.Text)];
        }
        Assert.Equal(new[]{"Ctrl+B","","Zoom window"},Shown(new("Zoom window",new Run(),null,"Ctrl+B")));
        // A command without keys leaves the place empty.
        Assert.Equal(new[]{"","","Shadows"},Shown(new("Shadows",new Run(),null)));
        // One that cannot run now says so beside its name.
        Assert.Equal(new[]{"Ctrl+B",Cadoryx.Lang.Strings.Strings.CommandNotAvailableNow,"Zoom window"},Shown(new("Zoom window",new Run(),null,"Ctrl+B"){IsAvailable=false}));
    });
}
