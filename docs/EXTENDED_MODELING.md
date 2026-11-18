# Extended modeling: primitives, up-to terminations, surfaces, sheet metal, mechanisms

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
- Two-sided and symmetric extents already existed. Two-sided is still distance-only.

## 2. Surface modeling and controlled repair (G14)

`SurfaceEditRecipe` is built by `SurfaceEditCommand` and edited in the Surfaces ribbon group's dialog.

| Operation | Inputs | Meaning |
|---|---|---|
| Sew | ≥1 sheets | `BRepBuilderAPI_Sewing` at a tolerance. *Make solid* requires one closed shell with no free edges and orients it outward. |
| Trim | sheet + solid or sheet tool | A solid tool keeps the part of the sheet outside or inside it. A sheet tool splits the sheet (`BRepAlgoAPI_Splitter`) and keeps the pieces on the side its oriented normal points to, or the other side; each piece's side is the sign of the tool normal at the tool point nearest to an interior sample. The tool body stays in the document and becomes a dependency. |
| Extend | single-face sheet | `BRepLib::ExtendFace` by a length on the chosen U/V sides. |
| Fill | open sheet | Fills closed free boundary *N* (largest first) with `BRepOffsetAPI_MakeFilling`, then sews the patch on. Value 0/1/2 asks for G0, G1 or G2 continuity with the sheet face along each boundary edge; the report gives the achieved G0/G1/G2 errors. |
| Repair | any body | `ShapeFix_Shape` at a precision. It reports validity and face/edge counts before and after, and refuses a result that is still invalid. |

- **Preview is required before anything is committed.** The dialog prepares the exact edit against a captured state, shows it in the viewport and reports what the kernel did. **Confirm** commits only that prepared state.
- Loft and ruled sheets were already available through the guided loft editor with sheet output and the Ruled option.
- Limits:
  - G1/G2 fills need every boundary edge to bound exactly one sheet face.
  - A sheet tool must actually split the sheet; a piece lying on the tool is rejected as ambiguous.
  - Extend handles one face at a time.

## 3. Sheet metal

`SheetMetalRecipe` describes:

- a polygonal base flange with a thickness;
- edge flanges, one per outline edge, each with a length, an angle up to 180° (180° gives a hem: closed when the bend radius is 0, open otherwise), Up/Down, and start/end insets measured along the outline direction (end reliefs);
- one inner bend radius and one K-factor for the whole part.

How it is evaluated:

- **Folded part.** Each bend revolves the plate's end face about the bend axis. The flat continuation of the plate is rotated by the same angle.
- **Flat pattern.** Each flange becomes a strip of width `BA + L`.
- **Bend table** (`SheetMetalRecipe.BendTable`):
  - BA = θ(R + K·T)
  - OSSB = tan(θ/2)(R + T)
  - BD = 2·OSSB − BA
- **Checks.** The result volume must equal the analytic volume. This rejects flanges that collide, for example both edges at a reflex corner.

Parameters exposed: `Thickness`, `BendRadius`, `KFactor`, `FlangeN.Length`, `FlangeN.StartInset` and `FlangeN.EndInset`.

Insets shorten the flange, its bend and its flat strip to the covered part of the edge. Flanges on both sides of a reflex corner clear once one of them is inset by at least `R + T`.

Limits:

- no relief cut-outs in the base or corner closures (closed hems are made with a 180° flange and bend radius 0);
- no flanges on curved edges;
- no unfolding of imported bodies.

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

## Storage

- Files with any of these features declare `cadoryx.extended-modeling.1`, and also `cadoryx.mechanisms.1` when mechanisms are present. Older readers therefore refuse such files instead of misreading them.
- Application version `0.7.12` is written only for documents that use these features.

## Tests

`PrimitiveSolidTests`, `ExtrusionUpToTests`, `SurfaceEditTests`, `SheetMetalTests`, `MechanismTests`, `CommandLineTests`, `RibbonLayoutTests` and `EditorBindingTests` check:

- exact volumes and bounds;
- storage round trips;
- parameter driving;
- preview-then-commit editors;
- collision frames.

## Ribbon and editor checks

- The ribbon group row is 62 px high and fits two icon buttons, so groups with more buttons use a two-row
  `UniformGrid`. The Surfaces, Primitives and Document resources groups previously stacked 5, 6 and 17 buttons
  vertically and clipped all but the first two; `RibbonLayoutTests` now rejects any group that cannot show all of its buttons.
- The Surfaces, Sheet metal, Mechanism and Standard parts commands are refreshed with the other document commands,
  so their buttons enable when a document opens (`ExtendedModelingCommandsRefreshWhenADocumentOpens`).
- `EditorBindingTests` checks every binding path in the four new editor windows against their view models,
  because WPF ignores a binding to a missing property without an error.
