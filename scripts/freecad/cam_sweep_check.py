# Independent check of a Cadoryx 2.5-axis program inside FreeCAD (docs/CAM_2_5_AXIS.md).
# FreeCAD's Path module parses the G-code; the material the tools sweep is built with Part (exact lines and arcs, no voxels):
#   flat end mill: at every cutting height the union of the discs along the moves, extruded upwards (the shank has the tool diameter);
#   drill: a cylinder above the shoulder and a cone down to the tip.
# Removed = swept volume within the stock box. Gouge = removed material inside the finished part. Rest = (stock - part) - removed.
# Input: a JSON file named by the environment variable CADORYX_CAM_INPUT:
#   {"gcode": path, "part": STEP path, "stock": [x0, y0, z0, x1, y1, z1], "tools": {"1": {"kind": "mill"|"drill", "diameter": d, "tip": degrees}},
#    "output": path of the result JSON}
# Run headless: freecadcmd.exe cam_sweep_check.py, with FREECAD_USER_HOME (and _DATA, _TEMP) pointing to a folder of the check.
import json, math, os, sys, traceback
import FreeCAD, Part, Path
from FreeCAD import Vector

def main():
    spec = json.load(open(os.environ["CADORYX_CAM_INPUT"], encoding="utf-8"))
    result = {"freecad": ".".join(FreeCAD.Version()[:3])}
    try:
        run(spec, result)
        result["status"] = "ok"
    except Exception:
        result["status"] = "failed"
        result["error"] = traceback.format_exc()
    with open(spec["output"], "w", encoding="utf-8") as f:
        json.dump(result, f, indent=2)

def run(spec, result):
    text = open(spec["gcode"], encoding="ascii").read()
    path = Path.Path()
    # Comments and the % lines are not G-code words; everything else goes to FreeCAD's parser as written.
    lines = []
    for line in text.splitlines():
        while "(" in line:
            a = line.index("("); b = line.index(")", a); line = line[:a] + line[b + 1:]
        line = line.strip()
        if line and line != "%":
            lines.append(line)
    path.setFromGCode("\n".join(lines) + "\n")
    tools = {int(k): v for k, v in spec["tools"].items()}
    x0, y0, z0, x1, y1, z1 = spec["stock"]
    stock = Part.makeBox(x1 - x0, y1 - y0, z1 - z0, Vector(x0, y0, z0))
    top = z1 + 1.0

    # Modal interpretation of FreeCAD's commands: a word like G43 carries the coordinates of a line after G0.
    moves = []; position = [None, None, None]; motion = None; tool = None; pending = None; absolute = True
    counts = {"G0": 0, "G1": 0, "G2": 0, "G3": 0}
    for c in path.Commands:
        name = c.Name; p = c.Parameters
        if "T" in p: pending = int(p["T"])
        if name == "M6": tool = pending
        if name == "G91": absolute = False
        if name in ("G0", "G1", "G2", "G3", "G00", "G01", "G02", "G03"): motion = "G" + str(int(name[1:]))
        if not any(k in p for k in ("X", "Y", "Z")): continue
        if not absolute: raise ValueError("incremental positions are not expected")
        start = list(position)
        end = [p.get("X", start[0]), p.get("Y", start[1]), p.get("Z", start[2])]
        position = end
        if None in start or None in end: continue
        counts[motion] += 1
        m = {"kind": motion, "tool": tool, "from": start, "to": end}
        if motion in ("G2", "G3"):
            m["center"] = [start[0] + p.get("I", 0.0), start[1] + p.get("J", 0.0)]
        moves.append(m)
    result["commands"] = len(path.Commands)
    result["moves"] = counts

    # Lengths with FreeCAD's own edges.
    cut = 0.0; rapid = 0.0
    for m in moves:
        e = edge(m)
        if e is None: continue
        if m["kind"] == "G0": rapid += e.Length
        else: cut += e.Length
    result["cutLengthMm"] = cut
    result["rapidLengthMm"] = rapid

    levels = {}; solids = []; sloped = 0; skipped = 0
    for m in moves:
        (ax, ay, az), (bx, by, bz) = m["from"], m["to"]
        if min(az, bz) >= z1 - 1e-9: skipped += 1; continue
        t = tools[m["tool"]]; r = t["diameter"] / 2.0
        if t["kind"] == "drill":
            if abs(ax - bx) > 1e-9 or abs(ay - by) > 1e-9:
                if m["kind"] != "G0": raise ValueError("a drill moves sideways while cutting")
                continue
            tip = min(az, bz); length = r / math.tan(math.radians(t["tip"]) / 2.0)
            cone = Part.makeCone(0, r, length, Vector(ax, ay, tip))
            solids.append(cone.fuse(Part.makeCylinder(r, top - tip - length, Vector(ax, ay, tip + length))))
            continue
        z = min(az, bz)
        if abs(az - bz) > 1e-9 and (abs(ax - bx) > 1e-9 or abs(ay - by) > 1e-9): sloped += 1
        levels.setdefault((round(z, 6), r), []).extend(region(m, r, z))
    for (z, r), faces in sorted(levels.items()):
        # Every face looks up before the union, and every prism is turned outward: a prism of a reversed face is the rest of space.
        for f in faces:
            if f.normalAt(0, 0).z < 0: f.reverse()
        plan = faces[0].multiFuse(faces[1:]) if len(faces) > 1 else faces[0]
        for s in plan.removeSplitter().extrude(Vector(0, 0, top - z)).Solids:
            if s.Volume < 0: s.reverse()
            solids.append(s)
    result["sloped"] = sloped
    result["levels"] = len(levels)
    swept = solids[0].multiFuse(solids[1:]) if len(solids) > 1 else solids[0]
    removed = swept.common(stock)
    part = Part.read(spec["part"])
    target = stock.cut(part)
    gouge = removed.common(part)
    rest = target.cut(removed)
    result["stockVolume"] = stock.Volume
    result["partVolume"] = part.Volume
    result["targetVolume"] = target.Volume
    result["removedVolume"] = removed.Volume
    result["gougeVolume"] = gouge.Volume
    result["restVolume"] = rest.Volume
    result["rest"] = [{"volume": s.Volume, "min": [s.BoundBox.XMin, s.BoundBox.YMin, s.BoundBox.ZMin], "max": [s.BoundBox.XMax, s.BoundBox.YMax, s.BoundBox.ZMax]}
                      for s in rest.Solids if s.Volume > 1e-6]
    result["gouge"] = [{"volume": s.Volume, "min": [s.BoundBox.XMin, s.BoundBox.YMin, s.BoundBox.ZMin], "max": [s.BoundBox.XMax, s.BoundBox.YMax, s.BoundBox.ZMax]}
                       for s in gouge.Solids if s.Volume > 1e-9]

def sweep(m):
    """Start angle, signed sweep and radius of an arc move around its centre."""
    (ax, ay, _), (bx, by, _) = m["from"], m["to"]; cx, cy = m["center"]
    a0 = math.atan2(ay - cy, ax - cx); a1 = math.atan2(by - cy, bx - cx)
    s = (a1 - a0) % (2 * math.pi)
    if m["kind"] == "G2": s = s - 2 * math.pi if s > 0 else -2 * math.pi
    elif s == 0: s = 2 * math.pi
    return a0, s, math.hypot(ax - cx, ay - cy)

def edge(m):
    a = Vector(*m["from"]); b = Vector(*m["to"])
    if m["kind"] in ("G2", "G3"):
        a0, s, R = sweep(m); cx, cy = m["center"]; h = a0 + s / 2
        mid = Vector(cx + R * math.cos(h), cy + R * math.sin(h), (a.z + b.z) / 2)
        if abs(a.z - b.z) > 1e-9:
            # A helix: the length of the turn and the rise.
            return Part.LineSegment(Vector(0, 0, 0), Vector(abs(s) * R, a.z - b.z, 0)).toShape()
        return Part.Arc(a, mid, b).toShape()
    if (a - b).Length < 1e-12: return None
    return Part.LineSegment(a, b).toShape()

def disc(x, y, z, r):
    return Part.Face(Part.Wire(Part.makeCircle(r, Vector(x, y, z))))

def region(m, r, z):
    """The plan of the tool along one move at height z: end discs and the band between them."""
    (ax, ay, _), (bx, by, _) = m["from"], m["to"]
    faces = [disc(ax, ay, z, r)]
    if m["kind"] in ("G2", "G3"):
        a0, s, R = sweep(m); cx, cy = m["center"]
        lo, hi = (a0, a0 + s) if s > 0 else (a0 + s, a0)
        outer = Part.Circle(Vector(cx, cy, z), Vector(0, 0, 1), R + r)
        o = Part.ArcOfCircle(outer, lo, hi).toShape()
        p0 = Vector(cx + (R + r) * math.cos(lo), cy + (R + r) * math.sin(lo), z); p1 = Vector(cx + (R + r) * math.cos(hi), cy + (R + r) * math.sin(hi), z)
        if R - r > 1e-9:
            inner = Part.Circle(Vector(cx, cy, z), Vector(0, 0, 1), R - r)
            i = Part.ArcOfCircle(inner, lo, hi).toShape()
            q0 = Vector(cx + (R - r) * math.cos(lo), cy + (R - r) * math.sin(lo), z); q1 = Vector(cx + (R - r) * math.cos(hi), cy + (R - r) * math.sin(hi), z)
            wire = Part.Wire([o, Part.LineSegment(p1, q1).toShape(), i, Part.LineSegment(q0, p0).toShape()])
        else:
            # Nearer to the centre than the radius: the whole sector.
            c = Vector(cx, cy, z)
            wire = Part.Wire([o, Part.LineSegment(p1, c).toShape(), Part.LineSegment(c, p0).toShape()])
        faces.append(Part.Face(wire))
        faces.append(disc(bx, by, z, r))
    elif math.hypot(bx - ax, by - ay) > 1e-9:
        d = math.hypot(bx - ax, by - ay); nx, ny = -(by - ay) / d * r, (bx - ax) / d * r
        pts = [Vector(ax + nx, ay + ny, z), Vector(bx + nx, by + ny, z), Vector(bx - nx, by - ny, z), Vector(ax - nx, ay - ny, z)]
        faces.append(Part.Face(Part.makePolygon(pts + [pts[0]])))
        faces.append(disc(bx, by, z, r))
    return faces

main()
