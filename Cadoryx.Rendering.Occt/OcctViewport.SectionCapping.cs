using Cadoryx.Db;
using Cadoryx.Rendering;
using OcctSharp;
using OcctSharp.OwnedValues;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private List<SectionCapAppearance> appliedSectionCaps = [];
    private bool sectionClipRecoveryRequired;

    private static SectionCapAppearance SectionCapping(SectionView section)
    {
        var appearance = section.Cap ?? new SectionCapAppearance(SectionFill.None, 0xFF000000);
        appearance.Validate();
        return appearance;
    }

    internal static AspectHatchStyle NativeSectionHatch(SectionHatch hatch) => hatch switch
    {
        SectionHatch.Diagonal45 => AspectHatchStyle.Aspect_HS_DIAGONAL_45,
        SectionHatch.Diagonal135 => AspectHatchStyle.Aspect_HS_DIAGONAL_135,
        SectionHatch.CrossDiagonal => AspectHatchStyle.Aspect_HS_GRID_DIAGONAL,
        SectionHatch.Grid => AspectHatchStyle.Aspect_HS_GRID,
        SectionHatch.Horizontal => AspectHatchStyle.Aspect_HS_HORIZONTAL,
        SectionHatch.Vertical => AspectHatchStyle.Aspect_HS_VERTICAL,
        _ => throw new ArgumentOutOfRangeException(nameof(hatch))
    };

    private sealed class SectionClipTarget(ViewerClipPlane plane) : ISectionClipTarget
    {
        public ViewerPlaneEquation Equation
        {
            get
            {
                var native = plane.GetEquation();
                return new ViewerPlaneEquation(native.X, native.Y, native.Z, native.W);
            }
        }
        // Use raw coefficients and live state; legacy Equation/IsEnabled caches are not updated by these APIs.
        public void UpdateEquation(ViewerPlaneEquation equation) =>
            plane.SetEquation(new OcctSharp.Values.Vector4d(equation.A, equation.B, equation.C, equation.D));
        public ISectionClipSnapshot CaptureCapping() => new NativeCappingSnapshot(plane);
        public void ApplyAppearance(SectionCapAppearance appearance) => ApplyNativeSectionCapping(plane, appearance);
    }

    private sealed class NativeCappingSnapshot : ISectionClipSnapshot
    {
        private readonly ViewerClipPlane target;
        private readonly Graphic3dClipPlane backup;
        private readonly Graphic3dAspectFillArea3d aspect;
        private readonly bool enabled;
        public NativeCappingSnapshot(ViewerClipPlane target)
        {
            this.target = target;
            backup = target.Clone();
            Graphic3dAspectFillArea3d? captured = null;
            try
            {
                captured = backup.CappingAspect() ?? throw new CadValidationException("A complete section capping aspect is required before changing it.");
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

    private static void ApplyNativeSectionCapping(ViewerClipPlane plane, SectionCapAppearance appearance)
    {
        appearance.Validate();
        if (appearance.Fill == SectionFill.None) { plane.SetCapping(false); return; }
        var rgb = ToViewerColor(appearance.Argb);
        using var color = QuantityColor.Create(rgb.Red, rgb.Green, rgb.Blue, QuantityTypeOfColor.Quantity_TOC_RGB);
        plane.SetCapping(false);
        plane.SetCappingColor(color);
        using (var material = plane.CappingMaterial())
        {
            // Explicit application policy; the native setter performs no diffuse synchronization.
            material.SetDiffuseColor(color);
            plane.SetCappingMaterial(material);
        }
        if (appearance.Fill == SectionFill.Hatch)
        {
            plane.SetCappingHatch(NativeSectionHatch(appearance.Hatch));
            plane.SetCappingHatchOn();
        }
        else plane.SetCappingHatchOff();
        plane.SetCapping(true);
    }
}
