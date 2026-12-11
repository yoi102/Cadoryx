using Cadoryx.Db.Drawings;

namespace Cadoryx.Kernel.Abstractions.Drawings;

/// <summary>Writes a developed sheet-metal flat pattern to a 1:1 DXF file without coupling view models directly to Cadoryx.Dwg.</summary>
public interface ISheetMetalFlatDxfWriter
{
    void Write(SheetMetalFlatPattern blank, DrawingCaptionLanguage language, string path);
}
