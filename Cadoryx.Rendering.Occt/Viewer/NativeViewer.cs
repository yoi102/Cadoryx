using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// UI-thread-owned OCCT viewer composed from OCCT.Wrapper (p63) V3d/AIS types. It owns the
/// display connection, OpenGL driver, V3d viewer/view, AIS context and every presentation,
/// clip plane, dimension and manipulator it creates. No native object is shared with workers.
/// </summary>
public sealed partial class NativeViewer : IDisposable
{
    // Graphic3d_ZLayerId values from Graphic3d_ZLayerId.hxx (anonymous enum, not a SWIG type).
    internal const int ZLayerDefault = 0;
    internal const int ZLayerTopmost = -3;
    internal const int ZLayerTopOsd = -4;
    /// <summary>Multisampling every view is made with; OCCT lowers it to what the driver supports.</summary>
    public const int DefaultMsaaSamples = 4;
    public const int ShadowMapResolution = 2048;

    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private readonly Handle_Aspect_DisplayConnection display;
    private readonly Handle_OpenGl_GraphicDriver driver;
    private readonly Handle_V3d_Viewer v3d;
    private readonly Handle_AIS_InteractiveContext context;
    private readonly Handle_V3d_View view;
    private readonly Handle_WNT_Window window;
    private readonly List<ViewerPresentation> presentations = [];
    private readonly List<ViewerClipPlane> clipPlanes = [];
    private readonly List<ViewerDimension> dimensions = [];
    private readonly List<ViewerManipulator> manipulators = [];
    private readonly List<ViewerSource> sources = [];
    private Handle_SelectMgr_Filter? activeFilter;
    private bool disposed;

    private NativeViewer(nint windowHandle)
    {
        OcctRuntime.Initialize();
        display = Handle_Aspect_DisplayConnection.Create();
        try
        {
            driver = Handle_OpenGl_GraphicDriver.Create(display);
            // The faces of a shape are meshed for display on all processors (2026-12-04, "打开文件非常的慢"): a shape shown for the first
            // time is meshed inside AIS, and OCCT did that on the one calling thread. A 59 MB document of seven bodies held the
            // window for 55 s that way. The switch is OCCT's own default for every mesher that does not say otherwise.
            if (!Handle_BRepMesh_IncrementalMesh.IsParallelDefault()) Handle_BRepMesh_IncrementalMesh.SetParallelDefault(true);
            v3d = Handle_V3d_Viewer.Create(driver.AsGraphic3d_GraphicDriver());
            v3d.SetDefaultLights();
            v3d.SetLightOn();
            // Smooth edges (2026-12-03, "是没开抗锯齿吗？那么不清晰"): every view was drawn without multisampling, so model
            // edges, lines, the grid and the view cube were jagged. It is set on the viewer's defaults before the view is
            // made, because a change through the view's ChangeRenderingParams() afterwards does not reach the view with
            // this wrapper (see ViewerRendering). OCCT lowers it to what the driver supports.
            using (var defaults = v3d.DefaultRenderingParams())
            {
                defaults.SetField_NbMsaaSamples(DefaultMsaaSamples);
                // Shadows (2026-12-04) are on in OCCT's parameters and are cast only by a light told to; the map is finer than
                // OCCT's 1024, since it is spread over the model, its ground and the work grid together.
                defaults.SetField_IsShadowEnabled(true);
                defaults.SetField_ShadowMapResolution(ShadowMapResolution);
                v3d.SetDefaultRenderingParams(defaults);
            }
            context = Handle_AIS_InteractiveContext.Create(v3d);
            view = v3d.CreateView();
            window = AttachNativeWindow(view, windowHandle);
            view.MustBeResized();
            Input = new ViewerInputController(this);
            Rendering = new ViewerRendering(this);
            Rendering.CaptureInitialLights();
        }
        catch
        {
            _ = ReleaseNative();
            throw;
        }
    }

    public static NativeViewer Create(nint windowHandle)
    {
        if (windowHandle == 0) throw new ArgumentException("A non-zero native window handle is required.", nameof(windowHandle));
        return new NativeViewer(windowHandle);
    }

    /// <summary>
    /// Wraps an existing HWND (p63 <c>Handle_WNT_Window.Create(nint)</c>, validated natively with IsWindow) and binds the
    /// view to it with the default OpenGL context. The window is attached as external: releasing the wrapper never
    /// destroys it, so the HWND stays owned by the WPF host.
    /// </summary>
    private static Handle_WNT_Window AttachNativeWindow(Handle_V3d_View target, nint windowHandle)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (windowHandle == 0) throw new ArgumentException("A non-zero native window handle is required.", nameof(windowHandle));
        var attached = Handle_WNT_Window.Create(windowHandle);
        try
        {
            using (var aspect = attached.AsAspect_Window()) target.SetWindow(aspect);
            return attached;
        }
        catch { attached.Dispose(); throw; }
    }

    public ViewerInputController Input { get; }
    public ViewerRendering Rendering { get; }
    internal Handle_AIS_InteractiveContext Context => context;
    internal Handle_V3d_View View => view;
    internal Handle_V3d_Viewer V3dViewer => v3d;
    internal Handle_OpenGl_GraphicDriver Driver => driver;
    internal bool IsDisposed => disposed;

    internal void EnsureThread()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("Viewer operations must run on the thread that created the viewer.");
    }

    internal void EnsurePresentation(ViewerPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        EnsureThread();
        if (!ReferenceEquals(presentation.Viewer, this)) throw new ArgumentException("Presentation belongs to another viewer.");
        ObjectDisposedException.ThrowIf(presentation.IsRemoved, presentation);
    }

    // ---- Presentations ------------------------------------------------------------------

    public ViewerPresentation Display(TopoDS_Shape shape)
    {
        EnsureThread();
        RequireShape(shape);
        var native = Handle_AIS_ColoredShape.Create(shape);
        return Register(native, null, false, null);
    }

    /// <summary>
    /// Meshes a shape for display, once and on all processors, with the deflection the viewer's presentations use (2026-12-04,
    /// "打开文件非常的慢"). Left to AIS, a shape shown for the first time was meshed inside the display call: the presentation
    /// meshed it, and where a face could not be meshed the selection meshed all of it once more with a mesher of its own that
    /// runs on one thread. A 59 MB document of seven bodies held the window for 55 s that way. The caller shows the shape with
    /// "tessellated" set, which stops AIS from meshing it again. Returns false when the shape was meshed already.
    /// <para>
    /// The faces are triangulated with OCCT's Delabella algorithm. With the standard one (Watson) two flat faces of 52 740
    /// triangles each kept two threads busy for 7.5 s while the other processors had nothing left to do; Delabella meshes that
    /// body in 1.3 s to the same number of triangles and the same area. On the two models it was tried on it left three faces
    /// of 22 000 and one of 5 000 without a mesh that the standard algorithm can mesh, once without saying so in its status;
    /// so the faces that have no mesh afterwards are given to the standard algorithm, alone (a second pass over the whole
    /// shape took as long as the first). Faces neither can mesh stay without, as they did.
    /// </para>
    /// </summary>
    public bool Tessellate(TopoDS_Shape shape)
    {
        EnsureThread();
        RequireShape(shape);
        // A drawer of its own with the context's settings: asking a drawer for a deflection writes the answer into it.
        using var defaults = context.DefaultDrawer();
        using var drawer = Handle_Prs3d_Drawer.Create();
        drawer.SetDeviationCoefficient(defaults.DeviationCoefficient());
        drawer.SetDeviationAngle(defaults.DeviationAngle());
        if (StdPrs_ToolTriangulatedShape.IsTessellated(shape, drawer)) return false;
        using var parameters = new IMeshTools_Parameters();
        parameters.SetField_Deflection(StdPrs_ToolTriangulatedShape.GetDeflection(shape, drawer));
        parameters.SetField_Angle(drawer.DeviationAngle());
        parameters.SetField_Relative(false);
        parameters.SetField_InParallel(true);
        parameters.SetField_MeshAlgo(IMeshTools_MeshAlgoType.IMeshTools_MeshAlgoType_Delabella);
        using (Handle_BRepMesh_IncrementalMesh.Create(shape, parameters)) { }
        using var bare = BareFaces(shape);
        if (bare is not null)
        {
            parameters.SetField_MeshAlgo(IMeshTools_MeshAlgoType.IMeshTools_MeshAlgoType_DEFAULT);
            using (Handle_BRepMesh_IncrementalMesh.Create(bare, parameters)) { }
            using var still = BareFaces(shape);
            RetriedFaceCount += bare.NbChildren();
            UnmeshedFaceCount += still?.NbChildren() ?? 0;
        }
        TessellationCount++;
        return true;
    }
    /// <summary>How many shapes this viewer meshed itself.</summary>
    public int TessellationCount { get; private set; }
    /// <summary>How many faces the first algorithm left without a mesh and the standard one was asked for.</summary>
    public int RetriedFaceCount { get; private set; }
    /// <summary>How many faces neither algorithm could mesh; they are not drawn.</summary>
    public int UnmeshedFaceCount { get; private set; }

    // The faces of the shape that have no mesh, as one compound; null when every face has one.
    private static TopoDS_Compound? BareFaces(TopoDS_Shape shape)
    {
        TopoDS_Compound? bare = null; BRep_Builder? builder = null;
        try
        {
            using var explorer = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE);
            for (; explorer.More(); explorer.Next())
            {
                using var member = explorer.Current(); using var face = TopoDSFunctions.Face(member); using var place = new TopLoc_Location();
                using var triangulation = BRep_Tool.Triangulation(face, place);
                if (!triangulation.IsNull()) continue;
                if (bare is null) { builder = new BRep_Builder(); bare = new TopoDS_Compound(); builder.MakeCompound(bare); }
                builder!.Add(bare, member);
            }
            return bare;
        }
        catch { bare?.Dispose(); throw; }
        finally { builder?.Dispose(); }
    }

    /// <param name="tessellated">The shape was meshed with <see cref="Tessellate"/>: the presentation and its selection do not mesh it again.</param>
    public ViewerPresentation DisplayInMode(TopoDS_Shape shape, ViewerDisplayMode mode, ViewerEdgeStyle? edges = null, bool tessellated = false)
    {
        EnsureThread();
        RequireShape(shape);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        edges?.Validate();
        var native = Handle_AIS_ColoredShape.Create(shape);
        try { native.SetDisplayMode((int)mode); }
        catch { native?.Dispose(); throw; }
        return Register(native, null, false, null, edges, tessellated);
    }

    // The shape's edges drawn over its shaded faces (2026-12-03, "加上边线"). Set before the first display, so the
    // presentation is computed once; subshape drawers (source face styles, picked faces) take it from this one.
    // Edges between faces that join smoothly beyond tangency are left out: the seam of a cylinder or a sphere is
    // not an edge the user sees, and was drawn as a line along every round body.
    private void DrawFaceEdges(Handle_AIS_ColoredShape native, ViewerEdgeStyle edges)
    {
        using var drawer = native.Attributes();
        using var color = edges.Color.ToNative();
        using var line = Handle_Prs3d_LineAspect.Create(color, Aspect_TypeOfLine.Aspect_TOL_SOLID, edges.Width);
        drawer.SetFaceBoundaryAspect(line);
        drawer.SetFaceBoundaryUpperContinuity(GeomAbs_Shape.GeomAbs_G1);
        drawer.SetFaceBoundaryDraw(true);
        // The outline of a round face (the sides of a cylinder) is no edge; the renderer draws it from the closed shell's back faces,
        // in the edges' colour and width. The fill aspect is this object's own copy of the one it would inherit (shared by every
        // object): before its first display the drawer has no link yet, so that is the context's default drawer.
        using var defaults = context.DefaultDrawer();
        using var inherited = drawer.HasOwnShadingAspect() || drawer.HasLink() ? drawer.ShadingAspect() : defaults.ShadingAspect();
        using var source = inherited.Aspect();
        using var fill = Handle_Graphic3d_AspectFillArea3d.Create(source);
        ViewerPresentation.DrawSilhouette(fill, edges);
        using var shading = Handle_Prs3d_ShadingAspect.Create(fill);
        drawer.SetShadingAspect(shading);
    }

    internal ViewerPresentation Register(Handle_AIS_ColoredShape native, ViewerSource? source, bool sourceInstance,
        global::OCCT.gp_Trsf? location, ViewerEdgeStyle? edges = null, bool tessellated = false)
    {
        ViewerPresentation? presentation = null;
        try
        {
            presentation = new ViewerPresentation(this, native, source, sourceInstance);
            // A shape meshed beforehand is not meshed by AIS: its selection would mesh it once more, on one thread (see Tessellate).
            if (tessellated) { using var own = native.Attributes(); own.SetAutoTriangulation(false); }
            presentations.Add(presentation);
            if (edges is not null)
            {
                DrawFaceEdges(native, edges);
                presentation.Edges = edges;
                presentation.KeepEdgeColor();
            }
            if (native is var interactive)
            {
                using var interactiveObject = interactive.AsAIS_InteractiveObject();
                context.Display(interactiveObject, false);
                if (location is not null)
                {
                    using var placed = new TopLoc_Location(location);
                    context.SetLocation(interactiveObject, placed);
                }
            }
            return presentation;
        }
        catch
        {
            if (presentation is not null)
            {
                presentations.Remove(presentation);
                try { using var interactiveObject = native.AsAIS_InteractiveObject(); context.Remove(interactiveObject, false); }
                catch { /* Preserve the original display failure. */ }
                presentation.MarkRemoved();
            }
            native?.Dispose();
            throw;
        }
    }

    internal void Remove(ViewerPresentation presentation)
    {
        if (presentation.IsRemoved || disposed) { presentation.MarkRemoved(); return; }
        EnsurePresentation(presentation);
        foreach (var manipulator in manipulators.Where(m => ReferenceEquals(m.Presentation, presentation)).ToArray())
            manipulator.DetachForRemoval();
        context.Remove(presentation.Interactive, false);
        Rendering.ForgetAppearance(presentation);
        presentations.Remove(presentation);
        presentation.MarkRemoved();
        presentation.Native.Dispose();
        if (presentation.Source is { IsRemoved: true } removedSource && !InstancesOf(removedSource).Any())
            removedSource.ReleaseResources();
    }

    internal ViewerPresentation? FindPresentation(Handle_AIS_InteractiveObject interactive)
    {
        if (interactive.IsNull()) return null;
        foreach (var presentation in presentations)
            if (interactive.IsSameHandle(presentation.Interactive)) return presentation;
        return null;
    }

    // ---- Shared sources -------------------------------------------------------------------

    public ViewerSource CreateSource(TopoDS_Shape shape)
    {
        EnsureThread();
        RequireShape(shape);
        var source = new ViewerSource(this, new TopoDS_Shape(shape), null);
        sources.Add(source);
        return source;
    }

    public ViewerSource CreateSource(global::Cadoryx.NativeOcct.Xde.XdeLabel label)
    {
        ArgumentNullException.ThrowIfNull(label);
        EnsureThread();
        var shape = label.Shape;
        IReadOnlyList<global::Cadoryx.NativeOcct.Xde.XdePresentationStyle>? styles = null;
        try
        {
            styles = label.GetPresentationStyles();
            var source = new ViewerSource(this, shape, styles);
            sources.Add(source);
            return source;
        }
        catch
        {
            if (styles is not null) foreach (var s in styles) s?.Dispose();
            shape?.Dispose();
            throw;
        }
    }

    /// <param name="tessellated">The source's shape was meshed with <see cref="Tessellate"/>.</param>
    public ViewerPresentation DisplayInMode(ViewerSource source, global::OCCT.gp_Trsf transform, ViewerDisplayMode mode,
        ViewerEdgeStyle? edges = null, bool tessellated = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        EnsureThread();
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (!ReferenceEquals(source.Viewer, this)) throw new ArgumentException("The source belongs to another viewer.", nameof(source));
        ObjectDisposedException.ThrowIf(source.IsRemoved, source);
        edges?.Validate();
        var native = Handle_AIS_ColoredShape.Create(source.Shape);
        try
        {
            source.ApplyStyles(native);
            native.SetDisplayMode((int)mode);
        }
        catch { native?.Dispose(); throw; }
        return Register(native, source, true, transform, edges, tessellated);
    }

    internal void RemoveSource(ViewerSource source)
    {
        if (source.IsRemoved) return;
        if (!disposed) EnsureThread();
        sources.Remove(source);
        source.MarkRemoved();
        if (!InstancesOf(source).Any()) source.ReleaseResources();
    }

    internal IEnumerable<ViewerPresentation> InstancesOf(ViewerSource source) =>
        presentations.Where(p => ReferenceEquals(p.Source, source));

    // ---- View operations -----------------------------------------------------------------

    public void FitAll()
    {
        EnsureThread();
        if (manipulators.Any(m => m.Skin == ViewerManipulatorSkin.Flat))
            throw new InvalidOperationException("OCCT 8.0.1 cannot safely fit a view while a flat-skin manipulator is attached; detach it or fit before attachment.");
        // A margin around the model (2026-12-01: with 0.01 the editors' previews put the body's edges on the border, hard to pick; 0.08 still left only about 4 %).
        view.FitAll(0.15, true);
    }

    public void Redraw() { EnsureThread(); view.Redraw(); }
    public void Resize() { EnsureThread(); view.MustBeResized(); }

    public void SetBackgroundColor(ViewerColor color)
    {
        EnsureThread(); color.Validate();
        view.SetBackgroundColor(Quantity_TypeOfColor.Quantity_TOC_RGB, color.Red, color.Green, color.Blue);
        view.Redraw();
    }

    public void SetBackgroundGradient(ViewerColor top, ViewerColor bottom)
    {
        EnsureThread();
        using var first = top.ToNative();
        using var second = bottom.ToNative();
        view.SetBgGradientColors(first, second, Aspect_GradientFillMethod.Aspect_GradientFillMethod_Vertical, true);
    }

    public void SetComputedHiddenLine(bool enabled) { EnsureThread(); view.SetComputedMode(enabled); view.Redraw(); }

    public void ShowTrihedron(ViewerTrihedronPosition position, ViewerColor color, double scale)
    {
        if (!Enum.IsDefined(position)) throw new ArgumentOutOfRangeException(nameof(position));
        if (!double.IsFinite(scale) || scale <= 0 || scale > 1) throw new ArgumentOutOfRangeException(nameof(scale));
        EnsureThread();
        using var native = color.ToNative();
        // Solid red, green and blue arrows (2026-12-03): the wire axes were one pixel wide and their letters hard to find.
        using (var x = new Quantity_Color(0.95, 0.33, 0.36, Quantity_TypeOfColor.Quantity_TOC_sRGB))
        using (var y = new Quantity_Color(0.20, 0.75, 0.45, Quantity_TypeOfColor.Quantity_TOC_sRGB))
        using (var z = new Quantity_Color(0.25, 0.52, 0.98, Quantity_TypeOfColor.Quantity_TOC_sRGB))
            view.ZBufferTriedronSetup(x, y, z, 0.8, 0.07, 16);
        view.TriedronDisplay((Aspect_TypeOfTriedronPosition)(int)position, native, scale, V3d_TypeOfVisualization.V3d_ZBUFFER);
        view.Redraw();
    }

    public void HideTrihedron() { EnsureThread(); view.TriedronErase(); view.Redraw(); }

    public void Zoom(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        EnsureThread(); view.SetZoom(factor, true);
    }

    /// <summary>Zooms by <paramref name="factor"/> keeping the scene point under the pixel (x, y) where it is, as CAD wheel zoom does.</summary>
    public void ZoomAt(int x, int y, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        EnsureThread();
        // V3d_View::ZoomAtPoint scales by 1 + |dx+dy| / 100 (inverted for a negative drag).
        var drag = (int)Math.Round((Math.Max(factor, 1 / factor) - 1) * 100) * (factor >= 1 ? 1 : -1);
        if (drag == 0) { view.SetZoom(factor, true); return; }
        view.StartZoomAtPoint(x, y);
        view.ZoomAtPoint(x, y, x + drag, y);
    }

    public void Pan(int deltaX, int deltaY) { EnsureThread(); view.Pan(deltaX, deltaY, 1.0, true); }

    /// <summary>The view's size in device pixels.</summary>
    public (int Width, int Height) ViewSize
    {
        get { EnsureThread(); int width = 0, height = 0; window.Size(ref width, ref height); return (width, height); }
    }

    // Orbit pivot: the model point under the cursor when the drag started, as in other CAD viewers.
    private ViewerXyz? rotationPivot;
    private int rotationStartX, rotationStartY;

    /// <summary>Starts an orbit about the model point under (x, y); over empty space the view's own centre is used.</summary>
    public void StartRotation(int x, int y, double zRotationThreshold = 0.4)
    {
        if (!double.IsFinite(zRotationThreshold) || zRotationThreshold < 0) throw new ArgumentOutOfRangeException(nameof(zRotationThreshold));
        EnsureThread();
        rotationPivot = PointUnderCursor(x, y);
        if (rotationPivot is { } pivot)
        {
            rotationStartX = x; rotationStartY = y;
            view.Rotate(0, 0, 0, pivot.X, pivot.Y, pivot.Z, true);
            return;
        }
        view.StartRotation(x, y, zRotationThreshold);
    }

    public void Rotate(int x, int y)
    {
        EnsureThread();
        if (rotationPivot is { } pivot)
        {
            int width = 0, height = 0;
            window.Size(ref width, ref height);
            // Half a turn across the whole view, like V3d_View::Rotation.
            double ax = (x - rotationStartX) * Math.PI / Math.Max(1, width);
            double ay = (rotationStartY - y) * Math.PI / Math.Max(1, height);
            view.Rotate(ax, ay, 0, pivot.X, pivot.Y, pivot.Z, false);
        }
        else view.Rotation(x, y);
        SyncViewCubeRollArrows();
    }

    /// <summary>The model point AIS detection finds under the pixel, or null over empty space.</summary>
    public ViewerXyz? PointUnderCursor(int x, int y)
    {
        EnsureThread();
        context.MoveTo(x, y, view, false);
        if (!context.HasDetected()) return null;
        using var selector = context.MainSelector();
        if (selector.NbPicked() < 1) return null;
        using var point = selector.PickedPoint(1);
        var picked = new ViewerXyz(point.X(), point.Y(), point.Z());
        return picked.IsFinite ? picked : null;
    }

    public void ZoomWindow(int x1, int y1, int x2, int y2)
    {
        if (x1 == x2 || y1 == y2) throw new ArgumentException("A viewer zoom rectangle must have non-zero width and height.");
        EnsureThread();
        view.WindowFit(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
    }

    public ViewerCameraState GetCamera()
    {
        EnsureThread();
        double ex = 0, ey = 0, ez = 0, tx = 0, ty = 0, tz = 0, ux = 0, uy = 0, uz = 0, px = 0, py = 0, pz = 0;
        view.Eye(ref ex, ref ey, ref ez); view.At(ref tx, ref ty, ref tz);
        view.Up(ref ux, ref uy, ref uz); view.Proj(ref px, ref py, ref pz);
        return new(new(ex, ey, ez), new(tx, ty, tz), new(ux, uy, uz), new(px, py, pz));
    }

    public void SetCamera(ViewerCameraState camera)
    {
        if (!camera.Eye.IsFinite || !camera.Target.IsFinite || !camera.Up.IsFinite || !camera.Projection.IsFinite)
            throw new ArgumentOutOfRangeException(nameof(camera), "Viewer camera values must be finite.");
        EnsureThread();
        double dx = camera.Target.X - camera.Eye.X, dy = camera.Target.Y - camera.Eye.Y, dz = camera.Target.Z - camera.Eye.Z;
        double dl = dx * dx + dy * dy + dz * dz;
        double pl = camera.Projection.X * camera.Projection.X + camera.Projection.Y * camera.Projection.Y + camera.Projection.Z * camera.Projection.Z;
        double ul = camera.Up.X * camera.Up.X + camera.Up.Y * camera.Up.Y + camera.Up.Z * camera.Up.Z;
        if (dl <= 1e-24 || pl <= 1e-24 || ul <= 1e-24) throw new ArgumentException("Viewer camera directions must be non-zero.");
        using var direction = new gp_Dir(dx, dy, dz);
        using var projection = new gp_Dir(camera.Projection.X, camera.Projection.Y, camera.Projection.Z);
        using var up = new gp_Dir(camera.Up.X, camera.Up.Y, camera.Up.Z);
        if (Math.Abs(direction.Dot(projection)) < 0.999999)
            throw new ArgumentException("Viewer camera projection must agree with eye-to-target direction.");
        if (Math.Abs(direction.Dot(up)) > 0.999999)
            throw new ArgumentException("Viewer camera up direction cannot be parallel to its projection.");
        using var current = view.Camera();
        using var updated = Handle_Graphic3d_Camera.Create();
        updated.Copy(current);
        using var eye = new gp_Pnt(camera.Eye.X, camera.Eye.Y, camera.Eye.Z);
        using var target = new gp_Pnt(camera.Target.X, camera.Target.Y, camera.Target.Z);
        updated.SetEyeAndCenter(eye, target);
        updated.SetUp(up);
        view.SetCamera(updated);
        SyncViewCubeRollArrows();
        view.Redraw();
    }

    /// <summary>Computes a camera roll without changing the displayed view.</summary>
    public ViewerCameraState GetRolledCamera(double angleDegrees)
    {
        if (!double.IsFinite(angleDegrees) || Math.Abs(angleDegrees) > 360) throw new ArgumentOutOfRangeException(nameof(angleDegrees));
        var camera = GetCamera();
        double bx = camera.Eye.X - camera.Target.X, by = camera.Eye.Y - camera.Target.Y, bz = camera.Eye.Z - camera.Target.Z;
        double length = Math.Sqrt(bx * bx + by * by + bz * bz);
        if (length <= 1e-12) throw new InvalidOperationException("Viewer camera eye and target coincide.");
        bx /= length; by /= length; bz /= length;
        double radians = angleDegrees * Math.PI / 180.0;
        double cosine = Math.Cos(radians), sine = Math.Sin(radians);
        var up = camera.Up;
        double dot = bx * up.X + by * up.Y + bz * up.Z;
        var rotated = new ViewerXyz(
            up.X * cosine + (by * up.Z - bz * up.Y) * sine + bx * dot * (1 - cosine),
            up.Y * cosine + (bz * up.X - bx * up.Z) * sine + by * dot * (1 - cosine),
            up.Z * cosine + (bx * up.Y - by * up.X) * sine + bz * dot * (1 - cosine));
        return camera with { Up = rotated };
    }

    public void RollCamera(double angleDegrees) { SetCamera(GetRolledCamera(angleDegrees)); Redraw(); }

    public ViewerXyz ScreenToWorld(int x, int y)
    {
        EnsureThread();
        double px = 0, py = 0, pz = 0;
        view.Convert(x, y, ref px, ref py, ref pz);
        return new(px, py, pz);
    }

    public ViewerPixelPoint WorldToScreen(ViewerXyz point)
    {
        if (!point.IsFinite) throw new ArgumentOutOfRangeException(nameof(point));
        EnsureThread();
        int x = 0, y = 0;
        view.Convert(point.X, point.Y, point.Z, ref x, ref y);
        return new(x, y);
    }

    public ViewerPickRay GetPickRay(int x, int y)
    {
        EnsureThread();
        double ox = 0, oy = 0, oz = 0, dx = 0, dy = 0, dz = 0;
        view.ConvertWithProj(x, y, ref ox, ref oy, ref oz, ref dx, ref dy, ref dz);
        using var direction = new gp_Dir(dx, dy, dz);
        return new(new(ox, oy, oz), new(direction.X(), direction.Y(), direction.Z()));
    }

    /// <summary>Writes the RGB viewer buffer to a durable path and returns its full path.</summary>
    public string SaveScreenshot(string filePath, bool overwrite = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);
        string extension = Path.GetExtension(fullPath).ToLowerInvariant();
        if (extension is not (".png" or ".bmp" or ".jpg" or ".jpeg"))
            throw new ArgumentException("Screenshot path must use PNG, BMP, JPG, or JPEG.", nameof(filePath));
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory)) throw new ArgumentException("Screenshot path has no directory.", nameof(filePath));
        Directory.CreateDirectory(directory);
        if (!overwrite && File.Exists(fullPath)) throw new IOException($"Screenshot already exists: '{fullPath}'.");
        EnsureThread();
        string staging = Path.Combine(Path.GetTempPath(), "cadoryx-viewer-" + Guid.NewGuid().ToString("N") + extension);
        try
        {
            if (!view.Dump(staging, Graphic3d_BufferType.Graphic3d_BT_RGB))
                throw new IOException("OCCT failed to write the viewer screenshot.");
            if (!File.Exists(staging) || new FileInfo(staging).Length == 0)
                throw new IOException("OCCT did not produce a non-empty screenshot.");
            File.Move(staging, fullPath, overwrite);
            return fullPath;
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    public ViewerRenderingHealth GetRenderingHealth()
    {
        EnsureThread();
        var flags = ViewerRenderingHealth.Healthy;
        using (var manager = v3d.StructureManager()) if (manager.IsDeviceLost()) flags |= ViewerRenderingHealth.PresentationDataLost;
        using var shared = driver.GetSharedContext();
        if (shared.IsNull()) flags |= ViewerRenderingHealth.ContextUnavailable;
        else if (!shared.IsValid()) flags |= ViewerRenderingHealth.ContextInvalid;
        return flags;
    }

    public void InvalidateGpuResources()
    {
        EnsureThread();
        using var manager = v3d.StructureManager();
        manager.SetDeviceLost();
    }

    // ---- Clip planes ----------------------------------------------------------------------

    public ViewerClipPlane CreateClipPlane(ViewerPlaneEquation equation)
    {
        equation.Validate();
        EnsureThread();
        using var plane = new gp_Pln(equation.A, equation.B, equation.C, equation.D);
        var native = Handle_Graphic3d_ClipPlane.Create(plane);
        var result = new ViewerClipPlane(this, native);
        try
        {
            clipPlanes.Add(result);
            view.AddClipPlane(native);
            return result;
        }
        catch { clipPlanes.Remove(result); native?.Dispose(); throw; }
    }

    internal void RemoveClipPlane(ViewerClipPlane plane)
    {
        if (plane.IsRemoved) return;
        if (disposed) { plane.MarkRemoved(); return; }
        EnsureThread();
        view.RemoveClipPlane(plane.Native);
        clipPlanes.Remove(plane);
        plane.MarkRemoved();
    }

    // ---- Dimensions ------------------------------------------------------------------------

    public ViewerDimension DisplayLengthDimension(ViewerXyz first, ViewerXyz second, ViewerPlaneEquation plane,
        ViewerDimensionStyle? style = null)
    {
        style ??= new(); style.Validate(); plane.Validate();
        if (!first.IsFinite || !second.IsFinite) throw new ArgumentOutOfRangeException(nameof(first));
        EnsureThread();
        using var a = new gp_Pnt(first.X, first.Y, first.Z);
        using var b = new gp_Pnt(second.X, second.Y, second.Z);
        using var pln = new gp_Pln(plane.A, plane.B, plane.C, plane.D);
        using var native = Handle_PrsDim_LengthDimension.Create(a, b, pln);
        return RegisterDimension(native.AsPrsDim_Dimension(), ViewerDimensionKind.Length, style);
    }

    public ViewerDimension DisplayAngleDimension(ViewerXyz first, ViewerXyz center, ViewerXyz third,
        ViewerDimensionStyle? style = null)
    {
        style ??= new(); style.Validate();
        if (!first.IsFinite || !center.IsFinite || !third.IsFinite) throw new ArgumentOutOfRangeException(nameof(first));
        EnsureThread();
        using var a = new gp_Pnt(first.X, first.Y, first.Z);
        using var b = new gp_Pnt(center.X, center.Y, center.Z);
        using var c = new gp_Pnt(third.X, third.Y, third.Z);
        using var native = Handle_PrsDim_AngleDimension.Create(a, b, c);
        return RegisterDimension(native.AsPrsDim_Dimension(), ViewerDimensionKind.Angle, style);
    }

    private ViewerDimension RegisterDimension(Handle_PrsDim_Dimension native, ViewerDimensionKind kind, ViewerDimensionStyle style)
    {
        try
        {
            ViewerDimension.Configure(native, kind, style);
            var dimension = new ViewerDimension(this, native, kind, style);
            dimensions.Add(dimension);
            try { using var interactive = native.AsAIS_InteractiveObject(); context.Display(interactive, false); }
            catch { dimensions.Remove(dimension); throw; }
            return dimension;
        }
        catch { native?.Dispose(); throw; }
    }

    internal void RemoveDimension(ViewerDimension dimension)
    {
        if (dimension.IsRemoved) return;
        if (disposed) { dimension.MarkRemoved(); return; }
        EnsureThread();
        using (var interactive = dimension.Native.AsAIS_InteractiveObject()) context.Remove(interactive, false);
        dimensions.Remove(dimension);
        dimension.MarkRemoved();
    }

    // ---- Manipulators -----------------------------------------------------------------------

    internal ViewerManipulator CreateManipulator(ViewerPresentation presentation, ViewerManipulatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        EnsurePresentation(presentation);
        var manipulator = ViewerManipulator.Attach(this, presentation, options.AdjustPosition, options.AdjustSize);
        manipulators.Add(manipulator);
        try
        {
            manipulator.SetAppearance(options.Size, options.Gap, options.Skin);
            manipulator.SetActivationOnDetection(options.ActivationOnDetection);
            manipulator.SetZoomPersistence(options.ZoomPersistence);
            if (options.Position is { } position) manipulator.SetPosition(position);
            if (options.EnableModesOnAttach)
                foreach (var (flag, mode) in ViewerManipulator.ModeFlags)
                    if ((options.EnabledModes & flag) != 0) manipulator.EnableMode(mode);
            return manipulator;
        }
        catch { manipulator?.Dispose(); throw; }
    }

    internal void ForgetManipulator(ViewerManipulator manipulator) => manipulators.Remove(manipulator);

    // ---- Dispose ----------------------------------------------------------------------------

    public void Dispose()
    {
        if (disposed) return;
        if (Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("Viewer operations must run on the thread that created the viewer.");
        disposed = true;
        var failure = ReleaseNative();
        GC.SuppressFinalize(this);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private Exception? ReleaseNative()
    {
        Exception? failure = null;
        void Run(Action action) { try { action(); } catch (Exception error) { failure ??= error; } }
        foreach (var manipulator in manipulators.ToArray()) Run(manipulator.DetachForRemoval);
        manipulators.Clear();
        if (context is not null)
        {
            Run(context.RemoveFilters);
            if (view is not null) foreach (var plane in clipPlanes) Run(() => view.RemoveClipPlane(plane.Native));
            Run(() => context.RemoveAll(false));
        }
        foreach (var plane in clipPlanes) plane.MarkRemoved();
        clipPlanes.Clear();
        foreach (var dimension in dimensions) dimension.MarkRemoved();
        dimensions.Clear();
        foreach (var text in texts) { text.IsRemoved = true; Run(text.Interactive.Dispose); Run(text.Native.Dispose); }
        texts.Clear();
        var detachedSources = new HashSet<ViewerSource>(ReferenceEqualityComparer.Instance);
        foreach (var presentation in presentations)
        {
            if (presentation.Source is { IsRemoved: true } detached) detachedSources.Add(detached);
            presentation.MarkRemoved();
            Run(presentation.Native.Dispose);
        }
        presentations.Clear();
        foreach (var source in detachedSources) Run(source.ReleaseResources);
        foreach (var source in sources) { source.MarkRemoved(); Run(source.ReleaseResources); }
        sources.Clear();
        Run(ReleaseViewCube);
        if (Rendering is not null) Run(Rendering.Release);
        if (activeFilter is not null) { var filter = activeFilter; activeFilter = null; Run(filter.Dispose); }
        foreach (IDisposable? item in new IDisposable?[] { view, context, v3d, driver, window, display })
            if (item is not null) Run(item.Dispose);
        return failure;
    }

    internal static void RequireShape(TopoDS_Shape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape.IsNull()) throw new ArgumentException("A non-null shape is required.", nameof(shape));
    }
}
