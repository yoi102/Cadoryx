using Cadoryx.Rendering;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// 2026-12-04, second batch (the hand of FreeCAD and Blender): which button and modifier orbits, pans and zooms in each navigation
/// style. Buttons: 1 middle, 2 right; modifiers: 1 Shift, 2 Ctrl, 4 Alt.
/// </summary>
public sealed class NavigationStyleTests
{
    private const CadNavigationGesture None=CadNavigationGesture.None,Orbit=CadNavigationGesture.Orbit,Pan=CadNavigationGesture.Pan,Zoom=CadNavigationGesture.Zoom;

    [Theory]
    // The program's own: middle pans, right orbits, whatever modifier is held (as before the styles).
    [InlineData(CadNavigationStyle.Cadoryx,1,0,Pan)][InlineData(CadNavigationStyle.Cadoryx,1,1,Pan)][InlineData(CadNavigationStyle.Cadoryx,1,2,Pan)]
    [InlineData(CadNavigationStyle.Cadoryx,2,0,Orbit)][InlineData(CadNavigationStyle.Cadoryx,2,1,Orbit)][InlineData(CadNavigationStyle.Cadoryx,2,2,Orbit)]
    // Blender: middle orbits, Shift pans, Ctrl zooms; the right button only opens the menu.
    [InlineData(CadNavigationStyle.Blender,1,0,Orbit)][InlineData(CadNavigationStyle.Blender,1,1,Pan)][InlineData(CadNavigationStyle.Blender,1,2,Zoom)]
    [InlineData(CadNavigationStyle.Blender,2,0,None)][InlineData(CadNavigationStyle.Blender,2,1,None)]
    // SolidWorks: middle orbits, Ctrl pans, Shift zooms.
    [InlineData(CadNavigationStyle.SolidWorks,1,0,Orbit)][InlineData(CadNavigationStyle.SolidWorks,1,2,Pan)][InlineData(CadNavigationStyle.SolidWorks,1,1,Zoom)]
    [InlineData(CadNavigationStyle.SolidWorks,2,0,None)]
    // FreeCAD's CAD style: middle pans, Shift+right orbits, Ctrl+right zooms, a plain right drag does nothing.
    [InlineData(CadNavigationStyle.FreeCad,1,0,Pan)][InlineData(CadNavigationStyle.FreeCad,1,1,Pan)]
    [InlineData(CadNavigationStyle.FreeCad,2,1,Orbit)][InlineData(CadNavigationStyle.FreeCad,2,2,Zoom)][InlineData(CadNavigationStyle.FreeCad,2,0,None)]
    public void EachStyleMapsItsButtonsAndModifiers(CadNavigationStyle style,int button,int modifiers,CadNavigationGesture expected)=>
        Assert.Equal(expected,CadNavigation.Gesture(style,button,modifiers));

    [Fact]
    public void TheLeftButtonNeverNavigatesAndEveryStyleCanOrbitPanAndZoomOrUseTheWheel()
    {
        foreach(var style in Enum.GetValues<CadNavigationStyle>())
        {
            for(int modifiers=0;modifiers<8;modifiers++)Assert.Equal(None,CadNavigation.Gesture(style,0,modifiers));
            var reachable=new HashSet<CadNavigationGesture>();
            foreach(int button in new[]{1,2})for(int modifiers=0;modifiers<4;modifiers++)reachable.Add(CadNavigation.Gesture(style,button,modifiers));
            Assert.Contains(Orbit,reachable);Assert.Contains(Pan,reachable);
        }
    }

    [Fact]
    public void AZoomDragComesCloserUpwardsAndItsStepsMultiply()
    {
        Assert.Equal(1,CadNavigation.DragZoomFactor(0));
        Assert.True(CadNavigation.DragZoomFactor(-50)>1);Assert.True(CadNavigation.DragZoomFactor(50)<1);
        // Up and down by the same amount comes back; two steps are one of their sum.
        Assert.Equal(1,CadNavigation.DragZoomFactor(-70)*CadNavigation.DragZoomFactor(70),12);
        Assert.Equal(CadNavigation.DragZoomFactor(-100),CadNavigation.DragZoomFactor(-30)*CadNavigation.DragZoomFactor(-70),12);
        Assert.Equal(Math.E,CadNavigation.DragZoomFactor(-100),12);
    }
}
