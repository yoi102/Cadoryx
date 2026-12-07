using System.Buffers.Binary;
using System.IO.Compression;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>
/// A PNG as Avalonia's <c>RenderTargetBitmap.Save</c> writes one (8 bits a channel, RGB or RGBA, not interlaced), read into ARGB values
/// row by row from the top. The headless test platform draws nothing, so it cannot read pictures; this is enough for the published
/// application's pictures.
/// </summary>
internal sealed class PngPicture
{
    public int Width {get;}
    public int Height {get;}
    /// <summary>0xAARRGGBB, row by row from the top.</summary>
    public uint[] Pixels {get;}
    private PngPicture(int width,int height,uint[] pixels){Width=width;Height=height;Pixels=pixels;}
    public uint this[int x,int y]=>Pixels[y*Width+x];

    public static PngPicture Read(string path)
    {
        var data=File.ReadAllBytes(path);
        ReadOnlySpan<byte> signature=[0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A];
        if(!data.AsSpan(0,8).SequenceEqual(signature))throw new InvalidDataException($"{Path.GetFileName(path)} is not a PNG.");
        int width=0,height=0,colourType=-1;
        using var compressed=new MemoryStream();
        for(int at=8;at+8<=data.Length;)
        {
            int length=BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
            var type=System.Text.Encoding.ASCII.GetString(data,at+4,4);
            var body=data.AsSpan(at+8,length);
            switch(type)
            {
                case "IHDR":
                    width=BinaryPrimitives.ReadInt32BigEndian(body);height=BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                    int depth=body[8];colourType=body[9];int interlace=body[12];
                    if(depth!=8||colourType is not (2 or 6)||interlace!=0)
                        throw new InvalidDataException($"{Path.GetFileName(path)}: depth {depth}, colour type {colourType}, interlace {interlace} is not read here.");
                    break;
                case "IDAT":compressed.Write(body);break;
            }
            if(type=="IEND")break;
            at+=12+length;
        }
        int channels=colourType==6?4:3,stride=width*channels;
        var raw=new byte[(stride+1)*height];
        compressed.Position=0;
        using(var inflater=new ZLibStream(compressed,CompressionMode.Decompress))inflater.ReadExactly(raw);
        var pixels=new uint[width*height];
        var previous=new byte[stride];var row=new byte[stride];
        for(int y=0;y<height;y++)
        {
            int filter=raw[y*(stride+1)];
            Array.Copy(raw,y*(stride+1)+1,row,0,stride);
            for(int i=0;i<stride;i++)
            {
                int left=i>=channels?row[i-channels]:0,up=previous[i],upLeft=i>=channels?previous[i-channels]:0;
                row[i]=(byte)(row[i]+filter switch
                {
                    0=>0,
                    1=>left,
                    2=>up,
                    3=>(left+up)/2,
                    4=>Paeth(left,up,upLeft),
                    _=>throw new InvalidDataException($"{Path.GetFileName(path)}: filter {filter} in row {y}.")
                });
            }
            for(int x=0;x<width;x++)
            {
                int p=x*channels;
                uint alpha=channels==4?row[p+3]:255u;
                pixels[y*width+x]=alpha<<24|(uint)row[p]<<16|(uint)row[p+1]<<8|row[p+2];
            }
            (previous,row)=(row,previous);
        }
        return new PngPicture(width,height,pixels);
    }
    private static int Paeth(int a,int b,int c)
    {
        int p=a+b-c,pa=Math.Abs(p-a),pb=Math.Abs(p-b),pc=Math.Abs(p-c);
        return pa<=pb&&pa<=pc?a:pb<=pc?b:c;
    }
}
