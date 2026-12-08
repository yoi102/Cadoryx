using Avalonia.Media;

namespace Cadoryx.Ava.Themes;

/// <summary>
/// The shadow of a filled button (Themes/Panels.axaml), as the WPF interface's raised button draws it: Material Design 5.4.0 gives it the
/// elevation Dp2, a drop shadow of black at 45 % with BlurRadius 5 and ShadowDepth 1.5 downwards, and on the pointer or the keyboard focus
/// darkens it to 100 % in 180 ms (ShadowAssist.Darken). Avalonia's box shadow measures its blur and offset otherwise than WPF's
/// DropShadowEffect: WPF draws that shadow as a blur of 3 here about 1 below (2026-12-08: the darkness of the pixels below, above and
/// beside a button in WPF's RenderTargetBitmap, .local/evidence/avalonia-buttonsize-20261208/tools/mdshadowprofile.ps1, against Skia's for
/// blurs of 1 to 7 and offsets of 0.5 to 1.25). The application draws through Skia on the GPU (ANGLE), which draws a box shadow half a
/// pixel smaller all round than Skia's CPU drawing in the tests does (the published pictures: 54 26 9 2 darker than the ground below a
/// button where the CPU draws 68 41 16 4 and WPF 66 41 19 7), so the shadow is spread by that half pixel; Viewport/PublishedLook checks
/// the published pictures against WPF's, Parity/ParityRenderingTests that the shadow is drawn at all.
/// </summary>
public static class ButtonShadows
{
    /// <summary>The blur of Avalonia's box shadow that draws Material Design's Dp2 drop shadow as WPF does.</summary>
    public const double Blur=3;
    /// <summary>How far down WPF draws the shadow of the ShadowDepth 1.5.</summary>
    public const double Depth=1;
    /// <summary>The half pixel by which Skia on the GPU draws a box shadow smaller than on the CPU.</summary>
    public const double Spread=0.5;

    /// <summary>The filled button's shadow at rest.</summary>
    public static readonly BoxShadows Raised=new(new BoxShadow{OffsetY=Depth,Blur=Blur,Spread=Spread,Color=Color.FromArgb(115,0,0,0)});
    /// <summary>The filled button's shadow on the pointer or the keyboard focus: darkened to the full black.</summary>
    public static readonly BoxShadows Darkened=new(new BoxShadow{OffsetY=Depth,Blur=Blur,Spread=Spread,Color=Colors.Black});
}
