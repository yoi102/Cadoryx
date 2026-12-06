using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Cadoryx.Ava.Controls;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using SkiaSharp;

namespace Cadoryx.Ava.Services.Dialogs;

/// <summary>
/// A material's texture from a PNG or JPEG file (Cadoryx.wpf/Services/Dialogs/MaterialTextureImportService.cs): the file is chosen, checked
/// and decoded into straight (not premultiplied) RGBA bytes; the path is not kept. The WPF interface decodes with WPF's imaging; here Skia
/// decodes (the decoder Avalonia's own bitmaps use), because its codec gives the image's size before any pixel is decoded, as WPF's
/// delayed decoding does, and gives straight RGBA directly; an Avalonia bitmap is decoded whole first and premultiplied.
/// </summary>
public sealed class MaterialTextureImportService : IMaterialTextureImportService
{
    /// <summary>The largest file taken (64 MiB).</summary>
    internal const long MaximumFileLength=67_108_864;
    private static readonly byte[] PngSignature=[137,80,78,71,13,10,26,10];

    public async Task<ImportedMaterialTexture?> ImportAsync(CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var top=MainWindows.Owner as TopLevel??(DialogHosts.Root is {} root?TopLevel.GetTopLevel(root):null)??
            throw new InvalidOperationException("There is no window to show a file dialog in.");
        var files=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title=Strings.MaterialImportTexture,AllowMultiple=false,FileTypeFilter=CadFileDialogs.Types(Strings.MaterialTextureFilter)
        });
        if(files.Count==0||files[0].TryGetLocalPath() is not {} path)return null;
        return await Task.Run(()=>Read(path,token),token);
    }

    /// <summary>Reads a PNG or JPEG file (the two formats the picker offers) as RGBA bytes, after checking its length and its size in pixels.</summary>
    public static ImportedMaterialTexture Read(string path,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <=0 or >MaximumFileLength)throw new CadValidationException(Strings.MaterialTextureTooLarge);
        // Only the two formats the picker offers, known by their first bytes whatever the file is called.
        Span<byte> header=stackalloc byte[8];int count=stream.ReadAtLeast(header,header.Length,throwOnEndOfStream:false);stream.Position=0;
        bool png=count==8&&header.SequenceEqual(PngSignature),jpeg=count>=2&&header[0]==255&&header[1]==216;
        if(!png&&!jpeg)throw Unsupported();
        using var data=SKData.Create(stream)??throw Unsupported();
        using var codec=SKCodec.Create(data)??throw Unsupported();
        if(codec.EncodedFormat!=(png?SKEncodedImageFormat.Png:SKEncodedImageFormat.Jpeg)||codec.FrameCount>1)throw Unsupported();
        // The size is checked before the pixels are decoded.
        var size=codec.Info;CadTexturePayload.ValidateDimensions(size.Width,size.Height);
        token.ThrowIfCancellationRequested();
        var target=new SKImageInfo(size.Width,size.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        if(codec.GetPixels(target,out byte[] pixels)!=SKCodecResult.Success||pixels.Length!=checked(size.Width*size.Height*4))throw Unsupported();
        token.ThrowIfCancellationRequested();
        return new(size.Width,size.Height,pixels);
    }
    private static CadValidationException Unsupported()=>new(Strings.MaterialTextureUnsupported);
}
