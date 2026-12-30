"""Isolated FreeCAD worker. Fixed project code, never run an imported macro.

Only constrained parameters or bounded built-in study geometry are accepted.
World geometry uses FreeCAD's right-handed Z-up axes. Transform exactly once
into the studio basis at load time. A separation is ALWAYS a vector from zero.
"""
from __future__ import annotations

import FreeCAD as App
import Part

import json
import math
from pathlib import Path
import traceback
import time

V = App.Vector
pwd = Path.cwd()
CATEGORIES = {"bracket", "gearbox", "pulley", "step", "catalogue", "surface"}
FINISHES = {"aluminium", "titanium", "brass", "graphite", "copper"}


def check(condition, message):
    if not condition:
        raise ValueError(message)


def read_spec():
    request = Path("request.json")
    check(request.stat().st_size <= 2*1024*1024, "parameter size")
    spec = json.loads(request.read_text(encoding="utf-8-sig"))
    check(type(spec) is dict, "request")
    kit = spec.get("kind") in ("catalogue", "surface")
    check(kit or request.stat().st_size <= 2048, "parameter size")
    check(set(spec) == ({"kind", "dimensions", "finish"} | ({"study"} if kit else set())), "schema")
    kind, dims = spec["kind"], spec["dimensions"]
    check(kind in CATEGORIES and spec["finish"] in FINISHES, "category or finish")
    allowed = {
        "bracket": {"Width": (50, 360), "Height": (45, 350), "Length": (25, 300),
                    "Thickness": (3, 30), "Hole": (4, 16), "Spacing": (15, 320), "Bolts": (2, 4)},
        "gearbox": {"FaceWidth": (5, 18), "Bore": (5, 14), "Thickness": (3, 16)},
        "pulley": {"Diameter": (48, 220), "Bore": (5, 20), "Width": (8, 60), "Thickness": (2, 12)},
        "step": {}, "catalogue": {}, "surface": {}
    }[kind]
    check(type(dims) is dict and set(dims) == set(allowed), "dimension set")
    for field, (lo, hi) in allowed.items():
        check(type(dims[field]) in (int, float) and lo <= dims[field] <= hi, field)
    if kind == "bracket":
        check(dims["Bolts"] in (2, 4), "bolt count")
        margin = dims["Hole"] * 1.15
        rows = 2 if dims["Bolts"] == 4 else 1
        check(2*margin <= dims["Spacing"] <= dims["Width"] - 2*margin, "horizontal clearance")
        check(dims["Height"] - dims["Thickness"] >= 2*margin*rows + 4, "vertical clearance")
        check(dims["Length"] > dims["Thickness"] + 10, "foot clearance")
    return spec


started=time.monotonic()

def report(phase):
    print("stage",phase,round((time.monotonic()-started)*1000),flush=True)


class Assembly:
    def __init__(self, spec):
        self.doc = App.newDocument("RoninStudy")
        self.doc.Label = "RONIN · " + spec["kind"] + " study"
        self.kind, self.finish = spec["kind"], spec["finish"]
        self.components = []
        self.study = spec.get("study")
        self.dims = spec["dimensions"]
        self.variables = self.doc.addObject("App::VarSet", "Dimensions")
        self.variables.Label = "Dimensions (mm)"
        for field, value in self.dims.items():
            if field == "Bolts":
                continue  # count changes rebuild the topology, not an expression
            self.variables.addProperty("App::PropertyLength", field, "Design")
            setattr(self.variables, field, value)
        self.doc.recompute()

    def feature(self, tag, kind):
        o = self.doc.addObject(kind, tag)
        o.Visibility = False
        return o

    @staticmethod
    def setup(o, properties, base):
        for prop, expr in zip(properties, base):
            if isinstance(expr, str):
                o.setExpression(prop, expr)
            else:
                setattr(o, prop, expr)

    def place(self, o, xyz, along_y=False):
        o.Placement = App.Placement(V(), App.Rotation(V(1, 0, 0), -90 if along_y else 0))
        for axis, value in zip("xyz", xyz):
            o.setExpression("Placement.Base." + axis, str(value) + " mm" if not isinstance(value, str) else value)
        return o

    def box(self, tag, size, base):
        o = self.feature(tag, "Part::Box")
        self.setup(o, ["Length", "Width", "Height"], size)
        return self.place(o, base)

    def cylinder(self, tag, radius, height, base, along_y=False):
        o = self.feature(tag, "Part::Cylinder")
        self.setup(o, ["Radius", "Height"], (radius, height))
        return self.place(o, base, along_y)

    def join(self, tag, a, b, op="Cut"):
        result = self.feature(tag, "Part::" + op)
        result.Base, result.Tool = a, b
        result.Refine = True
        a.Visibility = b.Visibility = False
        return result

    def part(self, o, key, label, description, travel, finish=None, cover=False, parent="assembly"):
        check(key not in [entry["id"] for entry in self.components], "duplicate component")
        o.Label = label
        o.Visibility = True
        o.addProperty("App::PropertyString", "ComponentID", "Studio")
        o.addProperty("App::PropertyString", "FinishLabel", "Studio")
        o.addProperty("App::PropertyVector", "Separation", "Studio")
        o.ComponentID, o.FinishLabel, o.Separation = key, finish or self.finish, V(*travel)
        # Withdraw both support plates along the shaft axes first. Sliding
        # shafts across holes before clearing them would cut through metal.
        interval=[0,1]
        if self.kind=="gearbox":
            interval=[0,.43] if key in ("base","lid","front","rear") else [.43,1]
        self.components.append(dict(name=label, key=o.Name, id=key, detail=description, travel=travel, interval=interval,
                                    finish=o.FinishLabel, cover=cover, parent=parent))

    def ring(self, tag, radius, bore, depth, z, x=0):
        outer = self.cylinder(tag + "Stock", radius, depth, (x, 0, z))
        inner = self.cylinder(tag + "Bore", bore, "(" + str(depth) + ") + 2 mm",
                              (x, 0, "(" + str(z) + ") - 1 mm"))
        return self.join(tag, outer, inner)

    def bracket(self):
        D = self.dims
        w, h, length, t = ("Dimensions." + k for k in ("Width", "Height", "Length", "Thickness"))
        hole, spacing = "Dimensions.Hole", "Dimensions.Spacing"
        back = self.box("Back", (w, t, h), ("-" + w + "/2", 0, 0))
        foot = self.box("Foot", (w, length + "-" + t, t), ("-" + w + "/2", t, 0))
        body = self.join("BentStock", back, foot, "Fuse")
        holes = []
        for f in ([.25, .75] if D["Bolts"] == 4 else [.5]):
            for side in [-1, 1]:
                x = ("-" if side < 0 else "") + spacing + "/2"
                z = t + "+(" + h + "-" + t + ")*" + str(f)
                cutter = self.cylinder("MountingHole", hole + "/2", t + "+ 2 mm", (x, -1, z), True)
                body = self.join("Mount", body, cutter)
                holes.append((x, z))
        self.part(body, "mount", "Angle bracket",
                  "The two legs share a right angle. Both the wall and the foot use the same thickness.",
                  [0, 0, 0], cover=True)
        for i, (x, z) in enumerate(holes, 1):
            ref = "mount"
            washer_stock = self.cylinder("WasherStock", hole, 1.6, (x, t, z), True)
            washer_bore = self.cylinder("WasherBore", hole + "/2", 3.6, (x, t + "-1 mm", z), True)
            washer = self.join("Washer", washer_stock, washer_bore)
            self.part(washer, "washer" + str(i), "Washer " + str(i),
                      "The washer spreads contact beneath the bolt head.", [0, 26, 0], "brass", parent=ref)
            shank = self.cylinder("Shank", hole + "/2 - 0.35 mm", t + "+ 9.6 mm", (x, -8, z), True)
            head = self.cylinder("Head", hole + "*0.85", hole + "*0.65", (x, t + "+ 1.6 mm", z), True)
            bolt = self.join("Bolt", shank, head, "Fuse")
            self.part(bolt, "bolt" + str(i), "Bolt " + str(i),
                      "The smooth shank passes through the mounting hole. Threads and wall anchors are omitted.",
                      [0, 55 + D["Thickness"], 0], "titanium", parent=ref)

    def pulley(self):
        h, diameter, bore, t = ("Dimensions." + k for k in ("Width","Diameter","Bore","Thickness"))
        body = self.ring("BeltDrum",diameter + "/2",bore + "/2 + 3 mm",h,"-" + h + "/2")
        self.part(body, "drum", "Belt drum","The belt runs around this cylindrical surface.",
                  [0, 0, 0],cover=True)
        for name, z, side in [("Lower","-" + h + "/2 -" + t,-1),("Upper", h + "/2",1)]:
            flange = self.ring(name + "Disc",diameter + "/2 + 6 mm",bore + "/2 + 3 mm",t,z)
            self.part(flange,name.lower(),name+" flange","The raised rim keeps the belt on the drum.",
                      [0,0,side*30],"titanium",parent="drum")
        bush = self.ring("Bush",bore + "/2 + 2.9 mm",bore + "/2",h + "+ 2*" + t,"-" + h + "/2 -" + t)
        self.part(bush,"bush","Bronze bush","The bush sits between the shaft and the drum.",
                  [0,0,self.dims["Width"]+self.dims["Thickness"]*2+46],"brass",parent="drum")

    def gear(self, key, label, n, x, z, angle, travel, parent, finish):
        # Polygonal involutes, 2 mm module, 20 degree pressure angle. Relief at
        # the root is illustrative, not a tool path. A mating tooth faces a gap.
        rp = float(n)
        rb, add, root = rp * math.cos(math.radians(20)), rp+2, rp-2.5
        def inv(r):
            t = math.sqrt(max(0.0,(r/rb)**2-1))
            return t - math.atan(t)
        half = math.pi/(2*n) + inv(rp) - .06/rp
        pitch = 2*math.pi/n
        pts=[]
        def point(radius, theta):
            pts.append(V(radius*math.cos(theta),radius*math.sin(theta),0))
        for i in range(n):
            centre = angle + i*pitch
            point(root, centre-half)
            for k in range(7):
                r = rb + (add-rb)*k/6
                point(r, centre-half+inv(r))
            point(add,centre)
            for k in range(6,-1,-1):
                r = rb + (add-rb)*k/6
                point(r, centre+half-inv(r))
            point(root,centre+half)
            point(root, centre+pitch/2)
        pts.append(pts[0])
        contour=self.feature("ToothOutline","Part::Feature")
        outline=Part.Face(Part.makePolygon(pts))
        if n==36:
            # A pierced web distinguishes each large wheel in the moving
            # section. Cut the planar blank once, before the width extrusion.
            web=[]
            for i in range(6):
                a=angle+i*math.pi/3
                centre=V(22*math.cos(a),22*math.sin(a),0)
                web.append(Part.Face(Part.Wire([Part.makeCircle(6,centre)])))
            area=outline.Area
            outline=outline.cut(Part.makeCompound(web))
            check(len(outline.Faces)==1 and abs(area-outline.Area-6*math.pi*36)<.001,
                  "gear web openings")
            outline=outline.Faces[0]
        contour.Shape=outline
        # Bore the flat profile, then extrude. A face-width edit no longer
        # repeats a cylinder boolean through every extruded tooth flank.
        cut=self.cylinder("GearBore","Dimensions.Bore/2",2,(0,0,-1))
        profile=self.join("PiercedBlank",contour,cut)
        gear=self.feature("Pinion" if n==18 else "Wheel","Part::Extrusion")
        gear.Base=profile
        gear.DirMode="Custom"
        gear.Dir=V(0,0,1)
        gear.Solid=True
        gear.setExpression("LengthFwd","Dimensions.FaceWidth")
        self.place(gear,(x,0,z))
        profile.Visibility=False
        self.part(gear,key,label,str(n)+" teeth. Each 18 to 36 pair halves rotational speed in this idealised train.",
                  travel,finish,parent=parent)
        self.components[-1]["teeth"]=n

    def gearbox(self):
        fw="Dimensions.FaceWidth"
        t="Dimensions.Thickness"
        # Bore is the customer's finished opening. Allow the illustrative
        # 0.2 mm diametral clearance on the mating shaft, including after edits.
        shaft_radius="(Dimensions.Bore/2 - 0.1 mm)"
        top="2*Dimensions.FaceWidth + 12 mm"
        # Base, walls, clearable lid. Shafts are fixed inside registered holes.
        for key,label,z,travel in [("base","Base plate","-Dimensions.Thickness",[0,0,-48]),
                                    ("lid","Housing cover",top,[0,0,74])]:
            plate=self.box("Plate",(186,96,t),(-86,-48,z))
            for x in [-54,0,54]:
                hole=self.cylinder("SupportHole",shaft_radius+" + 0.2 mm",t+"+2 mm",(x,0,"("+z+")-1 mm"))
                plate=self.join("PlateBore",plate,hole)
                # Both shallow seats face outwards. Leave a through hole in
                # at least 1.5 mm of stock even on the thinnest plate.
                start="("+z+")"+(" + "+t+" - 1.5 mm" if key=="lid" else " - 1 mm")
                seat=self.cylinder("OutsideSeat",shaft_radius+" + 3 mm",2.5,(x,0,start))
                plate=self.join("MachinedPlate",plate,seat)
            self.part(plate,key,label,"The plates register all three shaft centres, 54 mm apart.",
                      travel,cover=key=="lid")
        for key,label,y,travel in [("front","Front wall",-48,[0,-66,0]),("rear","Rear wall",42,[0,66,0])]:
            wall=self.box("HousingWall",(186,6,top),(-86,y,0))
            self.part(wall,key,label,"This side wall connects the end plates and encloses the gear train.",
                      travel,cover=True,parent="base")
        for name,key,x,delta in [("Input","input",-54,-70),("Intermediate","transfer",0,0),("Output","output",54,70)]:
            shaft=self.cylinder("Shaft",shaft_radius,top+"+2*"+t+"+20 mm",(x,0,"-"+t+"-10 mm"))
            self.part(shaft,key,name+" shaft","This shaft defines the axis for the "+name.lower()+" stage.",
                      [delta,0,0] if delta else [0,0,0],"graphite",parent="base")
        lower="4 mm"
        upper=fw+"+8 mm"
        self.gear("inpinion","Input pinion",18,-54,lower,0,[-70,0,-13],"input","brass")
        self.gear("counter","Counter gear",36,0,lower,math.pi/36,[0,0,-13],"transfer","titanium")
        self.gear("outpinion","Intermediate pinion",18,0,upper,0,[0,0,31],"transfer","brass")
        self.gear("driven","Output gear",36,54,upper,math.pi/36,[70,0,31],"output","titanium")

    def surface(self):
        # Geometry-only CC0 references are never promoted to B-reps or solids.
        self.catalogue()

    def catalogue(self):
        # Closed shells come only from RONIN's own teaching models. Preserve
        # separate islands (keys, blades) as individual solids in one component.
        import re
        data=self.study
        check(type(data) is dict and set(data)=={"title","points","parts"}, "study")
        def vector(v,limit=30000):
            check(type(v) is list and len(v)==3 and all(type(x) in (int,float) and abs(x)<limit for x in v), "coordinate")
            return V(*v)
        def label(name):
            check(type(name) is str and re.fullmatch(r"[A-Za-z0-9 .,()+/-]{1,78}",name), "label")
            return name
        self.doc.Label=label(data["title"])
        check(4<=len(data["points"])<=65000 and 1<=len(data["parts"])<=48,"limits")
        verts=[vector(p) for p in data["points"]]
        count=total=0
        for i,item in enumerate(data["parts"]):
            check(set(item)=={"faces","travel","name","finish","cover","detail"}, "component")
            check(item["finish"] in FINISHES and type(item["cover"]) is bool, "component finish")
            check(type(item["detail"]) is str and 1<=len(item["detail"])<=220 and item["detail"].isprintable(), "component description")
            name=label(item["name"])
            motion=list(vector(item["travel"],60000))
            faces=item["faces"]
            total+=len(faces)
            check((1 if self.kind=="surface" else 4)<=len(faces) and total<=20000,"face limit")
            by_vertex={}
            for j,face in enumerate(faces):
                check(type(face) is list and len(face)==3 and all(type(n) is int and 0<=n<len(verts) for n in face),"index")
                for n in face:by_vertex.setdefault(n,[]).append(j)
            if self.kind=="surface":
                import Mesh
                check(all(len(set(f))==3 for f in faces),"mesh indices")
                obj=self.feature("Illustration","Mesh::Feature")
                obj.Mesh=Mesh.Mesh([tuple(verts[n] for n in f) for f in faces])
                check(obj.Mesh.CountFacets==len(faces),"mesh facets")
                self.part(obj,"piece"+str(i),name,item["detail"],motion,finish=item["finish"],cover=item["cover"])
                continue
            pending=set(range(len(faces)))
            solids=[]
            while pending:
                count+=1
                check(count<=512,"shell budget")
                todo=[pending.pop()]
                lookup={}
                local=[]
                triangles=[]
                while todo:
                    face=faces[todo.pop()]
                    for n in face:
                        if n not in lookup:
                            lookup[n]=len(local)
                            local.append(verts[n])
                            for j in by_vertex[n]:
                                if j in pending:
                                    pending.remove(j)
                                    todo.append(j)
                    triangles.append(tuple(lookup[n] for n in face))
                shape=Part.Shape()
                shape.makeShapeFromMesh((local,triangles),0.00001)
                check(len(shape.Shells)==1 and shape.Shells[0].isClosed(),"closed shell")
                solid=Part.Solid(shape.Shells[0])
                if solid.Volume<0:solid.reverse()
                check(solid.Volume>1e-6 and solid.isValid(),"body")
                reduced=solid.removeSplitter()
                solids.append(reduced if reduced.isValid() and len(reduced.Solids)==1 and abs(reduced.Volume-solid.Volume)<.001 else solid)
            obj=self.feature("Component","Part::Feature")
            obj.Shape=solids[0] if len(solids)==1 else Part.makeCompound(solids)
            self.part(obj,"piece"+str(i),name,item["detail"],motion,finish=item["finish"],cover=item["cover"])

    def step(self):
        # Import is only the explicitly selected geometric exchange file.
        # Never pass a document, macro, filename expression or source directory.
        src=Path("input.step")
        check(1<=src.stat().st_size<=8*1024*1024,"STEP size")
        raw=src.read_bytes().upper()
        check(raw.lstrip().startswith(b"ISO-10303-21;") and b"END-ISO-10303-21;" in raw,"STEP header")
        for forbidden in (b"EXTERNAL_SOURCE",b"EXTERNALLY_DEFINED",b"DOCUMENT_FILE",b"FILE://",b"HTTP:",b"HTTPS:",b"REFERENCE;"):
            check(forbidden not in raw,"external STEP reference")
        solids=Part.read(str(src)).Solids
        check(1<=len(solids)<=48,"expected 1 to 48 solids")
        span=Part.makeCompound(solids).BoundBox.DiagonalLength
        check(.05<span<30000,"unsupported size")
        for i,solid in enumerate(solids):
            o=self.feature("Solid","Part::Feature")
            o.Shape=solid
            shift=span*(i-(len(solids)-1)/2)/max(1,len(solids))
            self.part(o,"solid"+str(i+1),"Solid "+str(i+1),
                      "Imported STEP solid. Original constraint history and function unknown.",
                      [shift,0,0])

    def verify(self):
        self.doc.recompute()
        parts=[]
        for f in self.components:
            obj=self.doc.getObject(f["key"])
            check(obj.Visibility and obj.ComponentID==f["id"],"part visibility and identity")
            check(obj.Shape.isValid() and not obj.Shape.isNull() and (len(obj.Shape.Solids)>0 if self.kind=="catalogue" else len(obj.Shape.Solids)==1),
                  "solid validation "+f["id"])
            check(math.isfinite(obj.Shape.Volume) and obj.Shape.Volume>1e-6,"positive volume")
            parts.append(obj)
        # Exclude coincident faces before an expensive solid/solid operation.
        if self.kind not in ("step","catalogue"):
            for i,p in enumerate(parts):
                for b in parts[:i]:
                    a0,b0=p.Shape.BoundBox,b.Shape.BoundBox
                    for axis in "XYZ":
                        gap=min(getattr(a0,axis+"Max"),getattr(b0,axis+"Max"))-max(getattr(a0,axis+"Min"),getattr(b0,axis+"Min"))
                        if gap<.0001: break
                    else:
                        collision=p.Shape.common(b.Shape)
                        check(collision.isNull() or abs(collision.Volume)<.001,
                              "interference "+p.ComponentID+" and "+b.ComponentID)
        if self.kind=="bracket":
            d=self.dims
            v=d["Thickness"]*d["Width"]*(d["Length"]+d["Height"]-d["Thickness"])
            v-=math.pi*(d["Hole"]/2)**2*d["Thickness"]*d["Bolts"]
            check(abs(parts[0].Shape.Volume-v)<.001,"hole or bend volume")
        if self.kind=="gearbox":
            t,r=self.dims["Thickness"],(self.dims["Bore"]-.2)/2
            plate=186*96*t-3*math.pi*((t-1.5)*(r+.2)**2+1.5*(r+3)**2)
            check(all(abs(p.Shape.Volume-plate)<.001 for p in parts[:2]),"external seat depths")
        return parts

    def edit_check(self):
        if self.kind in ("step","catalogue"):return 0
        field="Thickness" if self.kind=="bracket" else "FaceWidth" if self.kind=="gearbox" else "Width"
        obj=self.doc.getObject(self.components[0 if self.kind!="gearbox" else 7]["key"])
        original=self.dims[field]
        before=obj.Shape.Volume
        setattr(self.doc.Dimensions, field, original + (.25 if original<=5 else -.25))
        self.doc.recompute()
        after=obj.Shape.Volume
        check(abs(before-after)>.1 and obj.Shape.isValid(),"expression regeneration")
        setattr(self.doc.Dimensions, field, original)
        self.doc.recompute()
        check(abs(obj.Shape.Volume-before)<.001,"expression restoration")
        return round(after-before,6)

    def export(self):
        report("construct")
        getattr(self,self.kind)()
        self.doc.recompute()
        check(all("Invalid" not in o.State for o in self.doc.Objects),"recompute")
        report("reopen")
        native=pwd/"RONIN.FCStd"
        self.doc.saveAs(str(native))
        App.closeDocument(self.doc.Name)
        self.doc=App.openDocument(str(native))
        if self.kind=="surface":
            report("mesh")
            parts=[]
            for item,record in zip(self.study["parts"],self.components):
                p=self.doc.getObject(record["key"])
                check(p is not None and p.TypeId=="Mesh::Feature" and p.Visibility and
                      p.ComponentID==record["id"] and p.Mesh.CountFacets==len(item["faces"]),"mesh after reopening")
                # Validate actual geometry after reloading the FCStd. Do not
                # rely on FreeCAD preserving the order of the vertex array.
                points,faces=p.Mesh.Topology
                from collections import Counter
                from struct import pack
                def mesh_signature(pts,fs):
                    # FreeCAD stores Mesh::Feature vertices as 32-bit values.
                    vertices={i:pack("<fff",*pts[i]) for face in fs for i in face}
                    return Counter(tuple(sorted(vertices[i] for i in f)) for f in fs)
                check(mesh_signature(points,faces)==mesh_signature(self.study["points"],item["faces"]),
                      "mesh coordinates after reopening")
                parts.append(p)
            data=self.mesh(parts)
            check(len(data)<12*1024*1024,"mesh bytes")
            Path("assembly.json").write_text(data,encoding="utf-8")
            App.closeDocument(self.doc.Name)
            return dict(version=".".join(App.Version()[:3]),parts=len(parts),
                        stepSolids=0,volume=0,delta=0,bytes=len(data))
        changed=self.edit_check()
        report("validate")
        parts=self.verify()
        report("exchange")
        path=pwd/"RONIN.step"
        Part.export(parts,str(path))
        check(100<path.stat().st_size<=32*1024*1024,"STEP limit")
        assembly=Part.read(str(path))
        check(assembly.isValid() and len(assembly.Solids)==sum(len(p.Shape.Solids) for p in parts),"STEP solid count")
        volume=sum(p.Shape.Volume for p in parts)
        check(abs(assembly.Volume-volume)<max(.01,volume*.0001),"STEP volume")
        report("mesh")
        data=self.mesh(parts)
        check(len(data)<12*1024*1024,"mesh bytes")
        Path("assembly.json").write_text(data,encoding="utf-8")
        App.closeDocument(self.doc.Name)
        return dict(version=".".join(App.Version()[:3]),parts=len(parts),stepSolids=len(assembly.Solids),
                    volume=round(volume,5),delta=changed,bytes=len(data))

    def mesh(self,parts):
        entries=[]
        vertex_count=0
        with open("RONIN.obj","x",encoding="ascii",newline="\n") as obj:
            obj.write("# RONIN illustrative assembly. Original pose in millimetres, Z up.\n")
            for record,p in zip(self.components,parts):
                shape=p.Mesh if self.kind=="surface" else p.Shape
                points,faces=shape.Topology if self.kind=="surface" else shape.tessellate(.16)
                check(0<len(faces)<=60000 and vertex_count+len(points)<=125000,"mesh budget")
                obj.write("o "+record["id"]+"\n")
                origin=shape.BoundBox.Center
                coords=[]
                for v in points:
                    check(all(math.isfinite(q) and abs(q)<1e6 for q in v),"vertex range")
                    obj.write("v %.7g %.7g %.7g\n"%tuple(v))
                    coords.extend(round(q,6) for q in (v-origin))
                if self.kind=="gearbox" and record.get("teeth"):
                    opening=2*min(math.hypot(x,y) for x,y in zip(coords[::3],coords[1::3]))
                    check(abs(opening-self.dims["Bore"]) < 1e-5, "finished gear bore diameter")
                indices=[]
                for face in faces:
                    obj.write("f %d %d %d\n"%tuple(i+vertex_count+1 for i in face))
                    indices.extend(face)
                vertex_count+=len(points)
                entries.append(dict(**record,origin=list(origin),vertices=coords,faces=indices,
                                    volume=0 if self.kind=="surface" else round(shape.Volume,6)))
        return json.dumps(dict(schema=1,kind=self.kind,studyTitle=self.doc.Label if self.study else "",units="mm",axes="Z-up",parts=entries,
                               dimensions=self.dims),allow_nan=False,separators=(",",":"))


def main():
    check(Path(App.getUserAppDataDir()).resolve().is_relative_to(pwd),"profile isolation")
    for file in ("RONIN.FCStd","RONIN.step","RONIN.obj","assembly.json","verified.json"):
        check(not Path(file).exists(),"job already in use")
    result=Assembly(read_spec()).export()
    with open("verified.json","x",encoding="utf-8") as output:
        json.dump(result,output,allow_nan=False)
    print("FreeCAD verified",result)


if __name__=="__main__":
    try:
        main()
    except Exception as exc:
        # Never put document text or private paths in the diagnostic.
        where=traceback.extract_tb(exc.__traceback__)[-1].lineno
        print("FreeCAD validation failed",type(exc).__name__,where)
        raise SystemExit(1)
