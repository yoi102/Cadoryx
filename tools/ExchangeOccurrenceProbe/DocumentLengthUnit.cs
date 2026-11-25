using System.Runtime.CompilerServices;
using Cadoryx.NativeOcct.Xde;
using OCCT;

// The XCAF document length-unit attribute. The application reads none of it, so XdeDocument has no accessor: this reads the same native document.
internal static class DocumentLengthUnit
{
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="document")]
    private static extern ref Handle_TDocStd_Document Native(XdeDocument owner);

    /// <summary>Metres per model unit, or null when the document declares none.</summary>
    internal static double? Read(XdeDocument document)
    {
        double metres=0;
        return Handle_XCAFDoc_DocumentTool.GetLengthUnit(Native(document),ref metres)?metres:null;
    }
}
