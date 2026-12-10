using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Db.Drawings;
using Cadoryx.Commands;
using Cadoryx.ViewModels;

namespace Cadoryx.wpf.Views;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the parts list settings under the annotation inspector. The list shows
/// the columns the sheet draws; the chosen column's kind, property, header, width and alignment take effect as the other fields of the
/// window do (a box with Enter or when it is left, Esc gives it up; a choice at once), and adding, removing, moving and going back to
/// the default columns are buttons. Each is one undo step (DrawingPartsListColumnsEditor, shared with the Avalonia window).
/// </summary>
public partial class TechnicalDrawingWindow
{
    private int? pendingPartsListColumn;
    private DrawingPartsListColumnRow? PartsListColumn=>PartsListColumnList.SelectedItem as DrawingPartsListColumnRow;
    private void InitializePartsListColumns()
    {
        PartsListColumnKind.ItemsSource=DrawingPartsListColumnsEditor.Kinds();
        PartsListColumnAlignment.ItemsSource=DrawingPartsListColumnsEditor.Alignments();
        Commits(CommitPartsListColumn,PartsListColumnKind,PartsListColumnHeader,PartsListColumnWidth,PartsListColumnAlignment);
        // The property's name is chosen from those the parts have, or typed: kept when chosen, with Enter or when the box is left.
        commits[PartsListColumnProperty]=CommitPartsListColumn;
        PartsListColumnProperty.SelectionChanged+=async (_,_)=>{if(PartsListColumnProperty.IsDropDownOpen)return;await KeepPartsListProperty();};
        PartsListColumnProperty.DropDownClosed+=async (_,_)=>await KeepPartsListProperty();
        PartsListColumnProperty.PreviewKeyDown+=async (_,e)=>
        {
            if(e.Key==Key.Enter){e.Handled=true;await KeepPartsListProperty();}
            else if(e.Key==Key.Escape&&PartsListColumn is {} row&&PartsListColumnProperty.Text!=(row.Column.Property??"")){e.Handled=true;ShowPartsListColumn();}
        };
        PartsListColumnProperty.LostKeyboardFocus+=async (_,_)=>{if(!PartsListColumnProperty.IsKeyboardFocusWithin)await KeepPartsListProperty();};
    }
    private async Task KeepPartsListProperty()
    {
        if(filling>0||closed||PartsListColumn is not {Column.Kind:DrawingPartsListColumnKind.Property} row||(PartsListColumnProperty.Text??"").Trim()==row.Column.Property)return;
        await RunCommit(PartsListColumnProperty);
    }
    /// <summary>The chosen column as its fields have it now, when anything changed.</summary>
    private async Task CommitPartsListColumn()
    {
        if(Sheet is not {} sheet||PartsListColumn is not {} row)return;
        var column=row.Column;var next=column;
        string header=PartsListColumnHeader.Text.Trim();
        if(header!=column.Header)next=next with{Header=header};
        double width=Number(PartsListColumnWidth);
        if(Math.Abs(width-column.WidthMm)>1e-9)next=next with{WidthMm=width};
        if(PartsListColumnAlignment.SelectedItem is DrawingTextAlignmentChoice alignment&&alignment.Alignment!=column.Alignment)next=next with{Alignment=alignment.Alignment};
        var kind=(PartsListColumnKind.SelectedItem as DrawingPartsListColumnKindChoice)?.Kind??column.Kind;
        string property=(PartsListColumnProperty.Text??"").Trim();
        if(kind!=column.Kind||kind==DrawingPartsListColumnKind.Property&&property.Length>0&&property!=column.Property)
            next=DrawingPartsListColumnsEditor.WithKind(sheet,next,kind,kind==DrawingPartsListColumnKind.Property?property:null);
        if(next==column){ShowPartsListColumn();return;}
        await PartsListColumnsAsync(DrawingPartsListColumnsEditor.Replace(sheet,row.Index,next),row.Index);
    }
    private async Task PartsListColumnsAsync(ICadDocumentCommand command,int? chosen)
    {
        pendingPartsListColumn=chosen;
        try{await ExecuteAsync(command);}
        finally{pendingPartsListColumn=null;}
        if(!closed)RenderPartsListColumns();
    }
    /// <summary>The list of the sheet's columns, the chosen one (or the one just added or moved) chosen again.</summary>
    private void RenderPartsListColumns()
    {
        filling++;
        try
        {
            int index=pendingPartsListColumn??PartsListColumnList.SelectedIndex;
            if(Sheet is not {} sheet){PartsListColumnList.ItemsSource=null;}
            else
            {
                var rows=DrawingPartsListColumnsEditor.Rows(sheet);
                PartsListColumnList.ItemsSource=rows;
                PartsListColumnList.SelectedIndex=rows.IsEmpty?-1:Math.Clamp(index,0,rows.Length-1);
                PartsListColumnProperty.ItemsSource=DrawingPartsListColumnsEditor.PropertyNames(document.Session.Snapshot,sheet);
            }
            ShowPartsListColumn();
        }
        finally{filling--;}
    }
    private void PartsListColumnChanged(object sender,SelectionChangedEventArgs e){if(filling==0)ShowPartsListColumn();}
    private void ShowPartsListColumn()
    {
        filling++;
        try
        {
            var row=PartsListColumn;var sheet=Sheet;
            PartsListColumnFields.IsEnabled=row is not null;
            PartsListColumnKind.SelectedItem=row is null?null:PartsListColumnKind.Items.OfType<DrawingPartsListColumnKindChoice>().First(k=>k.Kind==row.Column.Kind);
            PartsListColumnPropertyPanel.Visibility=row?.Column.Kind==DrawingPartsListColumnKind.Property?Visibility.Visible:Visibility.Collapsed;
            PartsListColumnProperty.Text=row?.Column.Property??"";
            PartsListColumnHeader.Text=row?.Column.Header??"";
            PartsListColumnWidth.Text=row?.Column.WidthMm.ToString(CultureInfo.CurrentCulture)??"";
            PartsListColumnAlignment.SelectedItem=row is null?null:PartsListColumnAlignment.Items.OfType<DrawingTextAlignmentChoice>().First(a=>a.Alignment==row.Column.Alignment);
            AddPartsListColumnButton.IsEnabled=DefaultPartsListColumnsButton.IsEnabled=sheet is not null;
            RemovePartsListColumnButton.IsEnabled=sheet is not null&&row is not null&&DrawingPartsListColumnsEditor.CanRemove(sheet);
            MoveUpPartsListColumnButton.IsEnabled=sheet is not null&&row is not null&&DrawingPartsListColumnsEditor.CanMove(sheet,row.Index,-1);
            MoveDownPartsListColumnButton.IsEnabled=sheet is not null&&row is not null&&DrawingPartsListColumnsEditor.CanMove(sheet,row.Index,1);
        }
        finally{filling--;}
    }
    private async void AddPartsListColumn(object sender,RoutedEventArgs e)
    {if(Sheet is {} sheet)await PartsListColumnsAsync(DrawingPartsListColumnsEditor.Add(document.Session.Snapshot,sheet),DrawingPartsListColumns.Of(sheet).Length);}
    private async void RemovePartsListColumn(object sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&PartsListColumn is {} row)await PartsListColumnsAsync(DrawingPartsListColumnsEditor.Remove(sheet,row.Index),row.Index);}
    private async void MoveUpPartsListColumn(object sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&PartsListColumn is {} row)await PartsListColumnsAsync(DrawingPartsListColumnsEditor.Move(sheet,row.Index,-1),row.Index-1);}
    private async void MoveDownPartsListColumn(object sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&PartsListColumn is {} row)await PartsListColumnsAsync(DrawingPartsListColumnsEditor.Move(sheet,row.Index,1),row.Index+1);}
    private async void DefaultPartsListColumns(object sender,RoutedEventArgs e)
    {if(Sheet is {} sheet)await PartsListColumnsAsync(DrawingPartsListColumnsEditor.Defaults(sheet),PartsListColumn?.Index);}
}
