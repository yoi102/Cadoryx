using OCCT;

namespace Cadoryx.NativeOcct;

/// <summary>XDE document factories, OCAF persistence and STEP/IGES exchange on the private application.</summary>
public sealed partial class XdeDocument
{
    /// <summary>Creates an empty BinXCAF document with every XDE tool attribute initialized.</summary>
    public static XdeDocument Create()
    {
        OcctRuntime.Initialize();
        var application = CreateApplication();
        TDocStd_Document document = null;
        try
        {
            using (var format = new TCollection_ExtendedString("BinXCAF", true)) application.NewDocument(format, ref document);
            if (document.IsNull()) throw new GeometryInspectionException("OCCT returned a null XDE document.");
            document.SetUndoLimit(10);
            InitializeTools(document);
            return new XdeDocument(application, document);
        }
        catch { document?.Dispose(); application?.Dispose(); throw; }
    }

    /// <summary>Opens a BinXCAF or XmlXCAF document through a fresh private application.</summary>
    public static XdeDocument Open(string filePath)
    {
        string path = ExistingPath(filePath);
        OcctRuntime.Initialize();
        var application = CreateApplication();
        TDocStd_Document document = null;
        try
        {
            PCDM_ReaderStatus status;
            using (var native = new TCollection_ExtendedString(path, true)) status = application.Open(native, ref document);
            if (status != PCDM_ReaderStatus.PCDM_RS_OK || document.IsNull())
                throw new IOException("OCCT could not open the binary XDE document.");
            document.SetUndoLimit(10);
            InitializeTools(document);
            return new XdeDocument(application, document);
        }
        catch { document?.Dispose(); application?.Dispose(); throw; }
    }

    /// <summary>Saves BinXCAF (default) or XmlXCAF after all commands are closed. Returns the full path.</summary>
    public string Save(string filePath, bool xml = false)
    {
        RequireClosedCommand();
        string path = OutputPath(filePath);
        using (var format = new TCollection_ExtendedString(xml ? "XmlXCAF" : "BinXCAF", true)) document.ChangeStorageFormat(format);
        PCDM_StoreStatus status;
        using (var native = new TCollection_ExtendedString(path, true)) status = application.SaveAs(document, native);
        if (status != PCDM_StoreStatus.PCDM_SS_OK) throw new IOException("OCCT could not save the requested document format.");
        return path;
    }

    public static XdeDocument ReadExchange(string filePath, XdeExchangeFormat? format = null) =>
        ResolveExchangeFormat(filePath, format) switch
        {
            XdeExchangeFormat.Step => ReadStep(filePath),
            XdeExchangeFormat.Iges => ReadIges(filePath),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

    public static XdeDocument ReadStep(string filePath) => ReadStep(filePath, new XdeStepReadOptions());

    /// <summary>
    /// Reads STEP through STEPCAF with the original relationship normalization, exact offset scope,
    /// pre-transfer of styled targets and explicit presentation-style recovery.
    /// </summary>
    public static XdeDocument ReadStep(string filePath, XdeStepReadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string path = ExistingPath(filePath);
        var result = Create();
        try
        {
            using var reader = new STEPCAFControl_Reader();
            reader.SetColorMode(options.ReadColors); reader.SetNameMode(options.ReadNames);
            reader.SetLayerMode(options.ReadLayers); reader.SetPropsMode(options.ReadValidationProperties);
            reader.SetMetaMode(true); reader.SetProductMetaMode(true); reader.SetSHUOMode(true);
            reader.SetGDTMode(options.ReadGdt); reader.SetMatMode(options.ReadMaterials); reader.SetViewMode(options.ReadSavedViews);
            // ChangeReader returns an STEPControl_Reader value sharing the same XSControl_WorkSession
            // handle; reading, the offset scope and style pre-transfer act on that shared session.
            using var inner = reader.ChangeReader();
            if (StepReadCompatibility.ReadFile(inner, path) != IFSelect_ReturnStatus.IFSelect_RetDone)
                throw new InvalidOperationException("OCCT could not read STEP into the XDE document.");
            using (new ExactStepOffsetReadScope(inner))
            {
                if (options.ReadColors) PreTransferStepStyleTargets(inner);
                if (!reader.Transfer(result.document))
                    throw new InvalidOperationException("OCCT could not transfer STEP into the XDE document.");
            }
            ExactStepOffsets.CompleteImportedPlanarOffsetPcurves(result.document);
            if (options.ReadColors) RecoverStepPresentationStyles(inner, result.document);
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    /// <summary>Reads IGES through IGESCAF with names, colors and layers.</summary>
    public static XdeDocument ReadIges(string filePath)
    {
        string path = ExistingPath(filePath);
        var result = Create();
        try
        {
            using var reader = new IGESCAFControl_Reader();
            reader.SetNameMode(true); reader.SetColorMode(true); reader.SetLayerMode(true);
            var status = reader.ReadFile(path);
            if (status != IFSelect_ReturnStatus.IFSelect_RetDone)
                throw new IOException($"OCCT could not read IGES into XDE; status {(int)status}.");
            if (!reader.Transfer(result.document))
                throw new InvalidOperationException("OCCT could not transfer IGES into the XDE document.");
            // The retired SDK cloned every root into a second owned document (XCAFDoc_Editor::CloneMetaData
            // with a visual-material map). That map-pointer overload is the pending XDE-CLONE-METADATA wrapper
            // contract; the transfer document is already caller-owned here and outlives the reader.
            if (result.GetFreeShapes().Length == 0)
                throw new InvalidOperationException("An IGES input produced no free XDE shape roots.");
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    // The retired SDK's parameterless export used AsIs with the AP214 IS schema.
    public void WriteStep(string filePath) => WriteStep(filePath, new XdeStepWriteOptions(Schema: XdeStepSchema.Ap214Is));

    public void WriteStep(string filePath, XdeStepWriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.ModelType)) throw new ArgumentOutOfRangeException(nameof(options), "The STEP model type is outside the supported range.");
        if (!Enum.IsDefined(options.Schema)) throw new ArgumentOutOfRangeException(nameof(options), "The STEP schema is outside the supported range.");
        RequireClosedCommand();
        string path = OutputPath(filePath);
        using var writer = new STEPCAFControl_Writer();
        writer.SetColorMode(options.WriteColors); writer.SetNameMode(options.WriteNames); writer.SetLayerMode(options.WriteLayers);
        writer.SetPropsMode(options.WriteValidationProperties); writer.SetMetadataMode(true); writer.SetSHUOMode(true);
        writer.SetDimTolMode(options.WriteGdt); writer.SetMaterialMode(options.WriteMaterials); writer.SetVisualMaterialMode(true);
        using var parameters = new DESTEP_Parameters();
        parameters.InitFromStatic();
        parameters.WriteSchema = (DESTEP_Parameters.WriteMode_StepSchema)(int)options.Schema;
        if (HasExactOffsets())
        {
            WriteStepExactOffsets(path, options, parameters);
            return;
        }
        lock (ExactStepOffsets.TransferGate)
            if (!writer.Transfer(document, parameters, (STEPControl_StepModelType)(int)options.ModelType))
                throw new InvalidOperationException("OCCT could not transfer the XDE document to STEP.");
        var status = writer.Write(path);
        if (status != IFSelect_ReturnStatus.IFSelect_RetDone)
            throw new IOException($"OCCT wrote the XDE STEP document with non-success status {(int)status}.");
    }

    /// <summary>
    /// Original OcctSharp_ExactStepXdeWriteScope: the complete document is relocated into a private
    /// application, stored and reloaded so its geometry owns independent TShapes, the private offset
    /// curves get their writable transfer skeleton, the transfer runs with every shape-process operation
    /// disabled, and the STEP graph is then completed with the exact offset curves (no fitting).
    /// The author document is never modified.
    /// </summary>
    private void WriteStepExactOffsets(string path, XdeStepWriteOptions options, DESTEP_Parameters parameters)
    {
        string directory = Path.Combine(Path.GetTempPath(), "cadoryx-exact-step-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var privateApplication = CreateApplication();
        TDocStd_Document? relocated = null, isolated = null;
        try
        {
            relocated = XdeTreeCopy.RelocateFullTree(document, privateApplication);
            string file = Path.Combine(directory, "exact.xbf");
            using (var native = new TCollection_ExtendedString(file, true))
                if (privateApplication.SaveAs(relocated, native) != PCDM_StoreStatus.PCDM_SS_OK)
                    throw new IOException("Exact XDE private document could not be stored.");
            privateApplication.Close(relocated);
            relocated.Dispose(); relocated = null;
            using (var native = new TCollection_ExtendedString(file, true))
                if (privateApplication.Open(native, ref isolated) != PCDM_ReaderStatus.PCDM_RS_OK || isolated.IsNull())
                    throw new IOException("Exact XDE private document could not be reloaded.");
            XdeTreeCopy.RestoreOmittedLabelsAndCaches(document, isolated!);
            XdeTreeCopy.RequireMatchingAttributes(document, isolated!);
            using var geometry = XdeTreeCopy.DocumentGeometry(isolated!);
            var author = XdeTreeCopy.DocumentNamedShapes(document);
            try { XdeTreeCopy.RequireIndependentGeometry(author, geometry); }
            finally { foreach (var shape in author) shape?.Dispose(); }
            // Exact geometry is copied before the private shapes receive their transfer skeleton.
            using var exact = new BRepBuilderAPI_Copy(geometry, true, false);
            if (!exact.IsDone()) throw new GeometryInspectionException("Exact XDE private geometry copy failed.");
            ExactStepOffsets.PrepareTransferSkeleton(geometry);
            using var writer = new STEPCAFControl_Writer();
            writer.SetColorMode(options.WriteColors); writer.SetNameMode(options.WriteNames); writer.SetLayerMode(options.WriteLayers);
            writer.SetPropsMode(options.WriteValidationProperties); writer.SetMetadataMode(true); writer.SetSHUOMode(true);
            writer.SetDimTolMode(options.WriteGdt); writer.SetMaterialMode(options.WriteMaterials); writer.SetVisualMaterialMode(true);
            lock (ExactStepOffsets.TransferGate)
            {
                using (new ExactStepOffsets.ShapeProcessDisabled(writer.SetShapeProcessFlags))
                    if (!writer.Transfer(isolated, parameters, (STEPControl_StepModelType)(int)options.ModelType))
                        throw new InvalidOperationException("OCCT could not transfer the exact private XDE document to STEP.");
                using (var stepWriter = writer.ChangeWriter()) ExactStepOffsets.CompleteTransferred(stepWriter, exact);
            }
            var status = writer.Write(path);
            if (status != IFSelect_ReturnStatus.IFSelect_RetDone)
                throw new IOException($"OCCT wrote the exact XDE STEP document with non-success status {(int)status}.");
        }
        finally
        {
            try
            {
                if (relocated is not null && !relocated.IsNull()) privateApplication.Close(relocated);
                if (isolated is not null && !isolated.IsNull()) privateApplication.Close(isolated);
            }
            finally
            {
                relocated?.Dispose(); isolated?.Dispose(); privateApplication.Dispose();
                try { Directory.Delete(directory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    public void WriteIges(string filePath) => WriteIges(filePath, new XdeIgesWriteOptions());

    public void WriteIges(string filePath, XdeIgesWriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        RequireClosedCommand();
        string path = OutputPath(filePath);
        // IGESCAF silently omits linear-extrusion surfaces with a line basis in surface transfer mode.
        // The original converted exactly those faces with a NewSurface override; see ConvertLineExtrusionsForIges.
        var (lineExtrusion, _) = ExtrusionSurfaceKinds();
        // Convert inside an OCAF command that is always aborted: the document itself stays unchanged.
        if (lineExtrusion) document.NewCommand();
        try
        {
            if (lineExtrusion) ConvertLineExtrusionsForIges();
            using var writer = new IGESCAFControl_Writer();
            writer.SetNameMode(options.WriteNames); writer.SetColorMode(options.WriteColors); writer.SetLayerMode(options.WriteLayers);
            if (!writer.Perform(document, path)) throw new IOException("OCCT could not write the XDE document as IGES.");
        }
        finally
        {
            if (lineExtrusion) document.AbortCommand();
        }
    }

    private void ConvertLineExtrusionsForIges()
    {
        using var tool = ShapeTool();
        using var labels = new TDF_LabelSequence();
        tool.GetShapes(labels);
        for (int index = 1; index <= labels.Length(); index++)
        {
            using var label = labels.Value(index);
            if (!XCAFDoc_ShapeTool.IsSimpleShape(label) || XCAFDoc_ShapeTool.IsReference(label)) continue;
            using var original = XCAFDoc_ShapeTool.GetShape(label);
            if (!HasLineExtrusionFace(original)) continue;
            // The original converted exactly the line-basis extrusion faces with a NewSurface override.
            // Here a private deep copy is converted in place: a line-basis extrusion is affinely
            // parameterized, so its trimmed B-spline conversion keeps (u, v) and every pcurve stays
            // valid. Curved-basis extrusions (which IGES writes natively) are left untouched.
            using var copier = new BRepBuilderAPI_Copy(original, true, false);
            if (!copier.IsDone()) throw new IOException("IGES extrusion conversion could not copy the part.");
            var result = copier.Shape();
            using var converted = result;
            ConvertLineExtrusionFaces(result);
            if (result.IsNull() || !NativeBrep.IsValid(result))
                throw new IOException("IGES extrusion conversion produced invalid topology.");
            using var beforeFaces = new TopTools_IndexedMapOfShape();
            using var afterFaces = new TopTools_IndexedMapOfShape();
            using var resultShapes = new TopTools_IndexedMapOfShape();
            using var used = new TopTools_IndexedMapOfShape();
            TopExp.MapShapes(original, TopAbs_ShapeEnum.TopAbs_FACE, beforeFaces);
            TopExp.MapShapes(result, TopAbs_ShapeEnum.TopAbs_FACE, afterFaces);
            TopExp.MapShapes(result, resultShapes);
            using var beforeArea = new GProp_GProps();
            using var afterArea = new GProp_GProps();
            BRepGProp.SurfaceProperties(original, beforeArea);
            BRepGProp.SurfaceProperties(result, afterArea);
            double sourceArea = Math.Abs(beforeArea.Mass()), resultArea = Math.Abs(afterArea.Mass());
            if (beforeFaces.Extent() != afterFaces.Extent() || !double.IsFinite(sourceArea) || !double.IsFinite(resultArea)
                || Math.Abs(sourceArea - resultArea) > Math.Max(1e-5, sourceArea * 1e-6))
                throw new IOException("IGES extrusion conversion changed face count or surface area.");
            using var subshapes = new TDF_LabelSequence();
            XCAFDoc_ShapeTool.GetSubShapes(label, subshapes);
            var mapped = new List<(TDF_Label Label, TopoDS_Shape Shape)>();
            try
            {
                for (int sub = 1; sub <= subshapes.Length(); sub++)
                {
                    var subLabel = subshapes.Value(sub);
                    using var before = XCAFDoc_ShapeTool.GetShape(subLabel);
                    var after = copier.ModifiedShape(before);
                    if (after.IsNull() || before.ShapeType() != after.ShapeType() || !resultShapes.Contains(after) || used.Contains(after))
                    {
                        subLabel.Dispose(); after.Dispose();
                        throw new IOException("IGES conversion has no unique subshape metadata correspondence.");
                    }
                    used.Add(after);
                    mapped.Add((subLabel, after));
                }
                tool.SetShape(label, result);
                foreach (var (subLabel, shape) in mapped) tool.SetShape(subLabel, shape);
            }
            finally { foreach (var (subLabel, shape) in mapped) { subLabel.Dispose(); shape.Dispose(); } }
        }
        tool.UpdateAssemblies();
    }

    // ---- helpers ---------------------------------------------------------------------------

    private static TDocStd_Application CreateApplication()
    {
        var application = new TDocStd_Application();
        try
        {
            // DefineFormat keeps the first driver for a format: install before any default registration.
            // The retired SDK installed native NamedData/NoteComment-safe driver subclasses here; those
            // overrides use the pending persistence-driver callback contract (D162, XDE-PERSIST-VIRTUAL).
            using (var bin = new BinXCAFDrivers_DocumentRetrievalDriver())
            using (var binWrite = new BinXCAFDrivers_DocumentStorageDriver())
            using (var reader = bin.Share())
            using (var writer = binWrite.Share())
                DefineFormat(application, "BinXCAF", "Binary XCAF Document", "xbf", reader, writer);
            using (var copyright = new TCollection_ExtendedString("Cadoryx; OCCT attribute persistence", true))
            using (var xml = new XmlXCAFDrivers_DocumentRetrievalDriver())
            using (var xmlWrite = new XmlXCAFDrivers_DocumentStorageDriver(copyright))
            using (var reader = xml.Share())
            using (var writer = xmlWrite.Share())
                DefineFormat(application, "XmlXCAF", "XML XCAF Document", "xml", reader, writer);
            return application;
        }
        catch { application?.Dispose(); throw; }
    }

    private static void DefineFormat(TDocStd_Application application, string format, string description, string extension,
        PCDM_RetrievalDriver reader, PCDM_StorageDriver writer)
    {
        using var f = new TCollection_AsciiString(format);
        using var d = new TCollection_AsciiString(description);
        using var e = new TCollection_AsciiString(extension);
        application.DefineFormat(f, d, e, reader, writer);
    }

    private static void InitializeTools(TDocStd_Document document)
    {
        using var main = document.Main();
        using (XCAFDoc_DocumentTool.ShapeTool(main)) { }
        using (XCAFDoc_DocumentTool.ColorTool(main)) { }
        using (XCAFDoc_DocumentTool.LayerTool(main)) { }
        using (XCAFDoc_DocumentTool.DimTolTool(main)) { }
        using (XCAFDoc_DocumentTool.MaterialTool(main)) { }
        using (XCAFDoc_DocumentTool.VisMaterialTool(main)) { }
        using (XCAFDoc_DocumentTool.ViewTool(main)) { }
        using (XCAFDoc_DocumentTool.ClippingPlaneTool(main)) { }
    }

    private static XdeExchangeFormat ResolveExchangeFormat(string filePath, XdeExchangeFormat? format)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (format is not null)
        {
            if (!Enum.IsDefined(format.Value)) throw new ArgumentOutOfRangeException(nameof(format));
            return format.Value;
        }
        return Path.GetExtension(filePath).ToUpperInvariant() switch
        {
            ".STEP" or ".STP" => XdeExchangeFormat.Step,
            ".IGES" or ".IGS" => XdeExchangeFormat.Iges,
            _ => throw new NotSupportedException("Only STEP (.step/.stp) and IGES (.iges/.igs) XDE exchange formats are supported.")
        };
    }

    private static string ExistingPath(string filePath)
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

    private IEnumerable<TopoDS_Shape> DefinitionShapes()
    {
        using var tool = ShapeTool();
        using var labels = new TDF_LabelSequence();
        tool.GetShapes(labels);
        for (int index = 1; index <= labels.Length(); index++)
        {
            using var label = labels.Value(index);
            if (XCAFDoc_ShapeTool.IsAssembly(label) || XCAFDoc_ShapeTool.IsReference(label)) continue;
            var shape = XCAFDoc_ShapeTool.GetShape(label);
            if (shape.IsNull()) { shape?.Dispose(); continue; }
            yield return shape;
        }
    }

    private bool HasExactOffsets()
    {
        foreach (var shape in DefinitionShapes())
            using (shape)
            {
                using var edges = new TopTools_IndexedMapOfShape();
                TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
                for (int i = 1; i <= edges.Extent(); i++)
                {
                    using var member = edges.FindKey(i);
                    using var edge = TKBRep.TopoDS_Edge(member);
                    double first = 0, last = 0;
                    using var curve = BRep_Tool.Curve(edge, ref first, ref last);
                    if (!curve.IsNull() && ExactStepOffsets.HasOffset(curve)) return true;
                }
            }
        return false;
    }

    private static bool IsLineExtrusion(TopoDS_Face face)
    {
        using var adaptor = new BRepAdaptor_Surface(face, true);
        if (adaptor.GetType_() != GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion) return false;
        using var basis = adaptor.BasisCurve();
        return basis.GetType_() == GeomAbs_CurveType.GeomAbs_Line;
    }

    private static bool HasLineExtrusionFace(TopoDS_Shape shape)
    {
        using var explorer = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE);
        for (; explorer.More(); explorer.Next())
        {
            using var current = explorer.Current();
            using var face = TKBRep.TopoDS_Face(current);
            if (IsLineExtrusion(face)) return true;
        }
        return false;
    }

    /// <summary>Replaces every line-basis extrusion surface of <paramref name="shape"/> (a private copy) by its
    /// parameter-preserving B-spline and re-keys the edge pcurves to the new surface.</summary>
    private static void ConvertLineExtrusionFaces(TopoDS_Shape shape)
    {
        using var faces = new TopTools_IndexedMapOfShape();
        TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_FACE, faces);
        using var builder = new BRep_Builder();
        for (int index = 1; index <= faces.Extent(); index++)
        {
            using var key = faces.FindKey(index);
            using var face = TKBRep.TopoDS_Face(key);
            if (!IsLineExtrusion(face)) continue;
            using var location = new TopLoc_Location();
            using var surface = BRep_Tool.Surface(face, location);
            double u1 = 0, u2 = 0, v1 = 0, v2 = 0;
            BRepTools.UVBounds(face, ref u1, ref u2, ref v1, ref v2);
            if (!(double.IsFinite(u1) && double.IsFinite(u2) && double.IsFinite(v1) && double.IsFinite(v2)) || u1 >= u2 || v1 >= v2)
                throw new IOException("IGES extrusion conversion found a face without finite parameter bounds.");
            double du = (u2 - u1) * 0.05, dv = (v2 - v1) * 0.05;
            using var trimmed = new Geom_RectangularTrimmedSurface(surface, u1 - du, u2 + du, v1 - dv, v2 + dv);
            using var bspline = GeomConvert.SurfaceToBSplineSurface(trimmed);
            // the pcurves are reused unchanged: prove the conversion kept the parameterization
            double scale = 1.0;
            for (int i = 0; i <= 2; i++)
                for (int j = 0; j <= 2; j++)
                {
                    double u = u1 + (u2 - u1) * i / 2, v = v1 + (v2 - v1) * j / 2;
                    using var a = surface.Value(u, v);
                    using var b = bspline.Value(u, v);
                    scale = Math.Max(scale, Math.Abs(a.X()) + Math.Abs(a.Y()) + Math.Abs(a.Z()));
                    if (a.Distance(b) > 1e-9 * scale + 1e-12)
                        throw new IOException("IGES extrusion conversion changed the surface parameterization.");
                }
            var curves = new List<(TopoDS_Edge Edge, Geom2d_Curve First, Geom2d_Curve? Second, double Start, double End)>();
            try
            {
                using var edges = new TopTools_IndexedMapOfShape();
                TopExp.MapShapes(face, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
                for (int e = 1; e <= edges.Extent(); e++)
                {
                    using var edgeKey = edges.FindKey(e);
                    var edge = TKBRep.TopoDS_Edge(edgeKey);
                    double first = 0, last = 0;
                    Geom2d_Curve? second = null;
                    var pcurve = BRep_Tool.CurveOnSurface(edge, face, ref first, ref last);
                    if (pcurve.IsNull())
                    {
                        pcurve?.Dispose(); edge.Dispose();
                        throw new IOException("IGES extrusion conversion found an edge without a pcurve.");
                    }
                    if (BRep_Tool.IsClosed(edge, face))
                    {
                        using var reversedShape = edge.Reversed();
                        using var reversed = TKBRep.TopoDS_Edge(reversedShape);
                        double f2 = 0, l2 = 0;
                        second = BRep_Tool.CurveOnSurface(reversed, face, ref f2, ref l2);
                        if (edge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED) (pcurve, second) = (second, pcurve);
                    }
                    curves.Add((edge, pcurve, second, first, last));
                }
                builder.UpdateFace(face, bspline, location, BRep_Tool.Tolerance(face));
                foreach (var (edge, pcurve, second, first, last) in curves)
                {
                    double tolerance = BRep_Tool.Tolerance(edge);
                    if (second is null) builder.UpdateEdge(edge, pcurve, face, tolerance);
                    else builder.UpdateEdge(edge, pcurve, second, face, tolerance);
                    builder.Range(edge, face, first, last);
                    builder.UpdateEdge(edge, (Geom2d_Curve?)null, surface, location, tolerance);
                }
            }
            finally
            {
                foreach (var (edge, pcurve, second, _, _) in curves) { edge.Dispose(); pcurve.Dispose(); second?.Dispose(); }
            }
        }
    }

    private (bool Line, bool Other) ExtrusionSurfaceKinds()
    {
        bool line = false, other = false;
        foreach (var shape in DefinitionShapes())
            using (shape)
            {
                using var explorer = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE);
                for (; explorer.More(); explorer.Next())
                {
                    using var current = explorer.Current();
                    using var face = TKBRep.TopoDS_Face(current);
                    using var adaptor = new BRepAdaptor_Surface(face, true);
                    if (adaptor.GetType_() != GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion) continue;
                    using var basis = adaptor.BasisCurve();
                    if (basis.GetType_() == GeomAbs_CurveType.GeomAbs_Line) line = true; else other = true;
                }
            }
        return (line, other);
    }

    /// <summary>Transfers product roots before isolated styled targets so their cached binders keep product geometry.</summary>
    private static void PreTransferStepStyleTargets(STEPControl_Reader reader)
    {
        using var session = reader.WS();
        if (session.IsNull()) return;
        using var model = session.Model();
        if (model.IsNull()) return;
        reader.TransferRoots();
        for (int index = 1; index <= model.NbEntities(); index++)
        {
            using var entity = model.Value(index);
            var style = OcctHandles.DownCast<StepVisual_StyledItem>(entity);
            if (style.IsNull()) continue;
            using var target = style.ItemAP242();
            if (target.IsNull()) continue;
            using var value = target.Value();
            reader.TransferEntity(value);
        }
        // TransferEntity appends recovery-only targets; keep their binders but let STEPCAF rebuild the list.
        reader.ClearShapes();
    }

    private sealed record RecoveredStyle(StepVisual_StyledItem Style, TopoDS_Shape Shape);

    /// <summary>Applies styled-item colors and invisibility that STEPCAF did not bind to labels.</summary>
    private static void RecoverStepPresentationStyles(STEPControl_Reader reader, TDocStd_Document document)
    {
        using var session = reader.WS();
        if (session.IsNull()) return;
        using var model = session.Model();
        if (model.IsNull()) return;
        using var transferReader = session.TransferReader();
        if (transferReader.IsNull()) return;
        using var transfer = transferReader.TransientProcess();
        if (transfer.IsNull()) return;
        using var hgraph = session.HGraph();
        using var graph = hgraph.Graph();
        using var actorBase = transferReader.Actor();
        using var actorTransient = actorBase.Share();
        var actor = OcctHandles.DownCast<STEPControl_ActorRead>(actorTransient);
        using var main = document.Main();
        using var shapeTool = XCAFDoc_DocumentTool.ShapeTool(main);
        using var colorTool = XCAFDoc_DocumentTool.ColorTool(main);
        var recovered = new List<RecoveredStyle>();
        try
        {
            for (int index = 1; index <= model.NbEntities(); index++)
            {
                using var entity = model.Value(index);
                var style = OcctHandles.DownCast<StepVisual_StyledItem>(entity);
                using var item = style.IsNull() ? null : style.ItemAP242();
                if (style.IsNull() || item is null || item.IsNull()) { style?.Dispose(); continue; }
                using var target = item.Value();
                int mapIndex = transfer.MapIndex(target);
                if (mapIndex <= 0) { style?.Dispose(); continue; }
                using var binder = transfer.MapItem(mapIndex);
                var shape = TransferBRep.ShapeResult(binder);
                if (shape.IsNull()) { shape?.Dispose(); style?.Dispose(); continue; }
                var representation = OcctHandles.DownCast<StepShape_ShapeRepresentation>(target);
                if (representation.IsNull())
                {
                    using var parents = graph.Sharings(target);
                    for (parents.Start(); parents.More(); parents.Next())
                    {
                        using var parent = parents.Value();
                        representation?.Dispose();
                        representation = OcctHandles.DownCast<StepShape_ShapeRepresentation>(parent);
                        if (!representation.IsNull()) break;
                    }
                }
                using (representation)
                    if (!representation.IsNull() && !actor.IsNull())
                    {
                        using var representationTransient = representation.Share();
                        using var relationships = graph.Sharings(representationTransient);
                        for (relationships.Start(); relationships.More(); relationships.Next())
                        {
                            using var candidate = relationships.Value();
                            var relationship = OcctHandles.DownCast<StepRepr_RepresentationRelationshipWithTransformation>(candidate);
                            if (relationship.IsNull()) continue;
                            using var transformation = new gp_Trsf();
                            using var general = relationship.Share();
                            if (!actor.ComputeSRRWT(general, transfer, transformation)) break;
                            using var second = relationship.Rep2();
                            using var plain = representation.Share();
                            if (second.IsSameHandle(plain)) transformation.Invert();
                            using var moved = new TopLoc_Location(transformation);
                            shape.Move(moved, false);
                            break;
                        }
                    }
                recovered.Add(new(style, shape));
            }
            // Stable sort by topology kind as the original std::stable_sort.
            var ordered = recovered.OrderBy(r => (int)r.Shape.ShapeType()).ToArray();
            using var styles = new STEPConstruct_Styles(session);
            var invisible = new TColStd_HSequenceOfTransient();
            styles.LoadInvisStyles(ref invisible);
            List<(TDF_Label Part, TopoDS_Shape Shape)>? targets = null;
            try
            {
                foreach (var item in ordered)
                {
                    var label = new TDF_Label();
                    try
                    {
                        bool found = shapeTool.SearchUsingMap(item.Shape, label, true, true);
                        if (!found)
                        {
                            using var mainLabel = shapeTool.FindMainShapeUsingMap(item.Shape);
                            if (!mainLabel.IsNull()) found = shapeTool.AddSubShape(mainLabel, item.Shape, label) || !label.IsNull();
                        }
                        if (!found)
                        {
                            targets ??= CollectStyleTargets(shapeTool);
                            using var tshape = item.Shape.TShape();
                            var sameTShape = targets.Where(t => { using var other = t.Shape.TShape(); return other.IsSameHandle(tshape); }).ToArray();
                            var exact = sameTShape.Where(t => t.Shape.IsSame(item.Shape)).ToArray();
                            (TDF_Label Part, TopoDS_Shape Shape)? unique = exact.Length == 1 ? exact[0]
                                : exact.Length == 0 && sameTShape.Length == 1 ? sameTShape[0] : null;
                            if (unique is { } chosen)
                            {
                                using var partShape = XCAFDoc_ShapeTool.GetShape(chosen.Part);
                                if (chosen.Shape.IsSame(partShape)) { label?.Dispose(); label = new TDF_Label(chosen.Part); }
                                else shapeTool.AddSubShape(chosen.Part, chosen.Shape, label);
                                found = !label.IsNull();
                            }
                        }
                        if (!found) continue;
                        StepVisual_Colour surface = null;
                        StepVisual_Colour boundary = null;
                        StepVisual_Colour curve = null;
                        using var rendering = new STEPConstruct_RenderingProperties();
                        bool component = false;
                        bool hasColor = styles.GetColors(item.Style, ref surface, ref boundary, ref curve, rendering, ref component);
                        bool visible = true;
                        using var styleTransient = item.Style.Share();
                        for (int i = 1; i <= invisible.Length(); i++)
                        {
                            using var value = invisible.Value(i);
                            if (value.IsSameHandle(styleTransient)) { visible = false; break; }
                        }
                        if (!hasColor && visible) continue;
                        using var decoded = new Quantity_Color();
                        if (!surface.IsNull() && STEPConstruct_Styles.DecodeColor(surface, decoded))
                        { using var rgba = new Quantity_ColorRGBA(decoded); colorTool.SetColor(label, rgba, XCAFDoc_ColorType.XCAFDoc_ColorSurf); }
                        if (rendering.IsDefined()) { using var rgba = rendering.GetRGBAColor(); colorTool.SetColor(label, rgba, XCAFDoc_ColorType.XCAFDoc_ColorSurf); }
                        if (!boundary.IsNull() && STEPConstruct_Styles.DecodeColor(boundary, decoded))
                            colorTool.SetColor(label, decoded, XCAFDoc_ColorType.XCAFDoc_ColorCurv);
                        if (!curve.IsNull() && STEPConstruct_Styles.DecodeColor(curve, decoded))
                            colorTool.SetColor(label, decoded, XCAFDoc_ColorType.XCAFDoc_ColorCurv);
                        if (!visible) colorTool.SetVisibility(label, false);
                    }
                    finally { label?.Dispose(); }
                }
            }
            finally
            {
                if (targets is not null) foreach (var (part, shape) in targets) { part?.Dispose(); shape?.Dispose(); }
            }
        }
        finally
        {
            foreach (var item in recovered) { item.Style.Dispose(); item.Shape.Dispose(); }
        }
    }

    private static List<(TDF_Label Part, TopoDS_Shape Shape)> CollectStyleTargets(XCAFDoc_ShapeTool shapeTool)
    {
        var result = new List<(TDF_Label, TopoDS_Shape)>();
        using var definitions = new TDF_LabelSequence();
        shapeTool.GetShapes(definitions);
        for (int index = 1; index <= definitions.Length(); index++)
        {
            var part = definitions.Value(index);
            if (XCAFDoc_ShapeTool.IsAssembly(part) || XCAFDoc_ShapeTool.IsReference(part)) { part?.Dispose(); continue; }
            using var partShape = XCAFDoc_ShapeTool.GetShape(part);
            if (partShape.IsNull()) { part?.Dispose(); continue; }
            using var map = new TopTools_IndexedMapOfShape();
            TopExp.MapShapes(partShape, map);
            for (int i = 1; i <= map.Extent(); i++) result.Add((new TDF_Label(part), map.FindKey(i)));
            part?.Dispose();
        }
        return result;
    }
}
