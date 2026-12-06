using Avalonia.Headless.XUnit;
using Cadoryx.Ava.Services;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Ava.Views.Settings;
using Cadoryx.Db;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>The hosts and services of this group in the application's composition, and the texture import (Cadoryx.wpf/Services/Dialogs).</summary>
[Collection(DialogsCollection.Name)]
public sealed class DialogServicesTests
{
    [Fact]
    public void TheGroupsHostsReplaceTheStandIns()
    {
        using var data=new TestUserData();
        var collection=new ServiceCollection();
        AppComposition.ConfigureServices(collection,Path.Combine(data.Folder,"recovery"));
        using var services=collection.BuildServiceProvider();
        Assert.IsType<DocumentSettingsHost>(services.GetRequiredService<IDocumentSettingsHost>());
        Assert.IsType<DeliveryHost>(services.GetRequiredService<IDeliveryHost>());
        Assert.IsType<RecoveryDialogService>(services.GetRequiredService<IRecoveryDialogService>());
        Assert.IsType<DocumentResourcesDialogService>(services.GetRequiredService<IDocumentResourcesDialogService>());
        Assert.IsType<MaterialTextureImportService>(services.GetRequiredService<IMaterialTextureImportService>());
        Assert.IsType<PdmVaultHost>(services.GetRequiredService<IPdmVaultHost>());
        // The views the dialog hosts find by their view models.
        Assert.Contains(typeof(ApplicationSettingsViewModel),ViewRegistry.ViewModels);
        Assert.Contains(typeof(DocumentResourcesViewModel),ViewRegistry.ViewModels);
        Assert.Contains(typeof(RecoveryCenterViewModel),ViewRegistry.ViewModels);
    }

    [AvaloniaFact]
    public void TheApplicationSettingsViewModelHasTheSettingsDialogAsItsView()
    {
        var model=new ApplicationSettingsViewModel(CadoryxApplicationSettings.CreateDefault(),new NoStore(),_=>{});
        Assert.IsType<ApplicationSettingsWindow>(ViewRegistry.Create(model));
    }

    private static ImportedMaterialTexture Read(string path)=>MaterialTextureImportService.Read(path,TestContext.Current.CancellationToken);
    /// <summary>A file of <paramref name="bytes"/> in a folder of its own.</summary>
    private static string File(TestUserData data,string name,byte[] bytes){var path=Path.Combine(data.Folder,name);System.IO.File.WriteAllBytes(path,bytes);return path;}
    private static byte[] Encode(SKBitmap bitmap,SKEncodedImageFormat format,int quality=100)
    {
        using var image=SKImage.FromBitmap(bitmap);using var encoded=image.Encode(format,quality);return encoded.ToArray();
    }

    [Fact]
    public void APngTextureIsReadAsStraightRgba()
    {
        using var data=new TestUserData();
        using var bitmap=new SKBitmap(new SKImageInfo(3,2,SKColorType.Rgba8888,SKAlphaType.Unpremul));
        var colors=new[]{new SKColor(255,0,0,255),new SKColor(0,255,0,255),new SKColor(0,0,255,255),new SKColor(10,20,30,128),new SKColor(255,255,255,0),new SKColor(1,2,3,255)};
        for(int i=0;i<colors.Length;i++)bitmap.SetPixel(i%3,i/3,colors[i]);
        var texture=Read(File(data,"t.png",Encode(bitmap,SKEncodedImageFormat.Png)));
        Assert.Equal(3,texture.Width);Assert.Equal(2,texture.Height);
        var pixels=texture.CopyPixels();
        Assert.Equal(new byte[]{255,0,0,255, 0,255,0,255, 0,0,255,255, 10,20,30,128},pixels[..16]);
        Assert.Equal(new byte[]{1,2,3,255},pixels[20..24]);
        // The texture's size is what the material shows.
        var appearance=new MaterialAppearanceEditorViewModel();appearance.Import(texture);
        Assert.Equal("3 × 2",appearance.TextureSummary);
    }

    [Fact]
    public void AJpegTextureIsReadWhateverItsName()
    {
        using var data=new TestUserData();
        using var bitmap=new SKBitmap(new SKImageInfo(8,8,SKColorType.Rgba8888,SKAlphaType.Unpremul));
        bitmap.Erase(new SKColor(200,40,40));
        var texture=Read(File(data,"t.data",Encode(bitmap,SKEncodedImageFormat.Jpeg)));
        Assert.Equal(8,texture.Width);Assert.Equal(8,texture.Height);
        var pixel=texture.CopyPixels()[..4];
        Assert.InRange(pixel[0],190,210);Assert.InRange(pixel[1],30,50);Assert.InRange(pixel[2],30,50);Assert.Equal(255,pixel[3]);
    }

    [Fact]
    public void OnlyPngAndJpegWithinTheLimitsAreTaken()
    {
        using var data=new TestUserData();
        // An empty file is too small, as the WPF interface says.
        Assert.Equal(Strings.MaterialTextureTooLarge,Assert.Throws<CadValidationException>(()=>Read(File(data,"empty.png",[]))).Message);
        // A bitmap file and a text file named .png are not the formats offered.
        var bmp=new byte[]{(byte)'B',(byte)'M',70,0,0,0,0,0,0,0,54,0,0,0,40,0,0,0,1,0,0,0,1,0,0,0,1,0,24,0,0,0,0,0,4,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,255,0};
        Assert.Equal(Strings.MaterialTextureUnsupported,Assert.Throws<CadValidationException>(()=>Read(File(data,"t.bmp",bmp))).Message);
        Assert.Equal(Strings.MaterialTextureUnsupported,Assert.Throws<CadValidationException>(()=>Read(File(data,"t.png","not an image"u8.ToArray()))).Message);
        // A PNG whose header is cut off is refused, not half read.
        using var small=new SKBitmap(new SKImageInfo(4,4,SKColorType.Rgba8888,SKAlphaType.Unpremul));small.Erase(SKColors.Teal);
        var png=Encode(small,SKEncodedImageFormat.Png);
        Assert.ThrowsAny<Exception>(()=>Read(File(data,"cut.png",png[..20])));
        // A size beyond the texture budget is refused before its pixels are decoded.
        using var wide=new SKBitmap(new SKImageInfo(16385,1,SKColorType.Rgba8888,SKAlphaType.Unpremul));wide.Erase(SKColors.Gray);
        Assert.ThrowsAny<Exception>(()=>Read(File(data,"wide.png",Encode(wide,SKEncodedImageFormat.Png))));
        // A cancelled import reads nothing.
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(()=>MaterialTextureImportService.Read(File(data,"ok.png",png),cancelled.Token));
    }

    private sealed class NoStore : IApplicationSettingsStore
    {
        public CadoryxApplicationSettings Load()=>CadoryxApplicationSettings.CreateDefault();
        public void Save(CadoryxApplicationSettings settings){}
    }
}
