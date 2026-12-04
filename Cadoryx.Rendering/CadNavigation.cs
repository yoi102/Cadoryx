namespace Cadoryx.Rendering;

/// <summary>
/// Which mouse buttons and modifier keys orbit, pan and zoom the 3D view (2026-12-04, after FreeCAD's navigation styles): people
/// who come from another program keep the hand they have. The wheel zooms, a right click opens the menu and a left click or
/// drag selects in every style.
/// </summary>
public enum CadNavigationStyle
{
    /// <summary>Middle drag pans, right drag orbits: the mapping the program has always had.</summary>
    Cadoryx,
    /// <summary>As Blender: middle drag orbits, with Shift it pans, with Ctrl it zooms.</summary>
    Blender,
    /// <summary>As SolidWorks: middle drag orbits, with Ctrl it pans, with Shift it zooms.</summary>
    SolidWorks,
    /// <summary>As FreeCAD's CAD style: middle drag pans, Shift and a right drag orbits, Ctrl and a right drag zooms.</summary>
    FreeCad
}

/// <summary>What a drag with a navigation button does.</summary>
public enum CadNavigationGesture { None, Orbit, Pan, Zoom }

public static class CadNavigation
{
    /// <summary>
    /// What a drag started with a button does in a style. <paramref name="button"/> is 1 for the middle and 2 for the right
    /// button (the left button never navigates); <paramref name="modifiers"/> are 1 Shift, 2 Ctrl, 4 Alt, as the viewport
    /// reports them. The gesture is the one of the press: letting a modifier go while dragging does not change it.
    /// </summary>
    public static CadNavigationGesture Gesture(CadNavigationStyle style,int button,int modifiers)
    {
        bool shift=(modifiers&1)!=0,control=(modifiers&2)!=0;
        return (style,button) switch
        {
            (CadNavigationStyle.Cadoryx,1)=>CadNavigationGesture.Pan,
            (CadNavigationStyle.Cadoryx,2)=>CadNavigationGesture.Orbit,
            (CadNavigationStyle.Blender,1)=>shift?CadNavigationGesture.Pan:control?CadNavigationGesture.Zoom:CadNavigationGesture.Orbit,
            (CadNavigationStyle.SolidWorks,1)=>control?CadNavigationGesture.Pan:shift?CadNavigationGesture.Zoom:CadNavigationGesture.Orbit,
            (CadNavigationStyle.FreeCad,1)=>CadNavigationGesture.Pan,
            (CadNavigationStyle.FreeCad,2)=>shift?CadNavigationGesture.Orbit:control?CadNavigationGesture.Zoom:CadNavigationGesture.None,
            _=>CadNavigationGesture.None
        };
    }

    /// <summary>
    /// The zoom of a zoom drag that moved by a number of pixels since its last step: up (a negative amount) comes closer, and
    /// 100 pixels are about 2.7 times. Steps multiply, so the drag's zoom depends only on where the mouse is.
    /// </summary>
    public static double DragZoomFactor(int deltaYPixels)=>Math.Exp(-deltaYPixels/100.0);
}
