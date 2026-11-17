using System.IO.Compression;
using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>Parent/thread-bound render state: profile, lights, review appearances, textures and camera.</summary>
public sealed class ViewerRendering
{
    private sealed class LightEntry(ViewerLightDefinition definition, Graphic3d_CLight native)
    {
        public ViewerLightDefinition Definition { get; } = definition;
        public Graphic3d_CLight Native { get; } = native;
    }
    private sealed class AspectEntry(Prs3d_Drawer drawer, Prs3d_ShadingAspect? original)
    {
        public Prs3d_Drawer Drawer { get; } = drawer;
        public Prs3d_ShadingAspect? Original { get; } = original;
        public Prs3d_ShadingAspect? Override { get; set; }
    }
    private sealed class AppearanceEntry(ViewerAppearanceSnapshot snapshot, List<AspectEntry> aspects)
    {
        public ViewerAppearanceSnapshot Snapshot { get; } = snapshot;
        public List<AspectEntry> Aspects { get; } = aspects;
    }

    private readonly NativeViewer viewer;
    private readonly List<LightEntry> lights = [];
    private readonly Dictionary<ViewerPresentation, AppearanceEntry> appearances = [];
    private readonly List<ViewerTexture> textures = [];

    internal ViewerRendering(NativeViewer viewer) => this.viewer = viewer;

    private static void Require(bool condition, string message) { if (!condition) throw new ArgumentException(message); }
    private static void Range(double value, double minimum, double maximum, string message) =>
        Require(double.IsFinite(value) && value >= minimum && value <= maximum, message);

    public ViewerRenderCapabilities GetCapabilities()
    {
        viewer.EnsureThread();
        var driver = viewer.Driver;
        int Limit(Graphic3d_TypeOfLimit limit) => driver.InquireLimit(limit);
        double anisotropy = 1;
        using (var shared = driver.GetSharedContext()) if (!shared.IsNull()) anisotropy = shared.MaxDegreeOfAnisotropy();
        return new(Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_MaxNbLights), Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_MaxTextureSize),
            Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_MaxViewDumpSizeX), Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_MaxViewDumpSizeY),
            Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_MaxCombinedTextureUnits), Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_MaxMsaa),
            Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_HasPBR) != 0, Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_HasRayTracing) != 0,
            Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_HasSRGB) != 0, Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_HasBlendedOit) != 0,
            Limit(Graphic3d_TypeOfLimit.Graphic3d_TypeOfLimit_HasBlendedOitMsaa) != 0, anisotropy);
    }

    // ---- Profile -----------------------------------------------------------------------------

    public ViewerRenderProfile GetProfile()
    {
        viewer.EnsureThread();
        // Mutable view of the view's own parameters: assignments below change them in place.
        using var p = viewer.View.ChangeRenderingParams();
        return Effective(p);
    }

    /// <summary>Applies a complete validated quality profile and returns effective float-precision values.</summary>
    public ViewerRenderProfile SetProfile(ViewerRenderProfile r)
    {
        ArgumentNullException.ThrowIfNull(r);
        viewer.EnsureThread();
        var caps = GetCapabilities();
        Require(r.Shading is ViewerShading.Unlit or ViewerShading.Phong or ViewerShading.Pbr, "Invalid view shading pipeline.");
        Require(r.Shading != ViewerShading.Pbr || caps.SupportsPbr, "Driver does not support PBR shading.");
        if (r.Shading != ViewerShading.Pbr)
            Require(appearances.Values.All(a => a.Snapshot.Profile.Shading != ViewerShading.Pbr), "Reset PBR appearances before switching the view pipeline.");
        Require(Enum.IsDefined(r.Mode), "Invalid Boolean render flag.");
        Range(r.MsaaSamples, 0, caps.MaximumMsaaSamples, "Unsupported MSAA sample count.");
        Require(r.MsaaSamples == 0 || (r.MsaaSamples >= 2 && (r.MsaaSamples & (r.MsaaSamples - 1)) == 0), "MSAA must be zero or a power of two >= 2.");
        Range(r.ResolutionScale, .25, 4, "Resolution scale must be within .25..4.");
        Require(r.MsaaSamples == 0 || r.ResolutionScale == 1, "OCCT resolution scaling and MSAA cannot be combined.");
        Require(Enum.IsDefined(r.Transparency) && Enum.IsDefined(r.ToneMapping), "Invalid Boolean render flag.");
        Require(r.Transparency == ViewerTransparencyMethod.Blend || (caps.SupportsWeightedOit && (r.MsaaSamples == 0 || caps.SupportsWeightedOitMsaa)),
            "Driver does not support the requested weighted OIT mode.");
        Require(r.Mode == ViewerRenderMode.Raster || caps.SupportsPathTracing, "Driver does not support path tracing.");
        Require(r.Mode == ViewerRenderMode.PathTracing || (r.ToneMapping == ViewerToneMapping.Disabled && r.Exposure == 0 && r.WhitePoint == 1),
            "Tone mapping, exposure and white point apply only to path tracing.");
        Require(r.Mode == ViewerRenderMode.Raster || (r.MsaaSamples == 0 && r.Transparency == ViewerTransparencyMethod.Blend),
            "Path tracing does not use raster MSAA or OIT.");
        Range(r.OitDepthFactor, 0, 1, "Invalid OIT depth factor.");
        Range(r.Exposure, -20, 20, "Invalid exposure."); Range(r.WhitePoint, .001, 10000, "Invalid white point.");
        Range(r.EnvironmentPower, 1, 10, "Environment power exceeds bake budget.");
        Require((1 << r.EnvironmentPower) <= caps.MaximumTextureSize, "Environment exceeds driver texture limit.");
        Range(r.EnvironmentLevels, 2, r.EnvironmentPower + 1, "Invalid environment mip count.");
        Range(r.DiffuseSamples, 1, 4096, "Invalid diffuse bake sample count.");
        Range(r.SpecularSamples, 1, 1024, "Invalid specular bake sample count.");
        Range(r.BakeProbability, .01, 1, "Invalid bake probability.");
        // Mutable view of the view's own parameters: assignments below change them in place.
        using var p = viewer.View.ChangeRenderingParams();
        bool tracing = r.Mode == ViewerRenderMode.PathTracing;
        p.Method = tracing ? Graphic3d_RenderingMode.Graphic3d_RM_RAYTRACING : Graphic3d_RenderingMode.Graphic3d_RM_RASTERIZATION;
        p.IsGlobalIlluminationEnabled = tracing;
        p.NbMsaaSamples = r.MsaaSamples;
        p.RenderResolutionScale = (float)r.ResolutionScale;
        p.TransparencyMethod = r.Transparency == ViewerTransparencyMethod.WeightedOit
            ? Graphic3d_RenderTransparentMethod.Graphic3d_RTM_BLEND_OIT : Graphic3d_RenderTransparentMethod.Graphic3d_RTM_BLEND_UNORDERED;
        p.OitDepthFactor = (float)r.OitDepthFactor;
        p.ToneMappingMethod = (Graphic3d_ToneMappingMethod)(int)r.ToneMapping;
        p.Exposure = (float)r.Exposure; p.WhitePoint = (float)r.WhitePoint;
        p.PbrEnvPow2Size = r.EnvironmentPower; p.PbrEnvSpecMapNbLevels = r.EnvironmentLevels;
        p.PbrEnvBakingDiffNbSamples = r.DiffuseSamples; p.PbrEnvBakingSpecNbSamples = r.SpecularSamples;
        p.PbrEnvBakingProbability = (float)r.BakeProbability;
        viewer.View.SetShadingModel((Graphic3d_TypeOfShadingModel)(int)r.Shading);
        viewer.View.Invalidate();
        using var effective = viewer.View.RenderingParams();
        return Effective(effective);
    }

    private ViewerRenderProfile Effective(Graphic3d_RenderingParams p) => new()
    {
        Mode = p.Method == Graphic3d_RenderingMode.Graphic3d_RM_RAYTRACING ? ViewerRenderMode.PathTracing : ViewerRenderMode.Raster,
        MsaaSamples = p.NbMsaaSamples,
        Transparency = p.TransparencyMethod == Graphic3d_RenderTransparentMethod.Graphic3d_RTM_BLEND_OIT
            ? ViewerTransparencyMethod.WeightedOit : ViewerTransparencyMethod.Blend,
        ToneMapping = (ViewerToneMapping)(int)p.ToneMappingMethod,
        ResolutionScale = p.RenderResolutionScale, OitDepthFactor = p.OitDepthFactor,
        Exposure = p.Exposure, WhitePoint = p.WhitePoint,
        EnvironmentPower = p.PbrEnvPow2Size, EnvironmentLevels = p.PbrEnvSpecMapNbLevels,
        DiffuseSamples = p.PbrEnvBakingDiffNbSamples, SpecularSamples = p.PbrEnvBakingSpecNbSamples,
        BakeProbability = p.PbrEnvBakingProbability,
        Shading = (ViewerShading)(int)viewer.View.ShadingModel()
    };

    // ---- Lights ------------------------------------------------------------------------------

    internal void CaptureInitialLights()
    {
        using var active = viewer.View.ActiveLights();
        for (int index = 1; index <= active.Length(); index++)
        {
            var light = active.Value(index);
            try
            {
                var kind = (ViewerLightKind)(int)light.Type();
                using var color = light.Color();
                var definition = new ViewerLightDefinition(kind, new(color.Red(), color.Green(), color.Blue()))
                { Intensity = light.Intensity(), Headlight = light.IsHeadlight(), Active = true };
                if (kind is ViewerLightKind.Directional or ViewerLightKind.Spot)
                { using var d = light.Direction(); definition = definition with { Direction = new(d.X(), d.Y(), d.Z()) }; }
                if (kind is ViewerLightKind.Positional or ViewerLightKind.Spot)
                {
                    using var p = light.Position();
                    definition = definition with { Position = new(p.X(), p.Y(), p.Z()), ConstantAttenuation = light.ConstAttenuation(),
                        LinearAttenuation = light.LinearAttenuation(), Range = light.Range() };
                }
                if (kind == ViewerLightKind.Spot) definition = definition with { SpotAngle = light.Angle(), Concentration = light.Concentration() };
                lights.Add(new(definition, light));
            }
            catch { light?.Dispose(); throw; }
        }
    }

    private static LightEntry MakeLight(ViewerLightDefinition input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Require(Enum.IsDefined(input.Kind), "Unknown light type.");
        Range(input.Color.Red, 0, 1, "Invalid linear red."); Range(input.Color.Green, 0, 1, "Invalid linear green.");
        Range(input.Color.Blue, 0, 1, "Invalid linear blue."); Range(input.Intensity, .000001, 1000000, "Invalid light intensity.");
        var native = new Graphic3d_CLight((Graphic3d_TypeOfLightSource)(int)input.Kind);
        try
        {
            var definition = input;
            using (var color = input.Color.ToNative()) native.SetColor(color);
            native.SetIntensity((float)input.Intensity);
            // Ambient illumination has no camera-relative direction; OCCT rejects even SetHeadlight(false).
            if (input.Kind == ViewerLightKind.Ambient) Require(!input.Headlight, "Ambient lights cannot be headlights.");
            else native.SetHeadlight(input.Headlight);
            if (input.Kind is ViewerLightKind.Directional or ViewerLightKind.Spot)
            {
                var d = input.Direction;
                Range(d.X, -1e12, 1e12, "Invalid light direction."); Range(d.Y, -1e12, 1e12, "Invalid light direction."); Range(d.Z, -1e12, 1e12, "Invalid light direction.");
                Require(d.X * d.X + d.Y * d.Y + d.Z * d.Z > 1e-24, "Zero light direction.");
                using var dir = new gp_Dir(d.X, d.Y, d.Z);
                native.SetDirection(dir);
                definition = definition with { Direction = new(dir.X(), dir.Y(), dir.Z()) };
            }
            if (input.Kind is ViewerLightKind.Positional or ViewerLightKind.Spot)
            {
                var p = input.Position;
                Range(p.X, -1e12, 1e12, "Invalid light position."); Range(p.Y, -1e12, 1e12, "Invalid light position."); Range(p.Z, -1e12, 1e12, "Invalid light position.");
                Range(input.ConstantAttenuation, 0, 1e6, "Invalid attenuation."); Range(input.LinearAttenuation, 0, 1e6, "Invalid attenuation.");
                Require(input.ConstantAttenuation + input.LinearAttenuation > 0, "Both attenuation coefficients are zero.");
                Range(input.Range, 0, 1e12, "Invalid light range.");
                using var position = new gp_Pnt(p.X, p.Y, p.Z);
                native.SetPosition(position);
                native.SetAttenuation((float)input.ConstantAttenuation, (float)input.LinearAttenuation);
                native.SetRange((float)input.Range);
            }
            if (input.Kind == ViewerLightKind.Spot)
            {
                Range(input.SpotAngle, .000001, 3.141592, "Spot cone angle must be between zero and pi radians.");
                Range(input.Concentration, 0, 1, "Spot concentration must be within zero and one.");
                native.SetAngle((float)input.SpotAngle); native.SetConcentration((float)input.Concentration);
            }
            return new(definition, native);
        }
        catch { native?.Dispose(); throw; }
    }

    /// <summary>Replaces the whole rig; validation/allocation failure preserves the old rig.</summary>
    public IReadOnlyList<ViewerLightDefinition> ReplaceLightRig(IReadOnlyList<ViewerLightDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        viewer.EnsureThread();
        Require(definitions.Count <= 128, "Light rig exceeds its budget.");
        var staged = new List<LightEntry>(definitions.Count);
        try
        {
            foreach (var definition in definitions) staged.Add(MakeLight(definition));
            Require(staged.Count(l => l.Definition.Active) <= GetCapabilities().MaximumLights, "Active rig exceeds driver light limit.");
            using var previous = viewer.View.ActiveLights();
            using var previousGlobal = viewer.V3dViewer.ActiveLights();
            try
            {
                // The bulk overload removes global membership only after calling the view, which rejects
                // global lights. The single-light overload removes it first.
                for (int i = 1; i <= previousGlobal.Length(); i++) { using var light = previousGlobal.Value(i); viewer.V3dViewer.SetLightOff(light); }
                viewer.View.SetLightOff();
                foreach (var light in staged) if (light.Definition.Active) viewer.View.SetLightOn(light.Native);
            }
            catch
            {
                viewer.View.SetLightOff();
                for (int i = 1; i <= previousGlobal.Length(); i++) { using var light = previousGlobal.Value(i); viewer.V3dViewer.SetLightOn(light); }
                for (int i = 1; i <= previous.Length(); i++) { using var light = previous.Value(i); if (!viewer.View.IsActiveLight(light)) viewer.View.SetLightOn(light); }
                throw;
            }
        }
        catch { foreach (var light in staged) light.Native.Dispose(); throw; }
        foreach (var light in lights) light.Native.Dispose();
        lights.Clear(); lights.AddRange(staged);
        viewer.View.Invalidate();
        return Array.AsReadOnly(lights.Select(l => l.Definition).ToArray());
    }

    public IReadOnlyList<ViewerLightDefinition> SnapshotLightRig()
    {
        viewer.EnsureThread();
        return Array.AsReadOnly(lights.Select(l => l.Definition).ToArray());
    }

    // ---- Camera ------------------------------------------------------------------------------

    public ViewerReviewCamera GetCamera() { viewer.EnsureThread(); return ReadCamera(); }

    public ViewerReviewCamera SetCamera(ViewerReviewCamera r)
    {
        ArgumentNullException.ThrowIfNull(r);
        viewer.EnsureThread();
        foreach (var v in new[] { r.Eye, r.Target, r.Up })
        { Range(v.X, -1e12, 1e12, "Invalid camera vector."); Range(v.Y, -1e12, 1e12, "Invalid camera vector."); Range(v.Z, -1e12, 1e12, "Invalid camera vector."); }
        Range(r.Aspect, 1e-6, 1e6, "Invalid camera aspect.");
        Range(r.Scale, 1e-9, 1e12, "Invalid camera scale.");
        Range(r.FieldOfViewY, 1e-3, 179, "Invalid vertical field of view in degrees.");
        Range(r.NearPlane, r.Perspective ? 1e-9 : -1e15, 1e15, "Invalid near clipping plane.");
        Range(r.FarPlane, r.NearPlane, 1e15, "Invalid far clipping plane.");
        Require(r.FarPlane > r.NearPlane, "Camera clipping interval is empty.");
        double dx = r.Target.X - r.Eye.X, dy = r.Target.Y - r.Eye.Y, dz = r.Target.Z - r.Eye.Z;
        double cx = dy * r.Up.Z - dz * r.Up.Y, cy = dz * r.Up.X - dx * r.Up.Z, cz = dx * r.Up.Y - dy * r.Up.X;
        double dl = dx * dx + dy * dy + dz * dz, ul = r.Up.X * r.Up.X + r.Up.Y * r.Up.Y + r.Up.Z * r.Up.Z;
        Require(dl > 1e-18 && ul > 1e-18 && cx * cx + cy * cy + cz * cz > 1e-12 * dl * ul, "Degenerate camera frame.");
        using var current = viewer.View.Camera();
        using var camera = new Graphic3d_Camera(current);
        camera.SetProjectionType(r.Perspective ? Graphic3d_Camera.Projection.Projection_Perspective : Graphic3d_Camera.Projection.Projection_Orthographic);
        using (var eye = new gp_Pnt(r.Eye.X, r.Eye.Y, r.Eye.Z)) using (var target = new gp_Pnt(r.Target.X, r.Target.Y, r.Target.Z)) camera.SetEyeAndCenter(eye, target);
        using (var up = new gp_Dir(r.Up.X, r.Up.Y, r.Up.Z)) camera.SetUp(up);
        camera.SetAspect(r.Aspect);
        camera.SetFOVy(r.FieldOfViewY);
        // Perspective scale is derived from distance and FOV; changing it would move the eye.
        if (!r.Perspective) camera.SetScale(r.Scale);
        camera.SetZRange(r.NearPlane, r.FarPlane);
        viewer.View.SetAutoZFitMode(r.AutoFitDepth);
        viewer.View.SetCamera(camera);
        viewer.SyncCubeAfterCameraChange();
        return ReadCamera();
    }

    private ViewerReviewCamera ReadCamera()
    {
        using var c = viewer.View.Camera();
        using var eye = c.Eye(); using var center = c.Center(); using var up = c.Up();
        return new(new(eye.X(), eye.Y(), eye.Z()), new(center.X(), center.Y(), center.Z()), new(up.X(), up.Y(), up.Z()),
            c.Aspect(), c.Scale(), c.FOVy(), c.ZNear(), c.ZFar(), !c.IsOrthographic(), viewer.View.AutoZFitMode());
    }

    // ---- Textures ----------------------------------------------------------------------------

    public ViewerTexture CreateTexture(ViewerPixelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        viewer.EnsureThread();
        Require(textures.Count < 128, "Texture count budget exceeded.");
        var native = DecodeImage(image);
        var texture = new ViewerTexture(this, native, image.Width, image.Height);
        textures.Add(texture);
        return texture;
    }

    internal void ReplaceTexture(ViewerTexture texture, ViewerPixelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        texture.Ensure(this);
        var native = DecodeImage(image);
        try { RetargetAppearances(texture, native); }
        catch { native?.Dispose(); throw; }
        texture.Replace(native, image.Width, image.Height);
    }

    internal void RemoveTexture(ViewerTexture texture)
    {
        if (texture.Removed) return;
        if (viewer.IsDisposed) { texture.MarkRemoved(); return; }
        texture.Ensure(this);
        RetargetAppearances(texture, null);
        textures.Remove(texture);
        texture.MarkRemoved();
    }

    /// <summary>
    /// Copies caller pixels into an OCCT image. The RGBA bytes are carried losslessly through an
    /// in-memory PNG decoded by Image_AlienPixMap; no file or raw native pointer is used.
    /// </summary>
    private Image_PixMap DecodeImage(ViewerPixelImage image)
    {
        var caps = GetCapabilities();
        Require(image.Width <= caps.MaximumTextureSize && image.Height <= caps.MaximumTextureSize &&
            (long)image.Width * image.Height <= 16777216, "Image exceeds the driver or 16-megapixel budget.");
        byte[] png = EncodePng(image);
        using var stream = new OCCT_MemoryStream();
        stream.Write(png);
        stream.SeekRead(0, SeekOrigin.Begin);
        using var decoded = new Image_AlienPixMap();
        using (var name = new TCollection_AsciiString("texture.png"))
            Require(decoded.Load(stream, name), "Cannot decode copied texture pixels.");
        decoded.SetTopDown(true);
        return decoded.Share();
    }

    private static byte[] EncodePng(ViewerPixelImage image)
    {
        var source = image.Pixels;
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
        {
            var row = new byte[1 + image.Width * 4];
            for (int y = 0; y < image.Height; y++)
            {
                int sourceRow = image.BottomUp ? image.Height - 1 - y : y;
                var line = source.Slice(sourceRow * image.Stride, image.Width * 4);
                row[0] = 0;
                line.CopyTo(row.AsSpan(1));
                if (image.Format == ViewerPixelFormat.Bgra8)
                    for (int x = 0; x < image.Width; x++) (row[1 + x * 4], row[3 + x * 4]) = (row[3 + x * 4], row[1 + x * 4]);
                z.Write(row);
            }
        }
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> header = stackalloc byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, image.Width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header[4..], image.Height);
        header[8] = 8; header[9] = 6; header[10] = 0; header[11] = 0; header[12] = 0;
        WriteChunk(output, "IHDR", header);
        WriteChunk(output, "IDAT", raw.ToArray());
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        Span<byte> typeBytes = stackalloc byte[4];
        System.Text.Encoding.ASCII.GetBytes(type, typeBytes);
        output.Write(typeBytes);
        output.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFFu, typeBytes), data) ^ 0xFFFFFFFFu;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(length, crc);
        output.Write(length);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();
    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    // ---- Appearances ----------------------------------------------------------------------------

    /// <summary>Replaces the complete shading profile of the presentation and every XDE subshape drawer.</summary>
    public void SetAppearance(ViewerPresentation presentation, ViewerAppearanceProfile profile, ViewerTexture? texture = null)
    {
        viewer.EnsurePresentation(presentation);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(profile.Front); ArgumentNullException.ThrowIfNull(profile.Back); ArgumentNullException.ThrowIfNull(profile.Mapping);
        texture?.Ensure(this);
        var p = profile;
        Require(p.Shading is ViewerShading.Unlit or ViewerShading.Phong or ViewerShading.Pbr, "Only Unlit, Phong and PBR review shading are supported.");
        Require(p.Shading != ViewerShading.Pbr || GetCapabilities().SupportsPbr, "Driver does not support PBR.");
        Require(p.Shading != ViewerShading.Pbr || viewer.View.ShadingModel() == Graphic3d_TypeOfShadingModel.Graphic3d_TypeOfShadingModel_Pbr,
            "PBR appearances require a PBR view profile.");
        Require(!p.DistinguishSides || p.Shading != ViewerShading.Unlit,
            "Unlit shading uses the front color on both sides; choose Phong or PBR for independent side materials.");
        Require(Enum.IsDefined(p.Culling), "Invalid face-culling policy.");
        Require(Enum.IsDefined(p.AlphaMode), "Invalid alpha interpretation.");
        Range(p.AlphaCutoff, 0, 1, "Invalid alpha cutoff.");
        appearances.TryGetValue(presentation, out var previous);
        var aspects = previous?.Aspects ?? CaptureAspects(presentation);
        var set = texture is null ? null : MakeTextureSet(presentation, p.Mapping, texture.Native);
        var overrides = new List<Prs3d_ShadingAspect>(aspects.Count);
        try
        {
            using var front = Material(p.Front);
            using var back = Material(p.Back);
            foreach (var a in aspects) overrides.Add(MakeOverride(a.Drawer, p, front, back, set));
        }
        catch { foreach (var o in overrides) o?.Dispose(); set?.Dispose(); throw; }
        var old = aspects.Select(a => a.Override).ToArray();
        for (int i = 0; i < aspects.Count; i++) aspects[i].Drawer.SetShadingAspect(overrides[i]);
        try { viewer.Context.Redisplay(presentation.Interactive, false); }
        catch
        {
            for (int i = 0; i < aspects.Count; i++) RestoreAspect(aspects[i], old[i]);
            foreach (var o in overrides) o?.Dispose(); set?.Dispose();
            if (previous is null) foreach (var a in aspects) { a.Original?.Dispose(); a.Drawer.Dispose(); }
            throw;
        }
        for (int i = 0; i < aspects.Count; i++) { aspects[i].Override?.Dispose(); aspects[i].Override = overrides[i]; }
        set?.Dispose();
        appearances[presentation] = new(new(profile, texture), aspects);
    }

    public ViewerAppearanceSnapshot? GetAppearance(ViewerPresentation presentation)
    {
        viewer.EnsurePresentation(presentation);
        return appearances.TryGetValue(presentation, out var entry) ? entry.Snapshot : null;
    }

    public void ResetAppearance(ViewerPresentation presentation)
    {
        viewer.EnsurePresentation(presentation);
        if (!appearances.TryGetValue(presentation, out var entry)) return;
        foreach (var a in entry.Aspects) RestoreAspect(a, a.Original);
        try { viewer.Context.Redisplay(presentation.Interactive, false); }
        catch { foreach (var a in entry.Aspects) RestoreAspect(a, a.Override); throw; }
        appearances.Remove(presentation);
        DisposeEntry(entry);
    }

    internal void ForgetAppearance(ViewerPresentation presentation)
    {
        if (appearances.Remove(presentation, out var entry)) DisposeEntry(entry);
    }

    private static void RestoreAspect(AspectEntry aspect, Prs3d_ShadingAspect? value)
    {
        if (value is not null) aspect.Drawer.SetShadingAspect(value);
        else { Prs3d_ShadingAspect none = null; aspect.Drawer.SetShadingAspect(none); }
    }

    private static List<AspectEntry> CaptureAspects(ViewerPresentation presentation)
    {
        var result = new List<AspectEntry>();
        void Add(Prs3d_Drawer drawer) =>
            result.Add(new(drawer, drawer.HasOwnShadingAspect() ? drawer.ShadingAspect() : null));
        Add(presentation.Native.Attributes());
        using var map = presentation.Native.CustomAspectsMap();
        using var keys = map.KeysSnapshot();
        for (int i = 1; i <= keys.Length(); i++)
        {
            using var key = keys.Value(i);
            using var colored = map.Find(key);
            Add(colored.Share());
        }
        return result;
    }

    private static Graphic3d_MaterialAspect Material(ViewerReviewMaterial m)
    {
        Range(m.Color.Red, 0, 1, "Invalid material color."); Range(m.Color.Green, 0, 1, "Invalid material color.");
        Range(m.Color.Blue, 0, 1, "Invalid material color."); Range(m.Alpha, 0, 1, "Invalid material alpha.");
        Range(m.Metallic, 0, 1, "Invalid metallic value."); Range(m.Roughness, 0, 1, "Invalid roughness.");
        Range(m.IndexOfRefraction, 1, 3, "Invalid material refraction index."); Range(m.Emission, 0, 1000, "Invalid emission.");
        using var color = m.Color.ToNative();
        using var pbr = new Graphic3d_PBRMaterial();
        using (var rgba = new Quantity_ColorRGBA(color, (float)m.Alpha)) pbr.SetColor(rgba);
        pbr.SetMetallic((float)m.Metallic); pbr.SetRoughness((float)m.Roughness); pbr.SetIOR((float)m.IndexOfRefraction);
        using (var emission = new Graphic3d_Vec3((float)(m.Color.Red * m.Emission), (float)(m.Color.Green * m.Emission), (float)(m.Color.Blue * m.Emission)))
            pbr.SetEmission(emission);
        var result = new Graphic3d_MaterialAspect();
        try
        {
            result.SetDiffuseColor(color); result.SetAmbientColor(color);
            result.SetTransparency((float)(1 - m.Alpha)); result.SetPBRMaterial(pbr);
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    private static Prs3d_ShadingAspect MakeOverride(Prs3d_Drawer drawer, ViewerAppearanceProfile p,
        Graphic3d_MaterialAspect front, Graphic3d_MaterialAspect back, Graphic3d_TextureSet? set)
    {
        using var shading = drawer.ShadingAspect();
        using var source = shading.Aspect();
        using var fill = new Graphic3d_AspectFillArea3d(source);
        fill.SetShadingModel((Graphic3d_TypeOfShadingModel)(int)p.Shading);
        fill.SetFrontMaterial(front); fill.SetBackMaterial(back); fill.SetDistinguish(p.DistinguishSides);
        using (var c = p.Front.Color.ToNative()) using (var rgba = new Quantity_ColorRGBA(c, (float)p.Front.Alpha)) fill.SetInteriorColor(rgba);
        using (var c = p.Back.Color.ToNative()) using (var rgba = new Quantity_ColorRGBA(c, (float)p.Back.Alpha)) fill.SetBackInteriorColor(rgba);
        fill.SetFaceCulling((Graphic3d_TypeOfBackfacingModel)(int)p.Culling);
        fill.SetAlphaMode((Graphic3d_AlphaMode)(int)p.AlphaMode, (float)p.AlphaCutoff);
        if (set is not null) fill.SetTextureSet(set);
        else { Graphic3d_TextureSet none = null; fill.SetTextureSet(none); }
        fill.SetTextureMapOn(set is not null);
        return new Prs3d_ShadingAspect(fill);
    }

    private Graphic3d_TextureSet MakeTextureSet(ViewerPresentation presentation, ViewerTextureMapping a, Image_PixMap image)
    {
        Require(Enum.IsDefined(a.Filter), "Invalid texture filter.");
        Require(Enum.IsDefined(a.Anisotropy), "Invalid anisotropy policy.");
        Require(a.Anisotropy == ViewerTextureAnisotropy.Off || GetCapabilities().MaximumAnisotropy >= 2, "Driver has no anisotropic filtering.");
        Range(a.ScaleS, .000001, 1e6, "Invalid texture scale."); Range(a.ScaleT, .000001, 1e6, "Invalid texture scale.");
        Range(a.TranslationS, -1e6, 1e6, "Invalid texture translation."); Range(a.TranslationT, -1e6, 1e6, "Invalid texture translation.");
        Range(a.RotationDegrees, -360000, 360000, "Invalid texture rotation (degrees).");
        ValidateUv(presentation, a.Planar);
        Graphic3d_Texture2D texture;
        if (a.Planar)
        {
            foreach (var v in new[] { a.PlaneS.A, a.PlaneS.B, a.PlaneS.C, a.PlaneS.D, a.PlaneT.A, a.PlaneT.B, a.PlaneT.C, a.PlaneT.D })
                Range(v, -1e6, 1e6, "Invalid texture plane.");
            double cx = a.PlaneS.B * a.PlaneT.C - a.PlaneS.C * a.PlaneT.B, cy = a.PlaneS.C * a.PlaneT.A - a.PlaneS.A * a.PlaneT.C,
                cz = a.PlaneS.A * a.PlaneT.B - a.PlaneS.B * a.PlaneT.A;
            Require(cx * cx + cy * cy + cz * cz > 1e-24, "Texture mapping planes must be independent.");
            using var plane = new Graphic3d_Texture2Dplane(image);
            plane.SetPlaneS((float)a.PlaneS.A, (float)a.PlaneS.B, (float)a.PlaneS.C, (float)a.PlaneS.D);
            plane.SetPlaneT((float)a.PlaneT.A, (float)a.PlaneT.B, (float)a.PlaneT.C, (float)a.PlaneT.D);
            texture = plane.Share();
        }
        else texture = new Graphic3d_Texture2D(image);
        using (texture)
        {
            texture.SetColorMap(true);
            using var parameters = texture.GetParams();
            parameters.SetModulate(true); parameters.SetRepeat(a.Repeat);
            parameters.SetFilter((Graphic3d_TypeOfTextureFilter)(int)a.Filter);
            parameters.SetAnisoFilter((Graphic3d_LevelOfTextureAnisotropy)(int)a.Anisotropy);
            using (var scale = new Graphic3d_Vec2((float)a.ScaleS, (float)a.ScaleT)) parameters.SetScale(scale);
            using (var translation = new Graphic3d_Vec2((float)a.TranslationS, (float)a.TranslationT)) parameters.SetTranslation(translation);
            parameters.SetRotation((float)a.RotationDegrees);
            using var map = texture.Share();
            return new Graphic3d_TextureSet(map);
        }
    }

    private static void ValidateUv(ViewerPresentation presentation, bool planar)
    {
        using var root = presentation.Native.Shape();
        bool any = false;
        using var explorer = new TopExp_Explorer(root, TopAbs_ShapeEnum.TopAbs_FACE);
        for (; explorer.More(); explorer.Next())
        {
            any = true;
            if (planar) continue;
            using var current = explorer.Current();
            using var face = TKBRep.TopoDS_Face(current);
            using var location = new TopLoc_Location();
            using var surface = BRep_Tool.Surface(face, location);
            if (!surface.IsNull()) continue;
            using var mesh = BRep_Tool.Triangulation(face, location);
            Require(!mesh.IsNull() && mesh.HasUVNodes(), "Presentation contains a discrete face without UV coordinates; use explicit planar mapping.");
        }
        Require(any, "Texture mapping requires a surface or triangulated face.");
    }

    private void RetargetAppearances(ViewerTexture texture, Image_PixMap? image)
    {
        var staged = new List<(ViewerPresentation Presentation, AppearanceEntry Entry, Graphic3d_TextureSet? Set)>();
        try
        {
            foreach (var (presentation, entry) in appearances)
                if (ReferenceEquals(entry.Snapshot.Texture, texture))
                    staged.Add((presentation, entry, image is null ? null : MakeTextureSet(presentation, entry.Snapshot.Profile.Mapping, image)));
        }
        catch { foreach (var item in staged) item.Set?.Dispose(); throw; }
        foreach (var (presentation, entry, set) in staged)
        {
            foreach (var a in entry.Aspects)
            {
                if (a.Override is null) continue;
                using var fill = a.Override.Aspect();
                if (set is not null) fill.SetTextureSet(set); else { Graphic3d_TextureSet none = null; fill.SetTextureSet(none); }
                fill.SetTextureMapOn(set is not null);
            }
            presentation.Native.SynchronizeAspects();
            if (image is null) appearances[presentation] = new(entry.Snapshot with { Texture = null }, entry.Aspects);
            set?.Dispose();
        }
        viewer.View.Invalidate();
    }

    private static void DisposeEntry(AppearanceEntry entry)
    {
        foreach (var a in entry.Aspects) { a.Override?.Dispose(); a.Original?.Dispose(); a.Drawer.Dispose(); }
    }

    internal void Release()
    {
        foreach (var entry in appearances.Values) DisposeEntry(entry);
        appearances.Clear();
        foreach (var texture in textures) texture.MarkRemoved();
        textures.Clear();
        foreach (var light in lights) light.Native.Dispose();
        lights.Clear();
    }

    internal void EnsureThread() => viewer.EnsureThread();
}

/// <summary>A viewer-owned texture image.</summary>
public sealed class ViewerTexture : IDisposable
{
    private readonly ViewerRendering owner;
    internal ViewerTexture(ViewerRendering owner, Image_PixMap native, int width, int height)
    { this.owner = owner; Native = native; Width = width; Height = height; }
    internal Image_PixMap Native { get; private set; }
    internal bool Removed { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public void Replace(ViewerPixelImage image) => owner.ReplaceTexture(this, image);
    internal void Replace(Image_PixMap native, int width, int height)
    { Native.Dispose(); Native = native; Width = width; Height = height; }
    internal void Ensure(ViewerRendering expected)
    {
        if (!ReferenceEquals(owner, expected)) throw new ArgumentException("Resource belongs to another viewer.");
        owner.EnsureThread(); ObjectDisposedException.ThrowIf(Removed, this);
    }
    internal void MarkRemoved() { if (Removed) return; Removed = true; Native.Dispose(); }
    public void Dispose() { owner.RemoveTexture(this); GC.SuppressFinalize(this); }
}
