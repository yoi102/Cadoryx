using OCCT;
using Cadoryx.Db;
using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private List<SectionCapAppearance> appliedSectionCaps = [];
    private bool sectionClipRecoveryRequired;

    /// <summary>
    /// The cap a section is drawn with. A pattern without a chosen period repeats about 25 times across the model, so it reads at any
    /// model size; <paramref name="modelSizeMm"/> is the diagonal of the model's box.
    /// </summary>
    private static SectionCapAppearance SectionCapping(SectionView section, double modelSizeMm)
    {
        var appearance = section.Cap ?? SectionCapAppearance.None;
        appearance.Validate();
        if (appearance.Pattern && appearance.PatternPeriodMm == 0)
            appearance = appearance with { PatternPeriodMm = Math.Clamp(modelSizeMm / 25, 0.01, 1e6) };
        return appearance;
    }

    private sealed class SectionClipTarget(ViewerClipPlane plane) : ISectionClipTarget
    {
        public ViewerPlaneEquation Equation => plane.GetEquation();
        // Use raw coefficients and live state; legacy Equation/IsEnabled caches are not updated by these APIs.
        public void UpdateEquation(ViewerPlaneEquation equation) =>
            plane.SetEquation(equation);
        public ISectionClipSnapshot CaptureCapping() => new NativeCappingSnapshot(plane);
        public void ApplyAppearance(SectionCapAppearance appearance) => ApplyNativeSectionCapping(plane, appearance);
    }

    private sealed class NativeCappingSnapshot : ISectionClipSnapshot
    {
        private readonly global::OCCT.Handle_Graphic3d_ClipPlane target;
        private readonly global::OCCT.Handle_Graphic3d_ClipPlane backup;
        private readonly global::OCCT.Handle_Graphic3d_AspectFillArea3d aspect;
        private readonly bool enabled;
        public NativeCappingSnapshot(ViewerClipPlane target)
        {
            this.target = target.Native;
            backup = this.target.Clone();
            global::OCCT.Handle_Graphic3d_AspectFillArea3d? captured = null;
            try
            {
                captured = backup.CappingAspect();
                if (captured.IsNull()) throw CadMessage.Failure("Ui.SectionCappingAspectIncomplete","A complete section capping aspect is required before changing it.");
                enabled = backup.IsCapping();
                aspect = captured;
            }
            catch (Exception failure)
            {
                Exception? retained = failure;
                DisposeOwnedResource(captured, ref retained);
                DisposeOwnedResource(backup, ref retained);
                // Preparation did not change a plane, but failed owner release is still uncertain.
                if (failure.Data.Contains(CleanupFailureDataKey))
                    failure.Data["Cadoryx.SectionClipStateRequiresRecovery"] = true;
                throw;
            }
        }
        public void Restore()
        {
            Exception? failure = null;
            RunCleanup(() => target.SetCappingAspect(aspect), ref failure);
            RunCleanup(() => target.SetCapping(enabled), ref failure);
            // Never replay color/material setters after restoring the complete aspect.
            ThrowCleanupFailure(failure);
        }
        public void Dispose()
        {
            Exception? failure = null;
            DisposeOwnedResource(aspect, ref failure);
            DisposeOwnedResource(backup, ref failure);
            ThrowCleanupFailure(failure);
        }
    }

    /// <summary>
    /// Fill only: the cap color, made translucent by the fill alpha. With a pattern the cap is drawn with a tile (<see cref="SectionCapPattern"/>)
    /// that holds both colors: its transparent background (no fill) is cut away, a translucent fill is blended.
    /// </summary>
    private static void ApplyNativeSectionCapping(ViewerClipPlane clipPlane, SectionCapAppearance appearance)
    {
        appearance.Validate();
        var plane = clipPlane.Native;
        if (!appearance.Visible) { plane.SetCapping(false); return; }
        if (appearance.Pattern && appearance.PatternPeriodMm <= 0)
            throw new ArgumentException("A patterned cap needs its period.", nameof(appearance));
        var rgb = ToViewerColor(appearance.Fill ? appearance.FillArgb : appearance.PatternArgb);
        double alpha = appearance.Fill ? appearance.FillAlpha / 255.0 : 1;
        using var color = new global::OCCT.Quantity_Color(rgb.Red, rgb.Green, rgb.Blue, global::OCCT.Quantity_TypeOfColor.Quantity_TOC_RGB);
        plane.SetCapping(false);
        plane.SetCappingHatchOff();
        plane.SetCappingColor(color);
        using (var material = plane.CappingMaterial())
        {
            // Explicit application policy; the native setter performs no diffuse synchronization.
            material.SetDiffuseColor(color);
            material.SetTransparency(appearance.Pattern ? 0f : (float)(1 - alpha));
            plane.SetCappingMaterial(material);
        }
        if (appearance.Pattern)
        {
            var tile = new ViewerPixelImage(SectionCapPattern.Size, SectionCapPattern.Size, SectionCapPattern.Pixels(appearance));
            using var texture = clipPlane.Viewer.Rendering.CreateCappingTexture(tile, appearance.PatternPeriodMm);
            plane.SetCappingTexture(texture);
        }
        else
        {
            using var none = new global::OCCT.Handle_Graphic3d_TextureMap();
            plane.SetCappingTexture(none);
        }
        using (var aspect = plane.CappingAspect())
        {
            var mode = !appearance.Fill ? global::OCCT.Graphic3d_AlphaMode.Graphic3d_AlphaMode_Mask
                : alpha < 1 ? global::OCCT.Graphic3d_AlphaMode.Graphic3d_AlphaMode_Blend : global::OCCT.Graphic3d_AlphaMode.Graphic3d_AlphaMode_Opaque;
            aspect.SetAlphaMode(mode, 0.5f);
            // The aspect is shared with the plane; setting it again marks it changed for the renderer.
            plane.SetCappingAspect(aspect);
        }
        plane.SetCapping(true);
    }
}
