# Extended modeling: primitives, up-to terminations, surfaces, sheet metal, mechanisms, weldments, configurations

> **2026-11-20:** all unfinished work is stopped. Anything below described as "continues", "not yet" or "still open" will not be done; see [A–F v2 section 3a](AF_ACCEPTANCE_V2.md#3a-2026-11-20-停止全部未完成功能).

This note covers the CAD gaps closed in this round. Each section lists what is
implemented, where it lives, and the limits that still apply.

## 1. Primitives and extrusion terminations

- **Sphere, cone/frustum, torus and wedge** (`SphereRecipe`, `ConeRecipe`, `TorusRecipe`, `WedgeRecipe`).
  - They behave like Box and Cylinder throughout the app:
    - storage and parameters
    - viewport construction with a click–drag(–height) gesture, plus preview
    - orange dimension handles and gizmo scaling
    - model tree, ribbon and modeling toolbox
    - command line: `SPHERE`, `CONE`, `TORUS`, `WEDGE`, and `TOOL …`
  - AI agents reach them through `cad_command`. The `cad_edit` schema was kept within its token budget, so it does not list them.
  - Wedges are Z-up. The base spans `[0,X]×[0,Y]`, and the top face at `z=Z` spans `x∈[0,TopX]`; `TopX = 0` gives a ridge.
- **Up to next** (`ExtrusionTermination.Next`, Fuse/Cut only).
  - The kernel sweeps well past the target and keeps the pieces nearest to the profile:
    - for Cut, the pieces of `(sweep ∩ target)`;
    - for Fuse, the pieces of `(sweep − target)`.
  - So the feature ends on the first boundary it meets, even a curved one.
  - A boss with no face ahead of it is rejected.
- **Up to vertex** (`ExtrusionTermination.Vertex`).
  - The point is stored as `LimitPlane.Translation`. The kernel limits the extrusion with the plane through that point, normal to the extrusion direction.
- **Two-sided up to next / vertex.** Each side of a two-sided extrusion has its own termination: the forward side uses `Termination` (Distance, Next or Vertex) and the backward side `BackwardTermination` (Distance, Next or Vertex, with the point in `BackwardLimit`).
  - Each side is built as its own tool (a distance or vertex sweep, or the up-to-next pieces); the two tools are united and applied once.
  - Up to next on either side needs Fuse or Cut; symmetric extents stay distance-only.
  - The advanced extrusion dialog shows the backward termination and its vertex point for two-sided extrusions; `cad_edit` accepts `backwardTermination` and `backwardLimit`.

## 2. Surface modeling and controlled repair (G14)

`SurfaceEditRecipe` is built by `SurfaceEditCommand` and edited in the Surfaces ribbon group's dialog.

| Operation | Inputs | Meaning |
|---|---|---|
| Sew | ≥1 sheets | `BRepBuilderAPI_Sewing` at a tolerance. *Make solid* requires one closed shell with no free edges and orients it outward. |
| Trim | sheet + solid or sheet tool | A solid tool keeps the part of the sheet outside or inside it. A sheet tool splits the sheet (`BRepAlgoAPI_Splitter`) and keeps the pieces on the side its oriented normal points to, or the other side; each piece's side is the sign of the tool normal at the tool point nearest to an interior sample. The tool body stays in the document and becomes a dependency. |
| Extend | sheet | A single face: `BRepLib::ExtendFace` by a length on the chosen U/V sides. *All free sides* (`Option = 16`): every face side that lies wholly on the sheet's free boundary is extended and the faces are sewn back together, so neighbouring extensions meet along the extended shared edges. |
| Fill | open sheet | Fills closed free boundary *N* (largest first) with `BRepOffsetAPI_MakeFilling`, then sews the patch on. Value 0/1/2 asks for G0, G1 or G2 continuity with the sheet face along each boundary edge; the report gives the achieved G0/G1/G2 errors. |
| Repair | any body | `ShapeFix_Shape` at a precision. It reports validity and face/edge counts before and after, and refuses a result that is still invalid. |
| Unfold | sheet-metal solid | See section 3. |
| Deform | single untrimmed face | Moves control point N of its B-spline/Bezier surface (analytic faces are converted to NURBS) along the surface normal; the face follows smoothly. |
| Analyze | any body | Reports, for every shared edge, the G0 gap, G1 angle and mean-curvature jump and counts G2/G1/G0/open edges; nothing is committed. |
| ReplaceFace | solid + sheet | Replaces one face of the solid (number N, or −1 for the face the sheet faces: among the faces best aligned with the sheet, the nearest) by the sheet's surface. The face is swept far along its normal and fused on, the result is split by the sheet and only the pieces behind it are kept, so the solid is extended up to or cut back to the new surface. A sheet that does not cover the face is refused; the sheet stays as a dependency. |

- **Preview is required before anything is committed.** The dialog prepares the exact edit against a captured state, shows it in the viewport and reports what the kernel did. **Confirm** commits only that prepared state.
- Loft and ruled sheets were already available through the guided loft editor with sheet output and the Ruled option.
- Limits:
  - G1/G2 fills need every boundary edge to bound exactly one sheet face.
  - A sheet tool must actually split the sheet; a piece lying on the tool is rejected as ambiguous.
  - Free-boundary extend needs untrimmed faces (bounded by their four UV iso-lines); a side that is partly shared is not extended.

## 3. Sheet metal

`SheetMetalRecipe` describes:

- a polygonal base flange with a thickness;
- edge flanges, one per outline edge, each with a length, an angle up to 180° (180° gives a hem: closed when the bend radius is 0, open otherwise), Up/Down, and start/end insets measured along the outline direction (end reliefs);
- one inner bend radius and one K-factor for the whole part;
- curved outline edges: a per-edge bulge (tan of a quarter of the included angle, as in DXF; at most a half circle);
- polygonal and round cut-outs through the base plate (`Cutouts`, `RoundCutouts`);
- corner closures (`CloseCorners`): at a convex corner (turn below 170°) whose two flanges are both 90°, bent the same way and not inset there, the walls are run on until they meet, and only the bends keep a relief. At a square corner the first wall runs on by R + T and the second by R; at any other corner both walls are mitred on the corner bisector (at offset s a wall runs on by s·tan(turn/2)). Mitred flat tabs carry the same material as a strip of mid-thickness width (R + T/2)·tan(turn/2).

How it is evaluated:

- **Folded part.** Each bend revolves the plate's end face about the bend axis. The flat continuation of the plate is rotated by the same angle.
- **Flanges on curved edges.** The straight flange's cross-section (plate end face, bend and wall) is revolved about the vertical axis through the arc centre, so the flange follows the edge exactly. A flange on a concave edge must stay short of the arc centre.
- **Flat pattern.** Each flange becomes a strip of width `BA + L`; on a curved edge the strip is an annular sector of that radial width. Formed (curved-edge) flanges are not developable, so their strips are an approximation and the result says so (`SHEETMETAL.FLAT`).
- **Bend table** (`SheetMetalRecipe.BendTable`):
  - BA = θ(R + K·T)
  - OSSB = tan(θ/2)(R + T)
  - BD = 2·OSSB − BA
- **Checks.** The result volume must equal the analytic volume. This rejects flanges that collide, for example both edges at a reflex corner.

Parameters exposed: `Thickness`, `BendRadius`, `KFactor`, `FlangeN.Length`, `FlangeN.StartInset` and `FlangeN.EndInset`.

Insets shorten the flange, its bend and its flat strip to the covered part of the edge. Flanges on both sides of a reflex corner clear once one of them is inset by at least `R + T`.

**Unfolding existing bodies** (`SurfaceEditOperation.Unfold`, Sheet metal ribbon group): any uniform-thickness solid of planar faces joined by tangent cylindrical bends, for example an imported part, is replaced by its flat pattern.

- The fixed face is the N-th largest planar face (0 = largest); the thickness is the distance to the nearest planar face facing it.
- One skin is walked from the fixed face. Each bend becomes a strip of BA = θ(R + K·T), with R the inner radius, and the next face is rotated about the bend axis into the plane. A sharp inner bend breaks tangency on the inner skin, so the opposite skin is tried too.
- The body volume must equal the volume implied by the recognised faces and bends, and the developed region must not overlap itself; otherwise the unfold is refused.

Limits:

- closed hems are made with a 180° flange and bend radius 0;
- corner closures need 90° flange pairs on straight edges;
- unfolding needs cylindrical bends: toroidal bends (flanges on curved edges), conical bends and formed features are refused.

## 4. Assembly mechanisms and standard parts

- **Joints** (`MechanismJoint`) are revolute or slider motions of one instance.
  - Each joint has an assembly-space axis and limits.
  - Joints nest: a parent joint's motion carries its children's joints with it.
- **Relations** (`MechanismRelation`) link joints:
  - Gear: follower = ratio × driver.
  - Rack and pinion: in either direction, using the pitch radius.
  - Cam: periodic, linearly interpolated lift table.
- Mechanisms persist in the optional `mechanisms` section, which requires the `cadoryx.mechanisms.1` capability.
- **Motion study** (`MechanismSimulation.RunAsync`):
  - sweeps one driver joint;
  - checks exact interference between moving instances and everything else at every frame;
  - ignores pairs that already overlapped at the home pose.
  - The dialog scrubs the frames in the viewport, lists every collision, and can apply a frame as the new home pose (`ApplyMechanismPoseCommand`).
- **Standard parts** (`InsertStandardPartCommand`):
  - ISO 4017 hex bolts, ISO 4032 nuts and ISO 7089 washers, M3–M24.
  - Involute spur gears (20°) and racks, set by module, number of teeth, width and bore.
  - Each one is inserted as a new part with one instance.
  - Threads are nominal cylinders.

## 5. Weldments, 3D sketches and pipes

The Weldments ribbon group opens one dialog (`WeldmentEditorViewModel`) with four modes; every result is previewed before Confirm and edited by double-clicking its feature.

- **Structural members** (`StructuralMemberRecipe`): rectangular or round tube, angle, channel, I-beam, flat or round bar, swept along a 3D polyline (optionally closed).
  - Each segment is a prism of the section centred on its centroid. Neighbouring segments are mitred on the bisecting plane, so they meet without overlap.
  - The volume must equal section area × centre-line length (exact for mitred prisms); a path too tight for the section is refused.
  - The section's height axis follows global Z (global X for vertical segments) and can be rotated about the member axis (`RotationDegrees`). The result lists the cut lengths.
- **Fillet welds** (`FilletWeldRecipe`, `AddFilletWeldCommand`): two touching solids keep their place, and the weld is a separate body that depends on both.
  - For every pair of coplanar, opposed planar faces the contact region is their common face. Along each straight edge where one body's face continues and the other body rises, an equal-leg triangular bead of leg z is laid in the open corner. This also covers a part overhanging an edge, which is welded underneath.
  - Circular contact edges (a tube standing on a plate) get a ring bead: the triangle revolved about the circle axis.
  - Flush edges (both bodies end together) have no corner and are not welded; free-form contact edges are reported as skipped.
  - The weld symbol is reported in ISO 2553 form, e.g. `a3.54 ◣ z5 ○` (throat a = z/√2, fillet, leg, all around).
- **3D sketches** (`Sketch3DRecipe`): points in space joined by lines, with an optional bend radius that rounds every corner with a tangent arc, or an interpolating spline (periodic when closed). The result is an exact wire body; the polyline length is checked against its definition.
  - Constraints (`Sketch3DConstraint`): fix a point, segment length, segment along X/Y/Z, angle between segments, perpendicular, parallel and coincident points. `Sketch3DSolver` solves them by damped least squares with a weak pull to the authored points (points move as little as needed), refines without the pull to 1e-13, refuses conflicting sets and reports the remaining degrees of freedom.
  - Length and angle constraint values, the bend radius, member sizes and rotation, pipe diameter/wall and weld leg are document parameters.
- **Pipes** (`PipeRecipe`, `AddPipeCommand`): a round tube or rod swept along any wire body, such as a 3D sketch. Tangent paths are swept smoothly and sharp corners are mitred; either way the volume must match section × path length (to 1e-4, since the sweep is approximated). Editing the path re-sweeps the pipe.
- **Weld symbols on drawings** (`DrawingWeldSymbol`, `DrawingAnnotationCommands.PutWeldSymbol`): an ISO 2553 symbol attached to a weld bead in a view: arrow line, reference line with the fillet triangle, throat a and leg z, and the all-around circle. The leg is read from the weld feature; when the weld changes, the symbol turns stale like every manufacturing attachment and is reselected explicitly. Stored with capability `cadoryx.drawing-weld-symbols.1`.

Limits: welds need planar contact faces on both bodies and straight or circular contact edges.

## 5a. Offset faces (curved face move)

`FaceOffsetRecipe` (face-feature editor, Document resources group) moves the selected faces of a solid along their own normals by a distance, for any surface type: planes, cylinders, cones, spheres, tori and B-splines. It uses OCCT per-face offsets (the other faces stay at 0 and are intersected with the moved ones), checks that the volume changes in the authored direction, and the distance is a parameter. Topology history is not composed, so downstream references are reselected explicitly.

## 6. Configurations (part families)

- `ConfigurationBook` (document property `Configurations`) is a table of named configurations. Each configuration gives expressions to document parameters; an empty value keeps the current expression.
- `ActivateConfigurationCommand` writes a configuration into the parameter book and recomputes every driven feature in one undoable commit; `Active` records the row last applied. `SetConfigurationsCommand` stores the table.
- Removing a parameter drops its configuration values.
- The Configurations dialog (Document resources group) adds rows from the current values, edits, activates and exports the family: one `.cadoryx` per configuration, written without changing the open document. A configuration that leaves features unrecomputable is refused on export.
- Stored in the optional required `configurations` section with capability `cadoryx.configurations.1`.
- Export asks for a folder and writes `family-bom.csv` next to the documents: the configuration table, then each configuration's parts with quantity, unit volume and mass (`ConfigurationBom`).

## Storage

- Files with any of these features declare `cadoryx.extended-modeling.1`, and also `cadoryx.mechanisms.1` when mechanisms are present and `cadoryx.configurations.1` when there is a configuration table. Older readers therefore refuse such files instead of misreading them.
- New payloads: two-sided backward terminations (extrusion keys 11–12), sheet-metal cut-outs (profile hole fields), corner closures (layout bit 2), edge bulges (a third value per outline point), and the `structural-member`, `fillet-weld`, `sketch3d` and `pipe` recipe kinds.
- Application version `0.7.12` is written only for documents that use these features.

## Tests

`PrimitiveSolidTests`, `ExtrusionUpToTests`, `SurfaceEditTests`, `SheetMetalTests`, `SheetMetalUnfoldTests`, `WeldmentTests`, `Sketch3DTests`, `ConfigurationTests`, `FaceOffsetTests`, `DrawingAnnotationTests` (weld symbols), `MechanismTests`, `CommandLineTests`, `RibbonLayoutTests` and `EditorBindingTests` check:

- exact volumes and bounds;
- storage round trips;
- parameter driving;
- preview-then-commit editors;
- collision frames.

## Ribbon and editor checks

- The ribbon group row is 62 px high and fits two icon buttons, so groups with more buttons use a two-row
  `UniformGrid`. The Surfaces, Primitives and Document resources groups previously stacked 5, 6 and 17 buttons
  vertically and clipped all but the first two; `RibbonLayoutTests` now rejects any group that cannot show all of its buttons.
- The Surfaces, Sheet metal, Weldment, Configurations, Mechanism and Standard parts commands are refreshed with the other document commands,
  so their buttons enable when a document opens (`ExtendedModelingCommandsRefreshWhenADocumentOpens`).
- Every editor window and the ribbon declare a design-time DataContext (`d:DataContext="{d:DesignInstance Type=vm:…}"`), and DataTemplates that bind to their DataContext declare `DataType`, so the designer resolves the bindings.
- `EditorBindingTests` checks this, and resolves every binding path segment by segment against the type that is its DataContext at that point of the XAML tree: the window view model, a DataTemplate's DataType, a DataGrid or items-control row type, or an ancestor reached through `RelativeSource`. It also checks `DisplayMemberPath`/`SelectedValuePath` against the item type. WPF ignores a binding to a missing property without an error, so this is the only guard; breaking a binding on purpose makes the test fail.
