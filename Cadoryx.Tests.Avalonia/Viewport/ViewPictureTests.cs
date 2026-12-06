using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Viewport;
using Xunit;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>The view's picture on paper (ViewPrintDocument), read from the viewer's file (ViewPictureFile), and the keys the view hands over.</summary>
public sealed class ViewPictureTests
{
    [Fact]
    public void ThePrintedPictureIsAsLargeAsThePrintableAreaLetsItBeInTheMiddle()
    {
        // A4 lying at 600 dpi, the printer printing all but about 4 mm round it; a picture of 1200 by 800.
        int paperWidth=7016,paperHeight=4961;int px=100,py=100,pw=6816,ph=4761;
        var (x,y,width,height)=ViewPrintDocument.Place(1200,800,paperWidth,paperHeight,px,py,pw,ph,600,600);
        Assert.Equal(1200.0/800,(double)width/height,2);
        Assert.True(x>=px&&y>=py&&x+width<=px+pw&&y+height<=py+ph,$"{x},{y} {width}x{height}");
        // It touches the area on one side and stands in its middle.
        Assert.True(Math.Abs(width-pw)<=1||Math.Abs(height-ph)<=1);
        Assert.True(Math.Abs(x+width/2.0-(px+pw/2.0))<=1);Assert.True(Math.Abs(y+height/2.0-(py+ph/2.0))<=1);

        // A printer that does not say where it prints: a margin of 10 mm is kept.
        var (ux,uy,uw,uh)=ViewPrintDocument.Place(800,1200,4961,7016,0,0,0,0,600,600);
        int margin=(int)Math.Floor(10/25.4*600);
        Assert.True(ux>=margin&&uy>=margin&&ux+uw<=4961-margin&&uy+uh<=7016-margin,$"{ux},{uy} {uw}x{uh}");
        Assert.Equal(800.0/1200,(double)uw/uh,2);
        Assert.Throws<ArgumentOutOfRangeException>(()=>ViewPrintDocument.Place(0,10,100,100,0,0,100,100,96,96));
    }

    private static byte[] Bmp(int width,int height,int bits,bool bottomUp,Func<int,int,(byte B,byte G,byte R,byte A)> pixel,bool bitFields=false)
    {
        int bytes=bits/8,stride=(width*bytes+3)&~3,header=bitFields?56:40,offset=14+header+(bitFields&&header==40?12:0);
        var data=new byte[offset+stride*height];
        data[0]=(byte)'B';data[1]=(byte)'M';
        BitConverter.GetBytes(data.Length).CopyTo(data,2);BitConverter.GetBytes(offset).CopyTo(data,10);
        BitConverter.GetBytes(header).CopyTo(data,14);BitConverter.GetBytes(width).CopyTo(data,18);BitConverter.GetBytes(bottomUp?height:-height).CopyTo(data,22);
        BitConverter.GetBytes((short)1).CopyTo(data,26);BitConverter.GetBytes((short)bits).CopyTo(data,28);BitConverter.GetBytes(bitFields?3:0).CopyTo(data,30);
        if(bitFields){BitConverter.GetBytes(0x00FF0000u).CopyTo(data,54);BitConverter.GetBytes(0x0000FF00u).CopyTo(data,58);BitConverter.GetBytes(0x000000FFu).CopyTo(data,62);BitConverter.GetBytes(0xFF000000u).CopyTo(data,66);}
        for(int y=0;y<height;y++)
            for(int x=0;x<width;x++)
            {
                int at=offset+(bottomUp?height-1-y:y)*stride+x*bytes;var (b,g,r,a)=pixel(x,y);
                data[at]=b;data[at+1]=g;data[at+2]=r;if(bytes==4)data[at+3]=a;
            }
        return data;
    }

    [Fact]
    public void TheViewersPictureIsReadAsBgraRowsFromTheTop()
    {
        static (byte,byte,byte,byte) Colour(int x,int y)=>((byte)(10*x),(byte)(20*y),(byte)(x+y),(byte)200);
        foreach(var (bits,bottomUp,fields) in new[]{(24,true,false),(32,false,false),(32,true,true)})
        {
            var picture=ViewPictureFile.ReadBgra(Bmp(3,2,bits,bottomUp,Colour,fields));
            Assert.Equal((3,2),(picture.Width,picture.Height));
            for(int y=0;y<2;y++)
                for(int x=0;x<3;x++)
                {
                    int at=(y*3+x)*4;var (b,g,r,a)=Colour(x,y);
                    Assert.Equal((b,g,r),(picture.Pixels[at],picture.Pixels[at+1],picture.Pixels[at+2]));
                    // Without an alpha mask the picture is opaque.
                    Assert.Equal(fields?a:(byte)255,picture.Pixels[at+3]);
                }
        }
        Assert.Throws<InvalidDataException>(()=>ViewPictureFile.ReadBgra(new byte[60]));
    }

    [AvaloniaFact]
    public void TheViewsVirtualKeysFindTheWindowsKeyBindings()
    {
        Assert.Equal(Key.A,ViewportKeys.KeyFromVirtualKey(0x41));Assert.Equal(Key.Z,ViewportKeys.KeyFromVirtualKey(0x5A));
        Assert.Equal(Key.D7,ViewportKeys.KeyFromVirtualKey(0x37));Assert.Equal(Key.NumPad1,ViewportKeys.KeyFromVirtualKey(0x61));
        Assert.Equal(Key.F11,ViewportKeys.KeyFromVirtualKey(0x7A));Assert.Equal(Key.Delete,ViewportKeys.KeyFromVirtualKey(0x2E));
        Assert.Equal(Key.OemTilde,ViewportKeys.KeyFromVirtualKey(0xC0));Assert.Equal(Key.None,ViewportKeys.KeyFromVirtualKey(0xFF));
        Assert.Equal(KeyModifiers.Shift|KeyModifiers.Control|KeyModifiers.Alt,ViewportKeys.ToKeyModifiers(7));
        var command=new CommunityToolkit.Mvvm.Input.RelayCommand(()=>{});
        KeyBinding[] bindings=[new(){Gesture=new KeyGesture(Key.S,KeyModifiers.Control)},new(){Gesture=new KeyGesture(Key.S,KeyModifiers.Control),Command=command},
            new(){Gesture=new KeyGesture(Key.S,KeyModifiers.Control|KeyModifiers.Shift),Command=command}];
        // The first binding with a command, for exactly these modifiers.
        Assert.Same(bindings[1],ViewportKeys.MatchingBinding(bindings,ViewportKeys.KeyFromVirtualKey(0x53),ViewportKeys.ToKeyModifiers(2)));
        Assert.Same(bindings[2],ViewportKeys.MatchingBinding(bindings,Key.S,ViewportKeys.ToKeyModifiers(3)));
        Assert.Null(ViewportKeys.MatchingBinding(bindings,Key.S,KeyModifiers.None));
        Assert.Null(ViewportKeys.MatchingBinding(bindings,Key.None,KeyModifiers.Control));
    }
}
