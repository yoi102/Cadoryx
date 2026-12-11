using Cadoryx.Editor.Sketches;

namespace Cadoryx.Editor.Sketches;

/// <summary>Reads 2D sketch geometry from a DWG file without coupling view models directly to ACadSharp/Cadoryx.Dwg.</summary>
public interface ISketchDwgReader
{
    SketchDxfContent Read(string path);
}
