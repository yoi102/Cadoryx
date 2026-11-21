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
}
