using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.ViewModels;

/// <summary>One entry of the status bar's hints: the mouse button or keys, and what they do now.</summary>
public sealed record InputHint(string Keys,string Action);

/// <summary>
/// What the mouse and the keys do in the 3D view right now (2026-12-04, as Blender's status bar shows it): the click of the
/// current tool or mode first, then the navigation of the chosen navigation style. The texts are in the interface language.
/// </summary>
public static class ViewportInputHints
{
    /// <summary>How the 3D view is turned, moved and zoomed in a navigation style: what the start page shows before a view is open.</summary>
    public static IReadOnlyList<InputHint> Navigation(CadoryxNavigationStyle style)
    {
        string middle=Strings.HintMiddleButton,right=Strings.HintRightButton;
        InputHint[] buttons=style switch
        {
            CadoryxNavigationStyle.Blender=>[new(middle,Strings.HintOrbit),new("Shift+"+middle,Strings.HintPan),new("Ctrl+"+middle,Strings.HintZoom)],
            CadoryxNavigationStyle.SolidWorks=>[new(middle,Strings.HintOrbit),new("Ctrl+"+middle,Strings.HintPan),new("Shift+"+middle,Strings.HintZoom)],
            CadoryxNavigationStyle.FreeCad=>[new(middle,Strings.HintPan),new("Shift+"+right,Strings.HintOrbit),new("Ctrl+"+right,Strings.HintZoom)],
            _=>[new(middle,Strings.HintPan),new(right,Strings.HintOrbit)]
        };
        return [..buttons,new(Strings.HintWheel,Strings.HintZoom)];
    }

    public static IReadOnlyList<InputHint> For(CadDocumentViewModel? document,CadoryxNavigationStyle style)
    {
        if(document is null)return [];
        var hints=new List<InputHint>();
        string left=Strings.HintLeftButton;
        bool modal=true;
        // A move or a turn steered from the keyboard has the keys and the mouse to itself; only the wheel still zooms.
        if(document.IsKeyedTransform)
            return [new("X Y Z",Strings.HintChooseAxis),new("0–9",Strings.HintTypeAmount),new("Ctrl",Strings.HintSteps),new("Enter",Strings.HintConfirm),new("Esc",Strings.HintCancel),
                new(Strings.HintWheel,Strings.HintZoom)];
        // What the left button does, by the mode that takes it first in the view.
        if(document.IsZoomWindowPending){hints.Add(new(Strings.HintLeftDrag,Strings.HintZoomWindow));hints.Add(new("Esc",Strings.HintCancel));}
        else if(document.Markup.Tool is {} markup)
        {
            hints.Add(markup==Cadoryx.Rendering.ViewMarkupKind.Text?new(left,Strings.HintPlaceNote):new(Strings.HintLeftDrag,Strings.HintDrawMark));
            hints.Add(new("Esc",Strings.HintEnd));
        }
        else if(document.IsModelPickPending||document.IsSketchFacePickPending||document.IsDrawingDatumPickPending)
        {hints.Add(new(left,Strings.HintPickFaceOrEdge));hints.Add(new("Esc",Strings.HintCancel));}
        else if(document.Review.IsViewportMeasurement){hints.Add(new(left,Strings.HintPickPoint));hints.Add(new("Esc",Strings.HintEnd));}
        else if(document.IsViewportSketching)
        {hints.Add(new(left,Strings.HintPlacePoint));hints.Add(new("Enter",Strings.HintFinish));hints.Add(new("Esc",Strings.HintCancel));}
        else if(document.IsViewportConstructing){hints.Add(new(left,Strings.HintPlacePoint));hints.Add(new("Esc",Strings.HintCancel));}
        else if(document.Review.IsViewportSection){hints.Add(new(Strings.HintLeftDrag,Strings.HintMoveSection));hints.Add(new("Esc",Strings.HintEnd));}
        else{modal=false;hints.Add(new(left,Strings.HintSelect));}
        // The navigation, which goes on in every mode.
        hints.AddRange(Navigation(style));
        // The menu and the keys of the plain view; a mode shows its own keys instead.
        if(!modal)
        {
            hints.Add(new(Strings.HintRightClick,Strings.HintMenu));
            // What is selected can be hidden, and moved or turned from the keyboard.
            if(document.Selection.Items.Any()){hints.Add(new("H",Strings.HintHide));hints.Add(new("G",Strings.HintMove));hints.Add(new("R",Strings.HintTurn));}
        }
        return hints;
    }
}
