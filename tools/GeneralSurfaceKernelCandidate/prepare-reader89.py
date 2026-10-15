"""Prepare reviewable typed reader integration; do not alter root or consume an unqualified SDK."""
from pathlib import Path
import hashlib
import json

root = Path(__file__).resolve().parents[2]
sdk = root.parent / 'OcctSharp/OcctSharp/artifacts/d8-unit-1/workspace/OcctSharp'
original = root / 'Cadoryx.Kernel.Occt/OcctGeneralSurfaceDataReader.cs'
guard_api = sdk / 'src/OcctSharp/Generated/Modeling/Modeling.OriginalSurfaceGuard.Generated.cs'
coefficient_api = sdk / 'src/OcctSharp/Generated/Modeling/Modeling.FreeformSurfaceCoefficients.Generated.cs'
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
text = original.read_text(encoding='utf-8-sig')
anchor = '        using var snapshot = RepairSnapshot.Create(face);'
old_reader = '        FreeformSurfaceDefinition definition = FreeformAuthoring.GetSurfaceDefinition(ownedFace);'
assert text.count(anchor) == text.count(old_reader) == 1
api_text = guard_api.read_text(encoding='utf-8-sig')
assert 'InspectOriginalSurfaceRepresentation(Shape originalFace)' in api_text
assert 'InspectOriginalFacePCurveRepresentations(Shape originalFace)' in api_text
preflight = '''        // Both inspections apply to the retained original geometry. A copied
        // surface may clear its evaluator, so no copy or world reader precedes them.
        var originalRepresentation = FreeformAuthoring.InspectOriginalSurfaceRepresentation(face);
        if (originalRepresentation.HasAlternateEvaluator)
            throw new ArgumentException("Original surface uses an alternate evaluator; its pole array cannot certify the actual geometry.");
        _ = FreeformAuthoring.InspectOriginalFacePCurveRepresentations(face);
        var nativeCoefficients = FreeformAuthoring.GetSurfaceCoefficientSnapshot(face);
        var definition = nativeCoefficients.Definition;
        var expectedKind = originalRepresentation.OriginalKind switch
        {
            SurfaceGeometryType.BezierSurface => FreeformGeometryKind.Bezier,
            SurfaceGeometryType.BSplineSurface => FreeformGeometryKind.BSpline,
            _ => throw new ArgumentException("Unsupported original coefficient surface family.")
        };
        if (definition.Kind != expectedKind ||
            nativeCoefficients.NativeWeights.Count != checked(definition.UPoleCount * definition.VPoleCount) ||
            nativeCoefficients.NativeWeights.Any(weight => !double.IsFinite(weight) || weight <= 0) ||
            (definition.Weights.Count == 0
                ? nativeCoefficients.NativeWeights.Any(weight => weight != 1d)
                : !definition.Weights.SequenceEqual(nativeCoefficients.NativeWeights)))
            throw new InvalidDataException("The native dense coefficients and exact surface definition disagree.");
'''
updated = text.replace(anchor, preflight + anchor).replace(old_reader + '\n', '')
assert updated.index('InspectOriginalSurfaceRepresentation(face)') < updated.index('InspectOriginalFacePCurveRepresentations(face)') < updated.index('GetSurfaceCoefficientSnapshot(face)') < updated.index('RepairSnapshot.Create(face)')
out = root / 'artifacts/d8-reader89-source-draft1'
assert not out.exists(), 'Preserve prior integration draft'
out.mkdir()
draft = out / original.name
draft.write_text(updated, encoding='utf-8')
record = dict(state='TYPED_READER89_INTEGRATION_SOURCE_DRAFT_NOT_COMPILED_OR_APPLIED',
    original=dict(path=str(original), sha256=sha(original)), draft=dict(path=str(draft), sha256=sha(draft)),
    provisionalGeneratedApiSources=[dict(path=str(p),sha256=sha(p)) for p in (guard_api,coefficient_api)],
    originalSurfaceAndPCurveChecksBeforeCopy=True, denseWeightsNotRationalFlagUsed=True,
    originalUntilBoundaryAndMaterialChecksRetained=True,
    SDKPackageAccepted=False, compiled=False, runtimeVerified=False, rootApplied=False, AFComplete=False)
(out / 'preparation.json').write_text(json.dumps(record, indent=2)+'\n', encoding='utf-8')
print('Typed reader draft prepared with both original checks before any copy; root unchanged, runtime not verified.')
