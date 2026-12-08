using Avalonia.Media;

namespace Cadoryx.Ava.Themes;

/// <summary>
/// The colours the WPF interface derives from its primary colour, as Material Design's palette does with MahApps' bundled theme and its
/// colour adjustment (Cadoryx.wpf/App.xaml: ColorAdjustment Contrast Medium, DesiredContrastRatio 4.0), so that the same setting gives the
/// same colours here (the WPF interface's own brushes as it resolved them, 2026-12-08: .local/evidence/avalonia-look-20261208/wpf-look):
/// <list type="bullet">
/// <item>the primary on a theme's background, lightened (on a dark background) or darkened (on a light one) in CIELAB lightness until it
/// stands out from the background by 4:1: #3F51B5 stays on the light #F1F1F1 and becomes #7F86F2 on the dark #323232
/// (MaterialDesign.Brush.Primary), the colour of the flat buttons' text and of the filled buttons; the secondary likewise: #03A9F4 becomes
/// #007AC1 on the light background and stays on the dark (MaterialDesign.Brush.Secondary, the flat secondary buttons' text);</item>
/// <item>the darker primary, 18 lower in lightness: #002984 (MaterialDesign.Brush.Primary.Dark, the main window's title bar);</item>
/// <item>black or white on the primary, whichever stands out more (MaterialDesign.Brush.Primary.Foreground: white on #3F51B5, black on
/// #7F86F2).</item>
/// </list>
/// </summary>
public static class PrimaryPalette
{
    /// <summary>The contrast the WPF interface asks of its primary against the theme's background.</summary>
    public const double DesiredContrast=4.0;
    // How far past the desired contrast an adjusted colour may stand (Material Design's tolerance).
    private const double ContrastTolerance=0.1;
    // Material Design's lightness step (ColorManipulation's Kn).
    private const double LightnessStep=18;

    /// <summary>
    /// A colour of the palette (the primary, the secondary) as it is shown on <paramref name="background"/>: unchanged where it stands out
    /// enough, else shifted in lightness until it stands out by 4:1 to 4.1:1, as Material Design's EnsureContrastRatio searches: a whole
    /// step of lightness away from the background, then half the last step back or on each time the contrast passes the range, every shift
    /// taken from the colour as given. A plain search in tenths of a step found the same primaries (#7F86F2 on #323232) but #007BC2 for the
    /// secondary #03A9F4 on #F1F1F1, which the WPF interface shows as #007AC1 (2026-12-08).
    /// </summary>
    public static Color Adjusted(Color colour,Color background)
    {
        double ratio=Contrast(colour,background);
        if(ratio>DesiredContrast)return colour;
        bool darken=Contrast(background,Colors.Black)>Contrast(background,Colors.White);
        var lab=ToLab(colour);
        var adjusted=colour;
        double offset=0;double? step=null;
        for(int i=0;i<200&&(ratio<DesiredContrast||ratio>DesiredContrast+ContrastTolerance)&&adjusted!=Colors.White&&adjusted!=Colors.Black;i++)
        {
            // A positive step darkens, a negative one lightens; further from the background while the contrast is short of the range,
            // back towards it (by half the last step) once it is past it.
            if(ratio<DesiredContrast)
            {
                if(darken){if(step<0)step/=-2;else step??=1;}
                else{if(step>0)step/=-2;else step??=-1;}
            }
            else if(darken){if(step>0)step/=-2;}
            else if(step<0)step/=-2;
            offset+=step!.Value;
            adjusted=FromLab(lab.L-LightnessStep*offset,lab.A,lab.B,colour.A);
            ratio=Contrast(adjusted,background);
        }
        return adjusted;
    }
    /// <summary>The darker primary (Material Design's Darken: lightness −18).</summary>
    public static Color Darker(Color primary){var lab=ToLab(primary);return FromLab(lab.L-LightnessStep,lab.A,lab.B,primary.A);}
    /// <summary>Black or white on <paramref name="colour"/>, whichever stands out more.</summary>
    public static Color On(Color colour)=>Contrast(colour,Colors.Black)>=Contrast(colour,Colors.White)?Colors.Black:Colors.White;

    /// <summary>
    /// How strong Material Design's ripple is (its Ripple's MousePressed state: the feedback at 26 %, spreading from the point pressed over
    /// the button in 1.2 s); here the whole button takes it at once.
    /// </summary>
    public const double RippleOpacity=0.26;
    /// <summary>A flat or outlined button pressed: its 16 % shade on the pointer under the ripple of its text colour, 1 − 0.84 × 0.74.</summary>
    public const double PressedOpacity=0.38;
    /// <summary>A filled button pressed: the raised button's white ripple (RippleAssist.Feedback #FFFFFF) at 26 % over the primary.</summary>
    public static Color Pressed(Color primary)
    {
        byte Mix(byte c)=>(byte)Math.Round(c+(255-c)*RippleOpacity,MidpointRounding.AwayFromZero);
        return Color.FromArgb(primary.A,Mix(primary.R),Mix(primary.G),Mix(primary.B));
    }

    /// <summary>The contrast ratio of two colours (WCAG: (L1+0.05)/(L2+0.05) of their relative luminances).</summary>
    public static double Contrast(Color a,Color b)
    {
        double x=Luminance(a)+0.05,y=Luminance(b)+0.05;
        return Math.Max(x,y)/Math.Min(x,y);
    }
    private static double Luminance(Color c)=>0.2126*Linear(c.R)+0.7152*Linear(c.G)+0.0722*Linear(c.B);
    private static double Linear(byte channel){double c=channel/255.0;return c<=0.04045?c/12.92:Math.Pow((c+0.055)/1.055,2.4);}
    private static byte Gamma(double linear)
    {
        double c=linear<=0.0031308?12.92*linear:1.055*Math.Pow(linear,1/2.4)-0.055;
        return (byte)Math.Round(Math.Clamp(c*255,0,255));
    }

    // CIELAB under D65, as Material Design's ColorManipulation converts.
    private const double Xn=0.950470,Yn=1,Zn=1.088830,T0=4.0/29,T1=6.0/29,T2=3*T1*T1,T3=T1*T1*T1;
    private static double F(double t)=>t>T3?Math.Cbrt(t):t/T2+T0;
    private static double FInverse(double t)=>t>T1?t*t*t:T2*(t-T0);
    private readonly record struct Lab(double L,double A,double B);
    private static Lab ToLab(Color c)
    {
        double r=Linear(c.R),g=Linear(c.G),b=Linear(c.B);
        double x=(0.4124564*r+0.3575761*g+0.1804375*b)/Xn,y=(0.2126729*r+0.7151522*g+0.0721750*b)/Yn,z=(0.0193339*r+0.1191920*g+0.9503041*b)/Zn;
        double fy=F(y);
        return new(116*fy-16,500*(F(x)-fy),200*(fy-F(z)));
    }
    private static Color FromLab(double l,double a,double b,byte alpha)
    {
        double fy=(l+16)/116,fx=fy+a/500,fz=fy-b/200;
        double x=Xn*FInverse(fx),y=Yn*FInverse(fy),z=Zn*FInverse(fz);
        double r=3.2404542*x-1.5371385*y-0.4985314*z,g=-0.9692660*x+1.8760108*y+0.0415560*z,bl=0.0556434*x-0.2040259*y+1.0572252*z;
        return Color.FromArgb(alpha,Gamma(r),Gamma(g),Gamma(bl));
    }
}
