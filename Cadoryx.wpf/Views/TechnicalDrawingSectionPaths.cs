using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Drawings;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.wpf.Views;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): stepped and aligned sections, as in Cadoryx.Avalonia. They are kinds of
/// view to add, drawn on the selected view a corner at a click (see <see cref="DrawingSheetInteraction"/>): Enter or a double-click ends
/// a stepped line, Backspace or Ctrl+Z takes back a corner, Esc gives the line up. A section's cutting line is drawn again in place,
/// as the kind chosen (straight, stepped or aligned).
/// </summary>
public partial class TechnicalDrawingWindow
{
    /// <summary>Puts the stepped and aligned sections after the section in the list of kinds.</summary>
    private void AddSectionPathChoices()
    {
        var choices=KindChoice.Items.OfType<ViewChoice>().ToList();int at=choices.FindIndex(c=>c.Kind==DrawingViewKind.Section)+1;
        choices.InsertRange(at,[new(DrawingViewKind.Section,Strings.DrawingViewSteppedSection,DrawingSectionPathKind.Stepped),
            new(DrawingViewKind.Section,Strings.DrawingViewAlignedSection,DrawingSectionPathKind.Aligned)]);
        KindChoice.ItemsSource=choices.ToArray();KindChoice.SelectedIndex=0;
    }

    /// <summary>The selected section's cutting line drawn again on its parent, as the kind chosen above, keeping the section.</summary>
    private void RedrawSectionLine(object sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet||View is not {Kind:DrawingViewKind.Section,ParentView:{} parentId} view)return;
        InspectorTabs.SelectedIndex=1;
        try
        {
            var parent=sheet.Views.FirstOrDefault(v=>v.Id==parentId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var shape=KindChoice.SelectedItem is ViewChoice{Kind:DrawingViewKind.Section} choice?choice.Path:view.SectionPath?.Kind;
            sheetTool.StartLine(parent,DrawingViewKind.Section,shape,view.Id);
            Status.Text=sheetTool.Hint??"";ShowCurrentPage();
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }

    /// <summary>Enter ends a stepped cutting line; Backspace or Ctrl+Z takes back its last corner (not while a box is being typed in).</summary>
    private void OnSectionLineKey(object sender,KeyEventArgs e)
    {
        if(sheetTool.Tool!=DrawingSheetTool.Line||e.OriginalSource is TextBoxBase)return;
        try
        {
            if(e.Key==Key.Enter&&sheetTool.LineShape is not null&&!sheetTool.LineEnded){e.Handled=true;sheetTool.FinishLine();}
            else if(e.Key==Key.Back||e.Key==Key.Z&&Keyboard.Modifiers==ModifierKeys.Control){if(!sheetTool.Back())return;e.Handled=true;}
            else return;
            Status.Text=sheetTool.Hint??"";
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
        ShowCurrentPage();
    }
}
