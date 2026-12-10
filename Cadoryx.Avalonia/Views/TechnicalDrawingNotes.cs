using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// 2026-12-10: sheet notes with leaders (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3; Cadoryx.wpf/Views/TechnicalDrawingNotes.cs).
/// Note, then a click on the sheet, opens the text in place: Enter keeps it, Shift+Enter starts a new line, Esc gives it up and a click
/// beside it keeps it. A click chooses a note and shows it under Annotation (text, height, border, symbols, leaders and their
/// arrowheads); a drag moves it, a double-click edits its text in place, Delete removes it and Esc lets it go. Add leader takes a click
/// on a view's line, edge or face, then a click where it bends or on the note (or Enter) for a straight leader. Each change is one
/// command, undone as one. The keys are taken on the way down (tunnel), before the text box takes Enter as a new line.
/// </summary>
public partial class TechnicalDrawingWindow
{
    /// <summary>The note whose text is typed in place, null for a new one placed at <see cref="noteEditorAt"/>.</summary>
    private Guid? editedNote;
    private Point2d noteEditorAt;
    private bool noteEditorOpen;
    /// <summary>The release of the double-click that opened the text in place, which chooses nothing.</summary>
    private bool noteReleaseTaken;
    private DrawingSheetNote? Note=>Sheet is {} sheet&&sheetTool.SelectedNote is {} id?sheet.SheetNotes.FirstOrDefault(n=>n.Id==id):null;

    private void InitializeNotes()
    {
        NoteBorder.ItemsSource=DrawingNoteOptions.Borders;NoteBorder.SelectedIndex=0;
        NoteArrowhead.ItemsSource=DrawingNoteOptions.Arrowheads;NoteArrowhead.SelectedIndex=0;
        foreach(var symbol in DrawingNoteOptions.Symbols)
        {
            // The symbol buttons take no focus, so the text being typed keeps it.
            var button=new Button{Content=symbol,Focusable=false,MinWidth=34,Padding=new Thickness(4,0),Margin=new Thickness(0,0,4,4)};
            button.Classes.Add("PanelSecondary");
            ToolTip.SetTip(button,string.Format(CultureInfo.CurrentCulture,Strings.DrawingNoteSymbolTip,symbol));
            Avalonia.Automation.AutomationProperties.SetAutomationId(button,"DrawingNoteSymbol"+char.ConvertToUtf32(symbol,0).ToString("X4",CultureInfo.InvariantCulture));
            button.Click+=async (_,_)=>await InsertNoteSymbolAsync(symbol);
            NoteSymbols.Children.Add(button);
        }
        Commits(CommitNote,NoteText,NoteHeight,NoteBorder);
        Commits(CommitLeader,NoteArrowhead);
        NoteLeaderList.SelectionChanged+=(_,_)=>
        {
            if(filling>0)return;
            sheetTool.SelectedLeader=(NoteLeaderList.SelectedItem as DrawingLeaderRow)?.Id;ShowNoteFields();
        };
        NoteEditor.AddHandler(KeyDownEvent,OnNoteEditorKey,RoutingStrategies.Tunnel);
        NoteEditor.LostFocus+=async (_,_)=>await CloseNoteEditorAsync(true);
        AddHandler(KeyDownEvent,OnNoteKey,RoutingStrategies.Tunnel);
    }

    /// <summary>The chosen note's fields, shown while a note is chosen or a new one is typed.</summary>
    private void RenderNotes()
    {
        if(sheetTool.SelectedNote is not null&&Note is null){sheetTool.SelectedNote=null;sheetTool.SelectedLeader=null;}
        NoteButton.IsEnabled=Sheet is not null;
        if(Sheet is {} sheet&&string.IsNullOrEmpty(Status.Text)&&DrawingNoteOptions.StaleText(sheet) is {} stale)Status.Text=stale;
        ShowNoteFields();
    }
    private void ShowNoteFields()
    {
        filling++;
        try
        {
            var note=Note;bool placing=noteEditorOpen&&editedNote is null;
            NotePanel.IsVisible=note is not null||placing;
            NoteLeaderPanel.IsVisible=NoteText.IsVisible=NoteTextLabel.IsVisible=note is not null;
            if(note is null)return;
            if(!NoteText.IsKeyboardFocusWithin)NoteText.Text=note.Text;
            if(!NoteHeight.IsKeyboardFocusWithin)NoteHeight.Text=note.TextHeightMm.ToString(CultureInfo.CurrentCulture);
            NoteBorder.SelectedIndex=(int)note.Border;
            var rows=DrawingNoteOptions.Leaders(note);NoteLeaderList.ItemsSource=rows;
            NoteLeaderList.SelectedItem=rows.FirstOrDefault(r=>r.Id==sheetTool.SelectedLeader);
            var leader=note.Leaders.FirstOrDefault(l=>l.Id==sheetTool.SelectedLeader);
            NoteArrowhead.IsEnabled=leader is not null;if(leader is not null)NoteArrowhead.SelectedIndex=(int)leader.Arrowhead;
            NoteReselectLeaderButton.IsEnabled=NoteRemoveLeaderButton.IsEnabled=leader is not null;
            NoteStraightenLeaderButton.IsEnabled=leader?.BendMm is not null;
            NoteAddLeaderButton.IsEnabled=note.Leaders.Length<DrawingSheetNote.MaximumLeaders;
        }
        finally{filling--;}
    }

    /// <summary>The next click on the sheet is where a new note goes.</summary>
    private void StartNote(object? sender,RoutedEventArgs e)
    {
        if(Sheet is null)return;
        sheetTool.StartNote();sheetTool.SelectedNote=null;sheetTool.SelectedLeader=null;
        InspectorTabs.SelectedIndex=3;Status.Text=sheetTool.Hint??"";ShowNoteFields();ShowCurrentPage();
    }

    /// <summary>
    /// What a release on the sheet does for notes before anything else: the release of the double-click that opened a note's text does
    /// nothing, a click beside the text being typed keeps it, and with the note tool the click opens a new note there.
    /// </summary>
    private async Task<bool> NoteReleaseAsync(Point2d at)
    {
        if(noteReleaseTaken){noteReleaseTaken=false;sheetTool.Cancel();return true;}
        if(noteEditorOpen){sheetTool.Cancel();await CloseNoteEditorAsync(true);return true;}
        if(sheetTool.Tool!=DrawingSheetTool.Note)return false;
        sheetTool.Cancel();OpenNoteEditor(null,at);return true;
    }
    /// <summary>A release without a tool chose a note, or none: its fields are shown under Annotation.</summary>
    private bool NoteChosen()
    {
        ShowNoteFields();
        if(sheetTool.SelectedNote is null)return false;
        InspectorTabs.SelectedIndex=3;ShowCurrentPage();return true;
    }

    private void OnPaperDoubleClicked(object? sender,Point2d at)
    {
        if(calculation is not null||noteEditorOpen||sheetTool.Tool!=DrawingSheetTool.None||shownPage is not {} page)return;
        if(DrawingSheetNotes.NoteAt(sheetTool.NotesShown(page.Sheet),at) is not {Id:var hit}||page.Sheet.SheetNotes.FirstOrDefault(n=>n.Id==hit) is not {} note)return;
        sheetTool.Cancel();sheetTool.SelectedNote=note.Id;noteReleaseTaken=true;
        OpenNoteEditor(note,at);
    }
    /// <summary>A double-click on the shown sheet at <paramref name="at"/>, as the pointer makes it (for tests).</summary>
    internal async Task DoubleClickPaperAsync(Point2d at)
    {
        await ClickPaperAsync(at);
        OnPaperPressed(null,at);OnPaperDoubleClicked(null,at);await PaperReleasedAsync(at);
    }

    /// <summary>The text of <paramref name="note"/> (or of a new note at <paramref name="at"/>) typed on the sheet itself.</summary>
    private void OpenNoteEditor(DrawingSheetNote? note,Point2d at)
    {
        if(Sheet is not {} sheet)return;
        editedNote=note?.Id;noteEditorAt=note?.PositionMm??at;noteEditorOpen=true;
        if(note is null)
        {
            filling++;
            try{NoteHeight.Text=DrawingSheetNotes.DefaultTextHeightMm(sheet.Standard).ToString(CultureInfo.CurrentCulture);NoteBorder.SelectedIndex=0;}
            finally{filling--;}
            InspectorTabs.SelectedIndex=3;
        }
        double height=note?.TextHeightMm??DrawingSheetNotes.DefaultTextHeightMm(sheet.Standard);
        NoteEditor.Text=note?.Text??"";
        NoteEditor.FontSize=height/DrawingSheetNotes.CapitalToFont*DrawingSheetCanvas.PixelsPerMm;
        // The editor lies in the paper's zoom, so its place is in the paper's own pixels.
        NoteEditor.Margin=new Thickness(noteEditorAt.X*DrawingSheetCanvas.PixelsPerMm,noteEditorAt.Y*DrawingSheetCanvas.PixelsPerMm,0,0);
        NoteEditor.IsVisible=true;NoteEditor.Focus();NoteEditor.CaretIndex=NoteEditor.Text.Length;
        Status.Text=Strings.DrawingNoteTypeHint;ShowNoteFields();
    }
    /// <summary>Closes the text typed in place: with <paramref name="keep"/> a new note is added or the note's text changed.</summary>
    private async Task CloseNoteEditorAsync(bool keep)
    {
        if(!noteEditorOpen)return;
        noteEditorOpen=false;var id=editedNote;editedNote=null;var text=NoteEditor.Text??"";
        NoteEditor.IsVisible=false;
        if(!keep||closed||Sheet is not {} sheet||id is null&&string.IsNullOrWhiteSpace(text))
        {
            if(!closed){Status.Text=keep?"":Strings.CanceledStatus;ShowNoteFields();ShowCurrentPage();}
            return;
        }
        if(id is {} existing)
        {
            if(sheet.SheetNotes.FirstOrDefault(n=>n.Id==existing) is not {} note||DrawingSheetNotes.Normalize(text)==note.Text){Status.Text="";ShowNoteFields();return;}
            await ExecuteAsync(DrawingSheetNoteCommands.EditNote(sheet.Id,existing,text,note.TextHeightMm,note.Border));
            return;
        }
        double height;
        try{height=DrawingNoteOptions.TextHeight(NoteHeight.Text);}
        catch(Cadoryx.Db.CadValidationException){height=DrawingSheetNotes.DefaultTextHeightMm(sheet.Standard);}
        var border=(NoteBorder.SelectedItem as DrawingNoteBorderOption)?.Border??DrawingNoteBorder.None;
        var made=Guid.NewGuid();sheetTool.SelectedNote=made;sheetTool.SelectedLeader=null;
        await ExecuteAsync(DrawingSheetNoteCommands.AddNote(sheet.Id,made,text,noteEditorAt,height,border));
    }
    private async void OnNoteEditorKey(object? sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){e.Handled=true;await CloseNoteEditorAsync(false);}
        else if(e.Key==Key.Enter)
        {
            e.Handled=true;
            if(e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                var (text,caret)=DrawingNoteOptions.Insert(NoteEditor.Text,NoteEditor.CaretIndex,"\n");
                NoteEditor.Text=text;NoteEditor.CaretIndex=caret;
            }
            else await CloseNoteEditorAsync(true);
        }
    }
    /// <summary>Delete removes the chosen note, Esc lets it go, Enter makes the leader being added straight.</summary>
    private async void OnNoteKey(object? sender,KeyEventArgs e)
    {
        if(document is null||noteEditorOpen||closed||calculation is not null)return;
        if(e.Key==Key.Enter&&sheetTool.Tool==DrawingSheetTool.Leader&&Sheet is {} sheet&&sheetTool.FinishLeader(sheet) is {} command)
        {e.Handled=true;await ExecuteAsync(command);}
        else if(e.Key==Key.Delete&&Note is not null&&FocusManager?.GetFocusedElement() is not TextBox){e.Handled=true;await DeleteChosenNoteAsync();}
        else if(e.Key==Key.Escape&&!sheetTool.IsBusy&&sheetTool.SelectedNote is not null)
        {e.Handled=true;sheetTool.SelectedNote=null;sheetTool.SelectedLeader=null;ShowNoteFields();ShowCurrentPage();}
    }

    private async Task InsertNoteSymbolAsync(string symbol)
    {
        if(noteEditorOpen)
        {
            var (typed,at)=DrawingNoteOptions.Insert(NoteEditor.Text,NoteEditor.CaretIndex,symbol);
            NoteEditor.Text=typed;NoteEditor.CaretIndex=at;NoteEditor.Focus();return;
        }
        if(Note is null)return;
        var (text,caret)=DrawingNoteOptions.Insert(NoteText.Text,NoteText.CaretIndex,symbol);
        NoteText.Text=text;NoteText.CaretIndex=caret;
        await RunCommit(NoteText);
    }
    private async Task CommitNote()
    {
        if(Sheet is not {} sheet||Note is not {} note)return;
        double height=DrawingNoteOptions.TextHeight(NoteHeight.Text);
        var border=(NoteBorder.SelectedItem as DrawingNoteBorderOption)?.Border??note.Border;
        var text=NoteText.Text??"";
        if(DrawingSheetNotes.Normalize(text)==note.Text&&height==note.TextHeightMm&&border==note.Border)return;
        await ExecuteAsync(DrawingSheetNoteCommands.EditNote(sheet.Id,note.Id,text,height,border));
    }
    private async Task CommitLeader()
    {
        if(Sheet is not {} sheet||Note is not {} note||note.Leaders.FirstOrDefault(l=>l.Id==sheetTool.SelectedLeader) is not {} leader||
           NoteArrowhead.SelectedItem is not DrawingLeaderArrowheadOption choice||choice.Arrowhead==leader.Arrowhead)return;
        await ExecuteAsync(DrawingSheetNoteCommands.EditLeader(sheet.Id,note.Id,leader.Id,choice.Arrowhead,leader.BendMm));
    }
    private void AddNoteLeader(object? sender,RoutedEventArgs e)
    {
        if(Note is not {} note)return;
        try{sheetTool.StartLeader(note);Status.Text=sheetTool.Hint??"";ShowCurrentPage();}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private void ReselectNoteLeader(object? sender,RoutedEventArgs e)
    {
        if(Note is not {} note||sheetTool.SelectedLeader is not {} leader)return;
        sheetTool.StartLeader(note,leader);Status.Text=sheetTool.Hint??"";ShowCurrentPage();
    }
    private async void StraightenNoteLeader(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet||Note is not {} note||note.Leaders.FirstOrDefault(l=>l.Id==sheetTool.SelectedLeader) is not {} leader)return;
        await ExecuteAsync(DrawingSheetNoteCommands.EditLeader(sheet.Id,note.Id,leader.Id,leader.Arrowhead,null));
    }
    private async void RemoveNoteLeader(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet||Note is not {} note||sheetTool.SelectedLeader is not {} leader)return;
        sheetTool.SelectedLeader=null;
        await ExecuteAsync(DrawingSheetNoteCommands.RemoveLeader(sheet.Id,note.Id,leader));
    }
    private async void DeleteNote(object? sender,RoutedEventArgs e)=>await DeleteChosenNoteAsync();
    private async Task DeleteChosenNoteAsync()
    {
        if(Sheet is not {} sheet||Note is not {} note)return;
        sheetTool.SelectedNote=null;sheetTool.SelectedLeader=null;
        await ExecuteAsync(DrawingSheetNoteCommands.DeleteNote(sheet.Id,note.Id));
        if(!closed){ShowNoteFields();ShowCurrentPage();}
    }
}
