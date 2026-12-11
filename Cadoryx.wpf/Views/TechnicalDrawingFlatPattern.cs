using System.Globalization;
using System.Windows;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Drawings;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.wpf.Views;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): flat-pattern views of sheet-metal bodies. The view kind "Flat pattern"
/// shows the sheet-metal body chosen in its list, placed with a click; the selected flat view is turned in quarter turns, flipped, given
/// its overall size and a bend table, and shows another body when one is chosen. Sizes on it are picked with the size tool on its lines
/// and measure the developed blank (Cadoryx.Avalonia/Views/TechnicalDrawingFlatPattern.cs is the same).
/// </summary>
public partial class TechnicalDrawingWindow
{
    private DrawingFlatPatternUi.BodyItem? FlatBody=>FlatBodyChoice.SelectedItem as DrawingFlatPatternUi.BodyItem;
    private TechnicalDrawingView? FlatView=>View is {Kind:DrawingViewKind.FlatPattern} view?view:null;
    private DrawingBendTable? BendTable=>FlatView is {} view?Sheet?.BendTables.FirstOrDefault(t=>t.ViewId==view.Id):null;

    private void InitializeFlatPattern()
    {
        Commits(CommitFlatBody,FlatBodyChoice);
        Commits(CommitBendTable,BendTableName,BendTableX,BendTableY);
    }
    private void RenderFlatPattern()
    {
        filling++;
        try
        {
            var chosen=FlatBody?.Choice;
            var items=DrawingFlatPatternUi.Bodies(document.Session.Snapshot);
            FlatBodyChoice.ItemsSource=items;
            FlatBodyChoice.SelectedItem=DrawingFlatPatternUi.Shown(items,View)??items.FirstOrDefault(i=>i.Choice==chosen)??items.FirstOrDefault();
            ShowBendTableFields();
        }
        finally{filling--;}
        UpdateFlatFields();
    }
    /// <summary>The flat-pattern fields are shown for the kind "Flat pattern" or a selected flat view; what acts on a view needs one.</summary>
    private void UpdateFlatFields()
    {
        if(FlatPatternOptions is null||KindChoice is null)return;
        bool flat=(KindChoice.SelectedItem as ViewChoice)?.Kind==DrawingViewKind.FlatPattern;
        FlatPatternOptions.Visibility=flat||FlatView is not null?Visibility.Visible:Visibility.Collapsed;
        if(flat)LinkParentCheck.Visibility=Visibility.Collapsed;
        bool current=FlatView is {StaleReason:null};
        FlatTurnLeftButton.IsEnabled=FlatTurnRightButton.IsEnabled=FlatFlipButton.IsEnabled=FlatView is not null;
        FlatOverallSizeButton.IsEnabled=current;
        CreateBendTableButton.IsEnabled=FlatView is not null&&BendTable is null;
        DeleteBendTableButton.IsEnabled=BendTable is not null;
    }
    private void ShowFlatFields()
    {
        filling++;
        try
        {
            if(DrawingFlatPatternUi.Shown(FlatBodyChoice.Items.OfType<DrawingFlatPatternUi.BodyItem>(),View) is {} shown)FlatBodyChoice.SelectedItem=shown;
            ShowBendTableFields();
        }
        finally{filling--;}
        UpdateFlatFields();
    }
    private void ShowBendTableFields()
    {
        if(BendTable is not {} table)return;
        BendTableName.Text=table.Name;
        BendTableX.Text=table.PositionMm.X.ToString(CultureInfo.CurrentCulture);BendTableY.Text=table.PositionMm.Y.ToString(CultureInfo.CurrentCulture);
    }
    /// <summary>Starts placing a flat-pattern view of the chosen sheet-metal body: the next click on the sheet is its centre.</summary>
    private void AddFlatView(TechnicalDrawingSheet sheet,string name,double scale)
    {
        var body=FlatBody?.Choice??throw CadMessage.Failure("Commands.FlatViewNoSheetMetal","There is no sheet-metal body to develop; make one with the sheet-metal tool or with Unfold.");
        sheetTool.StartPlace(at=>SheetMetalFlatViewCommands.AddView(sheet.Id,Guid.NewGuid(),name,at,scale,body.Path,body.Body));
        Status.Text=sheetTool.Hint??"";ShowCurrentPage();
    }
    /// <summary>A body chosen while a flat view is selected is shown in that view.</summary>
    private async Task CommitFlatBody()
    {
        if(Sheet is not {} sheet||FlatView is not {} view||FlatBody?.Choice is not {} body)return;
        if(view.Sources is [var source,..]&&source.Body==body.Body&&source.Path.Equals(body.Path))return;
        await ExecuteAsync(SheetMetalFlatViewCommands.ReselectBody(sheet.Id,view.Id,body.Path,body.Body));
    }
    private async Task CommitBendTable()
    {
        if(Sheet is not {} sheet||BendTable is not {} table)return;
        var changed=table with{Name=BendTableName.Text,PositionMm=new(Number(BendTableX),Number(BendTableY))};
        if(changed!=table)await ExecuteAsync(SheetMetalFlatViewCommands.PutBendTable(sheet.Id,changed,true));
    }
    private async Task Turn(Func<FlatPatternOrientation,FlatPatternOrientation> turn)
    {
        try{if(Sheet is {} sheet&&FlatView is {} view)await ExecuteAsync(SheetMetalFlatViewCommands.SetOrientation(sheet.Id,view.Id,turn(view.FlatOrientation)));}
        catch(Exception error){if(IsLoaded)Status.Text=CadMessageText.Of(error);}
    }
    private async void TurnFlatLeft(object sender,RoutedEventArgs e)=>await Turn(o=>o.Turned(1));
    private async void TurnFlatRight(object sender,RoutedEventArgs e)=>await Turn(o=>o.Turned(-1));
    private async void FlipFlat(object sender,RoutedEventArgs e)=>await Turn(o=>o.Flip());
    private async void AddFlatOverallSize(object sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet&&FlatView is {} view)await ExecuteAsync(SheetMetalFlatViewCommands.AddOverallSizes(sheet.Id,view.Id));}
        catch(Exception error){if(IsLoaded)Status.Text=CadMessageText.Of(error);}
    }
    private async void CreateBendTable(object sender,RoutedEventArgs e)
    {
        try
        {
            if(Sheet is not {} sheet||FlatView is not {} view)throw CadMessage.Failure("Commands.ChooseFlatPatternView","Choose a flat-pattern view.");
            await ExecuteAsync(SheetMetalFlatViewCommands.PutBendTable(sheet.Id,new DrawingBendTable(Guid.NewGuid(),view.Id,BendTableName.Text,
                new(Number(BendTableX),Number(BendTableY)))));
        }
        catch(Exception error){if(IsLoaded)Status.Text=CadMessageText.Of(error);}
    }
    private async void DeleteBendTable(object sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&BendTable is {} table)await ExecuteAsync(SheetMetalFlatViewCommands.DeleteBendTable(sheet.Id,table.Id));}
}
