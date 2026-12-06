using System.Buffers.Binary;
using Cadoryx.Ava.Controls;

namespace Cadoryx.Ava.Views.Viewport;

/// <summary>
/// The picture the native viewer wrote as an uncompressed BMP (24-bit, or 32-bit with or without bit fields), read as 32-bit BGRA rows from the
/// top: what the printer gets (<see cref="Win32PrintJob"/>), since the viewer writes pictures to files only.
/// </summary>
internal static class ViewPictureFile
{
    public static BgraPicture ReadBgra(string path)=>ReadBgra(File.ReadAllBytes(path));
    public static BgraPicture ReadBgra(ReadOnlySpan<byte> data)
    {
        if(data.Length<54||data[0]!='B'||data[1]!='M')throw new InvalidDataException("The view's picture is not a BMP file.");
        int offset=BinaryPrimitives.ReadInt32LittleEndian(data[10..]),header=BinaryPrimitives.ReadInt32LittleEndian(data[14..]);
        int width=BinaryPrimitives.ReadInt32LittleEndian(data[18..]),height=BinaryPrimitives.ReadInt32LittleEndian(data[22..]);
        int bits=BinaryPrimitives.ReadInt16LittleEndian(data[28..]),compression=BinaryPrimitives.ReadInt32LittleEndian(data[30..]);
        bool bottomUp=height>0;height=Math.Abs(height);
        if(width<=0||height==0||bits is not (24 or 32)||compression is not (0 or 3)||header<40)
            throw new InvalidDataException($"The view's picture has an unsupported format ({bits} bits, compression {compression}).");
        // The channels' masks: those of the header (bit fields) or the standard B, G, R, A of a 32-bit picture.
        uint red=0x00FF0000,green=0x0000FF00,blue=0x000000FF,alpha=0;
        if(compression==3&&data.Length>=14+40+12)
        {
            red=BinaryPrimitives.ReadUInt32LittleEndian(data[54..]);green=BinaryPrimitives.ReadUInt32LittleEndian(data[58..]);blue=BinaryPrimitives.ReadUInt32LittleEndian(data[62..]);
            if(header>=56&&data.Length>=70)alpha=BinaryPrimitives.ReadUInt32LittleEndian(data[66..]);
        }
        int bytes=bits/8,stride=(width*bytes+3)&~3;
        if(offset<0||(long)offset+(long)stride*height>data.Length)throw new InvalidDataException("The view's picture is shorter than its size.");
        var pixels=new byte[width*height*4];
        for(int y=0;y<height;y++)
        {
            var row=data.Slice(offset+(bottomUp?height-1-y:y)*stride,stride);
            for(int x=0;x<width;x++)
            {
                int target=(y*width+x)*4;
                if(bits==24){pixels[target]=row[x*3];pixels[target+1]=row[x*3+1];pixels[target+2]=row[x*3+2];pixels[target+3]=255;continue;}
                uint value=BinaryPrimitives.ReadUInt32LittleEndian(row[(x*4)..]);
                pixels[target]=Channel(value,blue);pixels[target+1]=Channel(value,green);pixels[target+2]=Channel(value,red);
                pixels[target+3]=alpha==0?(byte)255:Channel(value,alpha);
            }
        }
        return new(pixels,width,height);
    }
    private static byte Channel(uint value,uint mask)
    {
        if(mask==0)return 0;
        int shift=System.Numerics.BitOperations.TrailingZeroCount(mask);uint max=mask>>shift;
        return(byte)(((value&mask)>>shift)*255/max);
    }
}
