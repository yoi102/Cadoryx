using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Exchange;

public sealed record StlWriteOptions(double LinearDeflection, double AngularDeflection, bool Binary)
{
    public static StlWriteOptions Default { get; } = new(0.1, 0.5, true);
}

public static partial class NativeShapeExchange
{
    public static TopoDS_Shape ReadIges(string filePath)
    {
        string path = InputPath(filePath);
        OcctRuntime.Initialize();
        using var reader = new IGESControl_Reader();
        if (reader.ReadFile(path) != IFSelect_ReturnStatus.IFSelect_RetDone)
            throw new IOException("OCCT could not read the IGES file.");
        if (reader.TransferRoots() <= 0)
            throw new InvalidOperationException("The IGES file produced no transferable roots.");
        return RequireResult(reader.OneShape(), "IGES transfer");
    }

    public static string WriteIges(TopoDS_Shape shape, string filePath)
    {
        NativeTopology.RequireShape(shape);
        string path = OutputPath(filePath);
        using var writer = new IGESControl_Writer("MM", 1);
        if (!writer.AddShape(shape)) throw new InvalidOperationException("OCCT could not transfer the shape to IGES.");
        if (!writer.Write(path)) throw new IOException("OCCT could not write the IGES file.");
        return path;
    }

    public static TopoDS_Shape ReadStl(string filePath)
    {
        string path = InputPath(filePath);
        OcctRuntime.Initialize();
        using var stage = ExchangePathStage.ForInput(path);
        using var reader = new StlAPI_Reader();
        var shape = new TopoDS_Shape();
        try
        {
            if (!reader.Read(shape, stage.NativePath)) throw new IOException("OCCT could not read the STL file.");
            if (shape.IsNull()) throw new InvalidOperationException("The STL transfer produced a null shape.");
            return shape;
        }
        catch { shape?.Dispose(); throw; }
    }

    public static string WriteStl(TopoDS_Shape shape, string filePath, StlWriteOptions? options = null)
    {
        NativeTopology.RequireShape(shape);
        string path = OutputPath(filePath);
        options ??= StlWriteOptions.Default;
        if (!double.IsFinite(options.LinearDeflection) || options.LinearDeflection <= 0 ||
            !double.IsFinite(options.AngularDeflection) || options.AngularDeflection <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "STL deflections must be finite and greater than zero.");
        using var stage = ExchangePathStage.ForOutput(path);
        using var mesh = Handle_BRepMesh_IncrementalMesh.Create(shape, options.LinearDeflection, false, options.AngularDeflection, true);
        using var writer = new StlAPI_Writer();
        writer.SetASCIIMode(!options.Binary);
        if (!writer.Write(shape, stage.NativePath)) throw new IOException("OCCT could not write the STL file.");
        stage.Complete();
        return path;
    }

    private static string InputPath(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string path = Path.GetFullPath(filePath);
        if (!File.Exists(path)) throw new FileNotFoundException("The input file does not exist.", path);
        return path;
    }

    private static string OutputPath(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string path = Path.GetFullPath(filePath);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        return path;
    }

    private static TopoDS_Shape RequireResult(TopoDS_Shape shape, string operation)
    {
        if (!shape.IsNull()) return shape;
        shape?.Dispose();
        throw new InvalidOperationException($"The {operation} produced a null shape.");
    }
}
