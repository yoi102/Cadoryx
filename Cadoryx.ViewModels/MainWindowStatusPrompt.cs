using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;

namespace Cadoryx.ViewModels;

/// <summary>
/// The status bar says what the active document waits for only while it waits (2026-12-16, finding of the review of 12-15: "drag a
/// rectangle", the lasso's and the tools' prompts stayed there after the rectangle was drawn or the tool had ended). When the prompt shown is
/// over, what still waits is said again, else "Ready"; a result or an error told meanwhile stays.
/// </summary>
public partial class MainWindowViewModel
{
    // What the active document waited for when it was looked at last, as the status bar says it.
    private string[] prompts=[];

    private static string ShapePrompt(CadSelectionShape shape)=>shape==CadSelectionShape.Lasso?Strings.LassoSelectStatus:Strings.CircleSelectStatus;
    private static string MarkupPrompt(ViewMarkupKind tool)=>tool switch
    {
        ViewMarkupKind.Circle=>Strings.MarkupCircleHint,ViewMarkupKind.Cloud=>Strings.MarkupCloudHint,ViewMarkupKind.Freehand=>Strings.MarkupFreehandHint,
        ViewMarkupKind.Text=>Strings.MarkupTextHint,_=>Strings.MarkupRectangleHint
    };
    /// <summary>The modes of the document's view first, then its tool, then the turntable, which goes on beside any of them.</summary>
    private static string[] PromptsOf(CadDocumentViewModel? document)
    {
        if(document is not {IsDetached:false})return [];
        var asked=new List<string>();
        if(document.IsZoomWindowPending)asked.Add(Strings.ZoomWindowHint);
        if(document.SelectionShape!=CadSelectionShape.None)asked.Add(ShapePrompt(document.SelectionShape));
        if(document.IsWalking)asked.Add(Strings.WalkViewStatus);
        if(document.Review is {IsViewportMeasurement:true,ViewportMeasurementMode:ViewportMeasurementMode.AlignView})asked.Add(Strings.AlignViewHint);
        if(document.Markup.Tool is {} tool)asked.Add(MarkupPrompt(tool));
        if(document.ToolPrompt is {} waiting)asked.Add(waiting);
        if(document.IsTurntable)asked.Add(Strings.TurntableOnStatus);
        return [..asked];
    }
    private void FollowPrompts()
    {
        if(retranslating)return;
        var now=PromptsOf(ActiveDocument);
        if(prompts.Contains(StatusText)&&!now.Contains(StatusText))StatusText=now.FirstOrDefault()??Strings.Ready;
        prompts=now;
    }
    /// <summary>The document gone back to still waits: it asks again.</summary>
    private void ShowWaitingPrompt(){if(prompts is [{} waiting,..]&&!prompts.Contains(StatusText))StatusText=waiting;}
    private void RetranslatePrompts(int shown)
    {
        prompts=PromptsOf(ActiveDocument);
        if(shown>=0&&shown<prompts.Length)StatusText=prompts[shown];
    }
}
