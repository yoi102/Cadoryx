"""Copy existing sketch author algorithms and replace their old ABI entry points."""
import json
from pathlib import Path
import re

from inventory import ROOT, sha

SOURCE = Path(r'C:\Users\yoiri\source\repos\OcctSharp\OcctSharp\src\OcctSharp')
DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def replace_between(text, first, last, replacement):
    start = text.index(first)
    end = text.index(last, start)
    return text[:start] + replacement + text[end:]


def main():
    report = DEST / 'sketch-authors-batch1.json'
    assert not report.exists(), 'Preserve prior source evidence'
    types_source = SOURCE / 'SketchTypes.cs'
    modeling_source = SOURCE / 'SketchModeling.cs'
    types = types_source.read_text('utf-8-sig')
    types = types.replace('using OcctSharp.Interop;', 'using OCCT;\nusing Shape = OCCT.TopoDS_Shape;')
    types = types.replace('namespace OcctSharp;', 'namespace Cadoryx.NativeOcct;')
    types = re.sub(r'\b(?:GpPoint|GpXyz)\b', 'ModelPoint', types)
    types = replace_between(types, '    internal SketchPlaneRaw ToRaw()', '    internal ModelPoint ToWorldDirection',
        '    internal gp_Pln BuildNative() => NativeSketchCurve.BuildPlane(this);\n\n')
    types = replace_between(types, '    internal unsafe TResult WithRaw', '    private SketchCurve2d Copy',
        '    internal Handle_Geom2d_Curve BuildNative() => NativeSketchCurve.Build(this);\n\n')

    modeling = modeling_source.read_text('utf-8-sig')
    chain_start = modeling.index('public readonly record struct SketchDiagnostic(')
    profile_start = modeling.index('/// <summary>One closed outer loop')
    chain = modeling[chain_start:profile_start]
    chain = replace_between(chain, '    public unsafe Shape BuildWire', '    public Shape Offset(',
        '    public Shape BuildWire(SketchPlane plane)\n'
        '    {\n'
        '        ArgumentNullException.ThrowIfNull(plane);\n'
        '        return NativeSketchTopology.BuildWire(curves, plane, Tolerance);\n'
        '    }\n\n')
    chain = chain.replace('FreeformAuthoring.OffsetPlanarWire', 'NativeSketchTopology.OffsetPlanarWire')
    chain = chain.replace('InspectionPropertyKind.Length', 'MassPropertyKind.Length').replace('BoundingBox3d', 'ModelBounds')
    chain = replace_between(chain, '        NativeError.ThrowIfFailed(NativeMethods.SketchWireContains',
        '    internal SketchCurveChain2d Reverse()',
        '        return NativeSketchTopology.Contains(wire, point, tolerance);\n'
        '    }\n\n')

    profile = modeling[profile_start:]
    profile = replace_between(profile, '    public unsafe Shape CreateFace', '    public Shape Extrude(',
        '    public Shape CreateFace(SketchPlane plane)\n'
        '    {\n'
        '        ArgumentNullException.ThrowIfNull(plane);\n'
        '        using var outer = Outer.BuildWire(plane);\n'
        '        var inner = new List<Shape>();\n'
        '        try\n'
        '        {\n'
        '            foreach (var hole in holes)\n'
        '            {\n'
        '                var wire = hole.BuildWire(plane);\n'
        '                try { inner.Add(wire); }\n'
        '                catch { wire.Dispose(); throw; }\n'
        '            }\n'
        '            return NativeSketchTopology.CreateFace(outer, inner);\n'
        '        }\n'
        '        finally { foreach (var wire in inner) wire.Dispose(); }\n'
        '    }\n\n')
    profile = profile.replace('using GpVec direction = GpVec.Create(', 'using var direction = new gp_Vec(')
    profile = profile.replace('GpPoint origin = plane.ToWorld(axisOrigin); GpXyz direction = plane.ToWorldDirection(axisDirection);',
        'ModelPoint origin = plane.ToWorld(axisOrigin); ModelPoint direction = plane.ToWorldDirection(axisDirection);')
    profile = profile.replace('        using GpAx1 axis = GpAx1.Create(origin.X, origin.Y, origin.Z, direction.X, direction.Y, direction.Z);',
        '        using var point = new gp_Pnt(origin.X, origin.Y, origin.Z);\n'
        '        using var unit = new gp_Dir(direction.X, direction.Y, direction.Z);\n'
        '        using var axis = new gp_Ax1(point, unit);')
    profile = replace_between(profile, '    public static XdeLabel AddToXde', '    private static void ValidateNesting(', '')

    diagnostics_source = SOURCE / 'Generated/Consumers/SketchDiagnostics.Generated.cs'
    diagnostics = diagnostics_source.read_text('utf-8-sig')
    diagnostics = diagnostics[diagnostics.index('public enum SketchDiagnosticCode'):]
    header = 'using OCCT;\nusing Shape = OCCT.TopoDS_Shape;\n\nnamespace Cadoryx.NativeOcct;\n\n'
    outputs = {
        'Cadoryx.NativeOcct/SketchTypes.cs': types,
        'Cadoryx.NativeOcct/SketchCurveChain2d.cs': header + chain,
        'Cadoryx.NativeOcct/SketchProfile2d.cs': header + profile,
        'Cadoryx.NativeOcct/SketchDiagnostics.cs': 'namespace Cadoryx.NativeOcct;\n\n' + diagnostics,
    }
    assert not any((ROOT / name).exists() for name in outputs)
    rows = []
    for name, text in outputs.items():
        text = re.sub(r'^#pragma warning (?:disable|restore) CS1591\n', '', text, flags=re.MULTILINE).strip() + '\n'
        assert not any(marker in text for marker in ('OcctSharp', 'NativeMethods', 'WithRaw', 'nint', 'unsafe'))
        path = ROOT / name
        with path.open('x', encoding='utf-8', newline='\n') as output:
            output.write(text)
        rows.append(dict(path=name, sha256=sha(path)))
    with report.open('x', encoding='utf-8') as output:
        json.dump(dict(state='SKETCH_AUTHOR_ALGORITHMS_SOURCE_PORTED_PENDING_NATIVE_IMPLEMENTATION_AND_CONSUMERS',
            sources=[dict(path=str(path), sha256=sha(path)) for path in (types_source, modeling_source, diagnostics_source)],
            outputs=rows, unusedSdkExchangeConvenienceMethods=['AddToXde', 'WriteStep', 'WriteIges'],
            compilation='NOT RUN', tests='NOT RUN', legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(sourceFiles=3, outputFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
