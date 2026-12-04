using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    // GPU textures and their asset leases belong only to this viewport and its UI thread.
    private readonly Dictionary<CadTextureRef, MaterialTextureResource> materialTextures = [];
    private ViewerRenderProfile? progressiveOriginalMaterialProfile;
    public int NativeMaterialTextureCount => materialTextures.Count;
    // The background last set, in the viewer's linear colours: the hidden line display paints the faces with it.
    private ViewerColor backgroundTop=new(0,0,0),backgroundBottom=new(0,0,0);
    private static bool OverridesAppearance(CadDisplayMode displayMode)=>displayMode is CadDisplayMode.XRay or CadDisplayMode.HiddenLine;
    /// <summary>
    /// The hidden line display's colours: the faces take the background's (the mean of its gradient), unlit, so they only hide
    /// what is behind them; the edges and outlines are light on a dark background and dark on a light one. A selected body's
    /// lines are orange, as its faces are when shaded, and its faces carry a little of that orange.
    /// </summary>
    internal (ViewerColor Face,ViewerEdgeStyle Edges) HiddenLineColors(bool selected)
    {
        var face=new ViewerColor((backgroundTop.Red+backgroundBottom.Red)/2,(backgroundTop.Green+backgroundBottom.Green)/2,(backgroundTop.Blue+backgroundBottom.Blue)/2);
        // Relative luminance of the linear colour; 0.18 is middle grey.
        bool dark=0.2126*face.Red+0.7152*face.Green+0.0722*face.Blue<0.18;
        var selection=ViewerColor.FromSrgb(1,0.42,0.04);
        if(selected)face=new(face.Red*.92+selection.Red*.08,face.Green*.92+selection.Green*.08,face.Blue*.92+selection.Blue*.08);
        var line=selected?selection:dark?ViewerColor.FromSrgb(0.90,0.93,0.96):BodyEdges.Color;
        return (face,new(line,BodyEdges.Width));
    }
    private void ApplyDisplayAppearance(ViewerPresentation presentation,SceneItem item,bool selected,CadDisplayMode displayMode)
    {
        if(displayMode==CadDisplayMode.HiddenLine)
        {
            // A viewport-only override, as X-Ray is: every drawer's faces in one unlit colour, opaque, both sides.
            var (face,edges)=HiddenLineColors(selected);
            var paint=new ViewerReviewMaterial(face){Roughness=1};
            viewer.Rendering.SetAppearance(presentation,new ViewerAppearanceProfile
            {
                Front=paint,Back=paint,Shading=ViewerShading.Unlit,
                Culling=ViewerFaceCulling.DoubleSided,AlphaMode=ViewerAlphaMode.Opaque
            });
            presentation.SetEdgeStyle(edges);
            return;
        }
        // The edges go back to their usual colour after the hidden line display.
        if(presentation.Edges is {} drawn&&drawn!=BodyEdges)presentation.SetEdgeStyle(BodyEdges);
        if(displayMode==CadDisplayMode.XRay)
        {
            // A viewport-only override. SetAppearance also handles XDE subshape
            // drawers; it keeps source visibility and never edits document assets.
            // Alpha is opacity: the previous .22 made most surfaces disappear.
            // Bodies and faces keep the colours they show when shaded, see-through (2026-12-04, "X 线的模式、怎么会统一一个
            // 颜色了？不应该是原本的颜色吗"; every body was drawn in one blue): the body's or a source face style's colour, or
            // an authored material's. A selected body is orange, as when shaded.
            bool keep=!selected&&item.MaterialAppearance is null;
            var color=selected?new ViewerColor(1,.3,.03):item.MaterialAppearance is {} authored?Material(authored.Front).Color:new ViewerColor(1,1,1);
            var material=new ViewerReviewMaterial(color){Alpha=selected ? .82 : .6,Roughness=.75};
            viewer.Rendering.SetAppearance(presentation,new ViewerAppearanceProfile
            {
                Front=material,Back=material,Shading=ViewerShading.Phong,
                Culling=ViewerFaceCulling.DoubleSided,AlphaMode=ViewerAlphaMode.Blend,KeepColors=keep
            });
            return;
        }
        // Reset restores the captured source face styles and original alpha;
        // then reapply an authored material, including its texture and back face.
        if(viewer.Rendering.GetAppearance(presentation) is not null)viewer.Rendering.ResetAppearance(presentation);
        if(!selected&&item.MaterialAppearance is {} appearance)ApplyMaterialAppearance(presentation,appearance);
    }
    private static ViewerReviewMaterial Material(CadRenderMaterial value)
    {
        static double Linear(uint channel)
        { double s = channel / 255d; return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
        return new(new(Linear((value.ColorArgb >> 16) & 255), Linear((value.ColorArgb >> 8) & 255), Linear(value.ColorArgb & 255)))
        { Alpha = value.Alpha, Metallic = value.Metallic, Roughness = value.Roughness, IndexOfRefraction = value.IndexOfRefraction, Emission = value.Emission };
    }
    private void ApplyMaterialAppearance(ViewerPresentation presentation, CadMaterialAppearance value)
    {
        value.Validate();
        var mapping = value.Mapping;
        var profile = new ViewerAppearanceProfile
        {
            Front = Material(value.Front), Back = Material(value.Back ?? value.Front), DistinguishSides = value.Back is not null,
            Shading = value.Shading == CadMaterialShading.Pbr ? ViewerShading.Pbr : ViewerShading.Phong,
            Culling = (ViewerFaceCulling)value.Culling, AlphaMode = (ViewerAlphaMode)value.AlphaMode, AlphaCutoff = value.AlphaCutoff,
            Mapping = new()
            {
                Planar = mapping.Planar, PlaneS = new(mapping.PlaneS.A, mapping.PlaneS.B, mapping.PlaneS.C, mapping.PlaneS.D),
                PlaneT = new(mapping.PlaneT.A, mapping.PlaneT.B, mapping.PlaneT.C, mapping.PlaneT.D),
                ScaleS = mapping.ScaleS, ScaleT = mapping.ScaleT, TranslationS = mapping.TranslationS, TranslationT = mapping.TranslationT,
                RotationDegrees = mapping.RotationDegrees, Repeat = mapping.Repeat,
                Filter = (ViewerTextureFilter)mapping.Filter, Anisotropy = (ViewerTextureAnisotropy)mapping.Anisotropy
            }
        };
        viewer.Rendering.SetAppearance(presentation, profile, value.Texture is { } texture ? MaterialTexture(texture).Texture : null);
    }
    private MaterialTextureResource MaterialTexture(CadTextureRef reference)
    {
        reference.Validate();
        if (materialTextures.TryGetValue(reference, out var resource)) return resource;
        resource = new(viewer, reference, assets); materialTextures.Add(reference, resource); return resource;
    }
    private void SetMaterialSceneProfile(CadScene scene)
    {
        var previous = viewer.Rendering.GetProfile();
        var shading = scene.Items.Any(i => i.MaterialAppearance?.Shading == CadMaterialShading.Pbr) ? ViewerShading.Pbr : ViewerShading.Phong;
        if (previous.Shading != shading) viewer.Rendering.SetProfile(previous with { Shading = shading });
    }
    private void PruneMaterialTextures()
    {
        var used = entries.Values.Select(e => e.Item.MaterialAppearance?.Texture).OfType<CadTextureRef>().ToHashSet();
        Exception? failure=null;
        foreach (var key in materialTextures.Keys.Where(k => !used.Contains(k)).ToArray())
        { DisposeOwnedResource(materialTextures[key],ref failure); materialTextures.Remove(key); }
        ThrowCleanupFailure(failure);
    }
    private sealed class MaterialTextureResource : IDisposable
    {
        private readonly IAssetLease lease;
        public ViewerTexture Texture { get; }
        public MaterialTextureResource(NativeViewer viewer, CadTextureRef reference, IAssetStore assets)
        {
            lease = assets.Acquire(reference.AssetId);
            try
            {
                CadTexturePayload.Verify(reference, lease.Content.Span);
                Texture = viewer.Rendering.CreateTexture(new ViewerPixelImage(reference.Width, reference.Height,
                    lease.Content.Span[CadTexturePayload.HeaderBytes..]));
            }
            catch { lease.Dispose(); throw; }
        }
        public void Dispose() { try { Texture.Dispose(); } finally { lease.Dispose(); } }
    }
}
