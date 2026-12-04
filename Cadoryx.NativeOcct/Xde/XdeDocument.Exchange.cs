using OCCT;
using Cadoryx.NativeOcct.Exchange;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Xde;

/// <summary>XDE document factories, OCAF persistence and STEP/IGES exchange on the private application.</summary>
public sealed partial class XdeDocument
{
    /// <summary>Creates an empty BinXCAF document with every XDE tool attribute initialized.</summary>
    public static XdeDocument Create()
    {
        OcctRuntime.Initialize();
        var application = CreateApplication();
        var document = new Handle_TDocStd_Document();
        try
        {
            using (var format = new TCollection_ExtendedString("BinXCAF", true)) application.NewDocument(format, document);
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
        var document = new Handle_TDocStd_Document();
        try
        {
            PCDM_ReaderStatus status;
            using (var native = new TCollection_ExtendedString(path, true)) status = application.Open(native, document);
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

    public static XdeDocument ReadExchange(string filePath, XdeExchangeFormat? format = null, XdeStepReadOptions? step = null) =>
        ResolveExchangeFormat(filePath, format) switch
        {
            XdeExchangeFormat.Step => ReadStep(filePath, step ?? new XdeStepReadOptions()),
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
            // ChangeReader returns an STEPControl_Reader value sharing the same Handle_XSControl_WorkSession
            // handle; reading, the offset scope and style pre-transfer act on that shared session.
            using var inner = reader.ChangeReader();
            if (StepReadCompatibility.ReadFile(inner, path) != IFSelect_ReturnStatus.IFSelect_RetDone)
                throw new InvalidOperationException("OCCT could not read STEP into the XDE document.");
            if (!options.FixNonAdjacentIntersections)
            {
                // The step takes the edges of a wire pair by pair; a board's outline of some thousand edges kept the
                // transfer of a 14 MB file at 37 s, and it takes 11 s without (2026-12-04).
                using var healing = DESTEP_Parameters.GetDefaultShapeFixParameters();
                healing.SetField_FixNonAdjacentIntersectingEdgesMode(DE_ShapeFixParameters_FixMode.NotFix);
                inner.SetShapeFixParameters(healing);
            }
            var styled = options.ReadColors ? StyledTargets(inner) : [];
            try
            {
                using (new ExactStepOffsetReadScope(inner))
                {
                    if (options.ReadColors) PreTransferStepStyleTargets(inner, styled);
                    if (!reader.Transfer(result.document))
                        throw new InvalidOperationException("OCCT could not transfer STEP into the XDE document.");
                }
                ExactStepOffsets.CompleteImportedPlanarOffsetPcurves(result.document);
                if (options.ReadColors) RecoverStepPresentationStyles(inner, result.document, styled);
            }
            finally { foreach (var (style, target) in styled) { target.Dispose(); style.Dispose(); } }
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
        parameters.SetField_WriteSchema((DESTEP_Parameters_WriteMode_StepSchema)(int)options.Schema);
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
    /// Exact STEP XDE write scope: the complete document is relocated into a private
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
        Handle_TDocStd_Document? relocated = null, isolated = null;
        try
        {
            relocated = XdeTreeCopy.RelocateFullTree(document, privateApplication);
            string file = Path.Combine(directory, "exact.xbf");
            using (var native = new TCollection_ExtendedString(file, true))
                if (privateApplication.SaveAs(relocated, native) != PCDM_StoreStatus.PCDM_SS_OK)
                    throw new IOException("Exact XDE private document could not be stored.");
            privateApplication.Close(relocated);
            relocated.Dispose(); relocated = null;
            isolated = new Handle_TDocStd_Document();
            using (var native = new TCollection_ExtendedString(file, true))
                if (privateApplication.Open(native, isolated) != PCDM_ReaderStatus.PCDM_RS_OK || isolated.IsNull())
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
        using var labels = new NCollection_Sequence_TDF_Label();
        tool.GetShapes(labels);
        for (int index = 1; index <= labels.Length(); index++)
        {
            using var label = labels.Value(index);
            if (!Handle_XCAFDoc_ShapeTool.IsSimpleShape(label) || Handle_XCAFDoc_ShapeTool.IsReference(label)) continue;
            using var original = Handle_XCAFDoc_ShapeTool.GetShape(label);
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
            using var beforeFaces = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            using var afterFaces = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            using var resultShapes = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            using var used = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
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
            using var subshapes = new NCollection_Sequence_TDF_Label();
            Handle_XCAFDoc_ShapeTool.GetSubShapes(label, subshapes);
            var mapped = new List<(TDF_Label Label, TopoDS_Shape Shape)>();
            try
            {
                for (int sub = 1; sub <= subshapes.Length(); sub++)
                {
                    var subLabel = subshapes.Value(sub);
                    using var before = Handle_XCAFDoc_ShapeTool.GetShape(subLabel);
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

    private static Handle_TDocStd_Application CreateApplication()
    {
        var application = Handle_TDocStd_Application.Create();
        try
        {
            // DefineFormat keeps the first driver for a format: install before any default registration.
            // The retired SDK installed native NamedData/NoteComment-safe driver subclasses here; those
            // overrides use the pending persistence-driver callback contract (D162, XDE-PERSIST-VIRTUAL).
            using (var bin = Handle_BinXCAFDrivers_DocumentRetrievalDriver.Create())
            using (var binWrite = Handle_BinXCAFDrivers_DocumentStorageDriver.Create())
            using (var reader = bin.Share())
            using (var writer = binWrite.Share())
                DefineFormat(application, "BinXCAF", "Binary XCAF Document", "xbf", reader.AsPCDM_RetrievalDriver(), writer.AsPCDM_StorageDriver());
            using (var copyright = new TCollection_ExtendedString("Cadoryx; OCCT attribute persistence", true))
            using (var xml = Handle_XmlXCAFDrivers_DocumentRetrievalDriver.Create())
            using (var xmlWrite = Handle_XmlXCAFDrivers_DocumentStorageDriver.Create(copyright))
            using (var reader = xml.Share())
            using (var writer = xmlWrite.Share())
                DefineFormat(application, "XmlXCAF", "XML XCAF Document", "xml", reader.AsPCDM_RetrievalDriver(), writer.AsPCDM_StorageDriver());
            return application;
        }
        catch { application?.Dispose(); throw; }
    }

    private static void DefineFormat(Handle_TDocStd_Application application, string format, string description, string extension,
        Handle_PCDM_RetrievalDriver reader, Handle_PCDM_StorageDriver writer)
    {
        using var f = new TCollection_AsciiString(format);
        using var d = new TCollection_AsciiString(description);
        using var e = new TCollection_AsciiString(extension);
        application.DefineFormat(f, d, e, reader, writer);
    }

    private static void InitializeTools(Handle_TDocStd_Document document)
    {
        using var main = document.Main();
        using (Handle_XCAFDoc_DocumentTool.ShapeTool(main)) { }
        using (Handle_XCAFDoc_DocumentTool.ColorTool(main)) { }
        using (Handle_XCAFDoc_DocumentTool.LayerTool(main)) { }
        using (Handle_XCAFDoc_DocumentTool.DimTolTool(main)) { }
        using (Handle_XCAFDoc_DocumentTool.MaterialTool(main)) { }
        using (Handle_XCAFDoc_DocumentTool.VisMaterialTool(main)) { }
        using (Handle_XCAFDoc_DocumentTool.ViewTool(main)) { }
        using (Handle_XCAFDoc_DocumentTool.ClippingPlaneTool(main)) { }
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
        using var labels = new NCollection_Sequence_TDF_Label();
        tool.GetShapes(labels);
        for (int index = 1; index <= labels.Length(); index++)
        {
            using var label = labels.Value(index);
            if (Handle_XCAFDoc_ShapeTool.IsAssembly(label) || Handle_XCAFDoc_ShapeTool.IsReference(label)) continue;
            var shape = Handle_XCAFDoc_ShapeTool.GetShape(label);
            if (shape.IsNull()) { shape?.Dispose(); continue; }
            yield return shape;
        }
    }

    private bool HasExactOffsets()
    {
        foreach (var shape in DefinitionShapes())
            using (shape)
            {
                using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
                for (int i = 1; i <= edges.Extent(); i++)
                {
                    using var member = edges.FindKey(i);
                    using var edge = TopoDSFunctions.Edge(member);
                    double first = 0, last = 0;
                    using var curve = BRep_Tool.Curve(edge, ref first, ref last);
                    if (!curve.IsNull() && ExactStepOffsets.HasOffset(curve)) return true;
                }
            }
        return false;
    }

    private static bool IsLineExtrusion(TopoDS_Face face)
    {
        using var adaptor = Handle_BRepAdaptor_Surface.Create(face, true);
        if (adaptor.GetType() != GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion) return false;
        using var basis = adaptor.BasisCurve();
        return basis.GetType() == GeomAbs_CurveType.GeomAbs_Line;
    }

    private static bool HasLineExtrusionFace(TopoDS_Shape shape)
    {
        using var explorer = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE);
        for (; explorer.More(); explorer.Next())
        {
            using var current = explorer.Current();
            using var face = TopoDSFunctions.Face(current);
            if (IsLineExtrusion(face)) return true;
        }
        return false;
    }

    /// <summary>Replaces every line-basis extrusion surface of <paramref name="shape"/> (a private copy) by its
    /// parameter-preserving B-spline and re-keys the edge pcurves to the new surface.</summary>
    private static void ConvertLineExtrusionFaces(TopoDS_Shape shape)
    {
        using var faces = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_FACE, faces);
        using var builder = new BRep_Builder();
        for (int index = 1; index <= faces.Extent(); index++)
        {
            using var key = faces.FindKey(index);
            using var face = TopoDSFunctions.Face(key);
            if (!IsLineExtrusion(face)) continue;
            using var location = new TopLoc_Location();
            using var surface = BRep_Tool.Surface(face, location);
            double u1 = 0, u2 = 0, v1 = 0, v2 = 0;
            BRepTools.UVBounds(face, ref u1, ref u2, ref v1, ref v2);
            if (!(double.IsFinite(u1) && double.IsFinite(u2) && double.IsFinite(v1) && double.IsFinite(v2)) || u1 >= u2 || v1 >= v2)
                throw new IOException("IGES extrusion conversion found a face without finite parameter bounds.");
            double du = (u2 - u1) * 0.05, dv = (v2 - v1) * 0.05;
            using var trimmed = Handle_Geom_RectangularTrimmedSurface.Create(surface, u1 - du, u2 + du, v1 - dv, v2 + dv);
            using var bspline = GeomConvert.SurfaceToBSplineSurface(trimmed.AsGeom_Surface());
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
            var curves = new List<(TopoDS_Edge Edge, Handle_Geom2d_Curve First, Handle_Geom2d_Curve? Second, double Start, double End)>();
            try
            {
                using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                TopExp.MapShapes(face, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
                for (int e = 1; e <= edges.Extent(); e++)
                {
                    using var edgeKey = edges.FindKey(e);
                    var edge = TopoDSFunctions.Edge(edgeKey);
                    double first = 0, last = 0;
                    Handle_Geom2d_Curve? second = null;
                    var pcurve = BRep_Tool.CurveOnSurface(edge, face, ref first, ref last);
                    if (pcurve.IsNull())
                    {
                        pcurve?.Dispose(); edge.Dispose();
                        throw new IOException("IGES extrusion conversion found an edge without a pcurve.");
                    }
                    if (BRep_Tool.IsClosed(edge, face))
                    {
                        using var reversedShape = edge.Reversed();
                        using var reversed = TopoDSFunctions.Edge(reversedShape);
                        double f2 = 0, l2 = 0;
                        second = BRep_Tool.CurveOnSurface(reversed, face, ref f2, ref l2);
                        if (edge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED) (pcurve, second) = (second, pcurve);
                    }
                    curves.Add((edge, pcurve, second, first, last));
                }
                builder.UpdateFace(face, bspline.AsGeom_Surface(), location, BRep_Tool.Tolerance(face));
                foreach (var (edge, pcurve, second, first, last) in curves)
                {
                    double tolerance = BRep_Tool.Tolerance(edge);
                    if (second is null || second.IsNull()) builder.UpdateEdge(edge, pcurve, face, tolerance);
                    else builder.UpdateEdge(edge, pcurve, second, face, tolerance);
                    builder.Range(edge, face, first, last);
                    using (var detached = new Handle_Geom2d_Curve()) builder.UpdateEdge(edge, detached, surface, location, tolerance);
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
                    using var face = TopoDSFunctions.Face(current);
                    using var adaptor = Handle_BRepAdaptor_Surface.Create(face, true);
                    if (adaptor.GetType() != GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion) continue;
                    using var basis = adaptor.BasisCurve();
                    if (basis.GetType() == GeomAbs_CurveType.GeomAbs_Line) line = true; else other = true;
                }
            }
        return (line, other);
    }

    /// <summary>
    /// The styled items of the read file with what each one styles, in the file's order. The file is gone through once for the
    /// transfer of the styled targets and for the recovery of the styles (2026-12-04: twice, it was 280 000 entities each time).
    /// The caller disposes both handles of every pair.
    /// </summary>
    private static List<(Handle_StepVisual_StyledItem Style, Handle_Standard_Transient Target)> StyledTargets(STEPControl_Reader reader)
    {
        var result = new List<(Handle_StepVisual_StyledItem, Handle_Standard_Transient)>();
        using var session = reader.WS();
        if (session.IsNull()) return result;
        using var model = session.Model();
        if (model.IsNull()) return result;
        try
        {
            for (int index = 1; index <= model.NbEntities(); index++)
            {
                using var entity = model.Value(index);
                var style = Handle_StepVisual_StyledItem.DownCast(entity);
                if (style.IsNull()) { style.Dispose(); continue; }
                using var item = style.ItemAP242();
                if (item.IsNull()) { style.Dispose(); continue; }
                result.Add((style, item.Value()));
            }
            return result;
        }
        catch { foreach (var (style, target) in result) { target.Dispose(); style.Dispose(); } throw; }
    }

    /// <summary>Transfers product roots before isolated styled targets so their cached binders keep product geometry.</summary>
    private static void PreTransferStepStyleTargets(STEPControl_Reader reader,
        List<(Handle_StepVisual_StyledItem Style, Handle_Standard_Transient Target)> styled)
    {
        using var session = reader.WS();
        if (session.IsNull()) return;
        using var model = session.Model();
        if (model.IsNull()) return;
        reader.TransferRoots();
        foreach (var (_, target) in styled) reader.TransferEntity(target);
        // TransferEntity appends recovery-only targets; keep their binders but let STEPCAF rebuild the list.
        reader.ClearShapes();
    }

    // The style belongs to the list of styled targets; the shape is this record's own.
    private sealed record RecoveredStyle(Handle_StepVisual_StyledItem Style, TopoDS_Shape Shape);

    /// <summary>Applies styled-item colors and invisibility that STEPCAF did not bind to labels.</summary>
    private static void RecoverStepPresentationStyles(STEPControl_Reader reader, Handle_TDocStd_Document document,
        List<(Handle_StepVisual_StyledItem Style, Handle_Standard_Transient Target)> styled)
    {
        using var session = reader.WS();
        if (session.IsNull()) return;
        using var transferReader = session.TransferReader();
        if (transferReader.IsNull()) return;
        using var transfer = transferReader.TransientProcess();
        if (transfer.IsNull()) return;
        using var hgraph = session.HGraph();
        using var graph = hgraph.Graph();
        using var actorBase = transferReader.Actor();
        using var actorTransient = actorBase.Share();
        var actor = Handle_STEPControl_ActorRead.DownCast(actorTransient);
        using var main = document.Main();
        using var shapeTool = Handle_XCAFDoc_DocumentTool.ShapeTool(main);
        using var colorTool = Handle_XCAFDoc_DocumentTool.ColorTool(main);
        var recovered = new List<RecoveredStyle>();
        try
        {
            foreach (var (style, target) in styled)
            {
                int mapIndex = transfer.MapIndex(target);
                if (mapIndex <= 0) continue;
                using var binder = transfer.MapItem(mapIndex);
                var shape = TransferBRep.ShapeResult(binder);
                if (shape.IsNull()) { shape?.Dispose(); continue; }
                var representation = Handle_StepShape_ShapeRepresentation.DownCast(target);
                if (representation.IsNull())
                {
                    using var parents = graph.Sharings(target);
                    for (parents.Start(); parents.More(); parents.Next())
                    {
                        using var parent = parents.Value();
                        representation?.Dispose();
                        representation = Handle_StepShape_ShapeRepresentation.DownCast(parent);
                        if (!representation.IsNull()) break;
                    }
                }
                using (representation)
                    if (!representation.IsNull() && !actor.IsNull())
                    {
                        using var representationTransient = representation.Share();
                        using var relationships = graph.Sharings(representationTransient.AsStandard_Transient());
                        for (relationships.Start(); relationships.More(); relationships.Next())
                        {
                            using var candidate = relationships.Value();
                            var relationship = Handle_StepRepr_RepresentationRelationshipWithTransformation.DownCast(candidate);
                            if (relationship.IsNull()) continue;
                            using var transformation = new gp_Trsf();
                            using var general = relationship.Share();
                            if (!actor.ComputeSRRWT(general.AsStepRepr_RepresentationRelationship(), transfer, transformation)) break;
                            using var second = relationship.Rep2();
                            using var plain = representation.Share();
                            if (second.IsSameHandle(plain.AsStepRepr_Representation())) transformation.Invert();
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
            var invisible = Handle_NCollection_HSequence_opencascade__handle_Standard_Transient.Create();
            styles.LoadInvisStyles(invisible);
            StyleTargets? targets = null;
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
                            targets ??= new StyleTargets(shapeTool);
                            var sameTShape = targets.Find(item.Shape);
                            var exact = sameTShape.Where(t => t.Shape.IsSame(item.Shape)).ToArray();
                            (TDF_Label Part, TopoDS_Shape Shape)? unique = exact.Length == 1 ? exact[0]
                                : exact.Length == 0 && sameTShape.Count == 1 ? sameTShape[0] : null;
                            if (unique is { } chosen)
                            {
                                using var partShape = Handle_XCAFDoc_ShapeTool.GetShape(chosen.Part);
                                if (chosen.Shape.IsSame(partShape)) { label?.Dispose(); label = new TDF_Label(chosen.Part); }
                                else shapeTool.AddSubShape(chosen.Part, chosen.Shape, label);
                                found = !label.IsNull();
                            }
                        }
                        if (!found) continue;
                        var surface = new Handle_StepVisual_Colour();
                        var boundary = new Handle_StepVisual_Colour();
                        var curve = new Handle_StepVisual_Colour();
                        using var rendering = new STEPConstruct_RenderingProperties();
                        bool component = false;
                        bool hasColor = styles.GetColors(item.Style, surface, boundary, curve, rendering, ref component);
                        bool visible = true;
                        using var styleTransient = item.Style.Share();
                        for (int i = 1; i <= invisible.Length(); i++)
                        {
                            using var value = invisible.Value(i);
                            if (value.IsSameHandle(styleTransient.AsStandard_Transient())) { visible = false; break; }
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
            finally { targets?.Dispose(); }
        }
        finally
        {
            foreach (var item in recovered) item.Shape.Dispose();
        }
    }

    /// <summary>
    /// The placed sub-shapes of the document's parts by what they are made of, whatever their place; asked for the styled shapes
    /// the shape tool does not find (<see cref="PlacedSubShapes"/>, 2026-12-04).
    /// </summary>
    private sealed class StyleTargets : IDisposable
    {
        private readonly List<(TDF_Label Part, PlacedSubShapes Members)> parts = [];

        public StyleTargets(Handle_XCAFDoc_ShapeTool shapeTool)
        {
            using var definitions = new NCollection_Sequence_TDF_Label();
            shapeTool.GetShapes(definitions);
            for (int index = 1; index <= definitions.Length(); index++)
            {
                var part = definitions.Value(index);
                if (Handle_XCAFDoc_ShapeTool.IsAssembly(part) || Handle_XCAFDoc_ShapeTool.IsReference(part)) { part?.Dispose(); continue; }
                using var shape = Handle_XCAFDoc_ShapeTool.GetShape(part);
                if (shape.IsNull()) { part?.Dispose(); continue; }
                parts.Add((part, new PlacedSubShapes(shape)));
            }
        }

        /// <summary>The placed sub-shapes made of what the shape is made of, part after part in the order a part holds them.</summary>
        public List<(TDF_Label Part, TopoDS_Shape Shape)> Find(TopoDS_Shape shape)
        {
            var result = new List<(TDF_Label, TopoDS_Shape)>();
            foreach (var (part, members) in parts) foreach (var member in members.Find(shape)) result.Add((part, member));
            return result;
        }

        public void Dispose()
        {
            foreach (var (part, members) in parts) { members.Dispose(); part?.Dispose(); }
        }
    }
}
