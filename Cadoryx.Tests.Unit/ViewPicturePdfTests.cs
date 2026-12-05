using System.IO.Compression;
using System.Text;
using Cadoryx.IO.Views;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (FreeCAD's "Export PDF"): a picture of the 3D view becomes one A4 page, turned the way the picture is, the
/// picture as large as fits inside the margins and in the middle.
/// </summary>
public sealed class ViewPicturePdfTests
{
    [Theory]
    [InlineData(1600,900,297,210)][InlineData(900,1600,210,297)][InlineData(800,800,210,297)][InlineData(801,800,297,210)]
    public void ThePageLiesWhenThePictureIsWiderThanTall(int width,int height,double pageWidth,double pageHeight)=>
        Assert.Equal((pageWidth,pageHeight),ViewPicturePdf.Page(width,height));

    [Theory]
    // Wider than the place: full width, in the middle of the height.
    [InlineData(200,100,10,10,100,100,10,35,100,50)]
    // Taller than the place: full height, in the middle of the width.
    [InlineData(100,200,10,10,100,100,35,10,50,100)]
    // The same proportions: all of it. A small picture is enlarged, a large one reduced.
    [InlineData(10,5,0,0,200,100,0,0,200,100)][InlineData(4000,2000,0,0,200,100,0,0,200,100)]
    public void ThePictureIsAsLargeAsFitsAndInTheMiddle(double w,double h,double x,double y,double width,double height,double ex,double ey,double ew,double eh)
    {
        var placed=ViewPicturePdf.Fit(w,h,x,y,width,height);
        Assert.Equal(ex,placed.X,9);Assert.Equal(ey,placed.Y,9);Assert.Equal(ew,placed.Width,9);Assert.Equal(eh,placed.Height,9);
        // Its proportions are kept.
        Assert.Equal(w/h,placed.Width/placed.Height,9);
    }

    [Fact]
    public void SizesThatAreNotSizesAreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(()=>ViewPicturePdf.Page(0,10));Assert.Throws<ArgumentOutOfRangeException>(()=>ViewPicturePdf.Page(10,-1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>ViewPicturePdf.Fit(0,1,0,0,1,1));Assert.Throws<ArgumentOutOfRangeException>(()=>ViewPicturePdf.Fit(1,double.NaN,0,0,1,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>ViewPicturePdf.Fit(1,1,0,0,0,1));
        Assert.Throws<ArgumentException>(()=>ViewPicturePdf.Write(" ","a.pdf","t"));Assert.Throws<ArgumentException>(()=>ViewPicturePdf.Write("a.png"," ","t"));
    }

    [Theory][InlineData(320,180,297,210)][InlineData(180,320,210,297)]
    public void ThePdfHasOnePageOfA4WithThePictureAndTheDocumentsName(int width,int height,double pageWidth,double pageHeight)
    {
        string folder=Directory.CreateTempSubdirectory("cadoryx-pdf-").FullName;
        try
        {
            string picture=Path.Combine(folder,"view.png"),path=Path.Combine(folder,"view.pdf");
            File.WriteAllBytes(picture,Png(width,height));
            // A file that is there is replaced.
            File.WriteAllText(path,"an older file");
            ViewPicturePdf.Write(picture,path,"支架 bracket");

            Assert.Equal("%PDF-",Encoding.ASCII.GetString(File.ReadAllBytes(path),0,5));
            using(var pdf=PdfReader.Open(path,PdfDocumentOpenMode.Import))
            {
                var page=Assert.Single(pdf.Pages.Cast<PdfSharp.Pdf.PdfPage>());
                Assert.Equal(pageWidth,page.Width.Millimeter,1);Assert.Equal(pageHeight,page.Height.Millimeter,1);
                Assert.Equal("支架 bracket",pdf.Info.Title);Assert.Equal("Cadoryx",pdf.Info.Creator);
            }
            // The picture is in the file as a picture, in its own size.
            string text=Encoding.Latin1.GetString(File.ReadAllBytes(path));
            Assert.Matches(@"/Subtype\s*/Image",text);Assert.Matches($@"/Width\s+{width}\b",text);Assert.Matches($@"/Height\s+{height}\b",text);
            // Nothing is left beside it.
            Assert.Equal(new[]{"view.pdf","view.png"},Directory.GetFiles(folder).Select(Path.GetFileName).Order());

            // A picture that cannot be read: the error is thrown, and the file that was there stays as it was.
            byte[] before=File.ReadAllBytes(path);
            Assert.ThrowsAny<Exception>(()=>ViewPicturePdf.Write(Path.Combine(folder,"missing.png"),path,"t"));
            Assert.Equal(before,File.ReadAllBytes(path));
            Assert.Equal(new[]{"view.pdf","view.png"},Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        }
        finally{Directory.Delete(folder,true);}
    }

    /// <summary>A PNG of plain 24-bit colour, written by hand: the unit tests have no imaging library.</summary>
    internal static byte[] Png(int width,int height)
    {
        using var raw=new MemoryStream();
        for(int y=0;y<height;y++)
        {
            raw.WriteByte(0);
            for(int x=0;x<width;x++){raw.WriteByte((byte)(x*255/width));raw.WriteByte((byte)(y*255/height));raw.WriteByte(128);}
        }
        using var packed=new MemoryStream();
        using(var zlib=new ZLibStream(packed,CompressionLevel.Fastest,true))zlib.Write(raw.ToArray());
        using var png=new MemoryStream();
        png.Write([0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A]);
        static byte[] BigEndian(uint value)=>[(byte)(value>>24),(byte)(value>>16),(byte)(value>>8),(byte)value];
        void Chunk(string type,byte[] data)
        {
            byte[] body=[..Encoding.ASCII.GetBytes(type),..data];
            uint crc=0xFFFFFFFFu;
            foreach(byte b in body){crc^=b;for(int i=0;i<8;i++)crc=(crc&1)!=0?(crc>>1)^0xEDB88320u:crc>>1;}
            png.Write(BigEndian((uint)data.Length));png.Write(body);png.Write(BigEndian(~crc));
        }
        Chunk("IHDR",[..BigEndian((uint)width),..BigEndian((uint)height),8,2,0,0,0]);
        Chunk("IDAT",packed.ToArray());
        Chunk("IEND",[]);
        return png.ToArray();
    }
}
