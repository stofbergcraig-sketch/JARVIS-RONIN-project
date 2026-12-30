"""Fixed offline renderer for a freshly verified RONIN assembly. No external links."""
import bpy
from bpy_extras.object_utils import world_to_camera_view
from mathutils import Vector
from pathlib import Path
import hashlib
import json
import math
import sys

job = Path.cwd()
mode = sys.argv[-1]
if mode not in {"author", "frame", "review"} or not bpy.app.background or not bpy.app.version[:3] == (5, 3, 1):
    raise ValueError("Unsupported renderer")
for f in ("RONIN.blend", "motion.json", "hero.png", "exploded.png", "establish.png", "return.png"):
    if (job/f).exists():
        raise ValueError("Use a fresh local studio directory")

def stage(label):
    print("stage", label, 0, flush=True)

stage("animate")
source = (job/"assembly.json").read_bytes()
fingerprint = hashlib.sha256(source).hexdigest().upper()
cad = json.loads(source)
if cad["units"]!="mm" or cad["axes"]!="Z-up" or cad["schema"]!=1:
    raise ValueError("Axis mismatch")
parts = cad["parts"]
if not (1 if cad["kind"]=="surface" else 2) <= len(parts) <= 48 or sum(len(p["vertices"]) for p in parts)>375000:
    raise ValueError("An assembly with separate parts is required")
kind = cad["kind"]
profile = {
    "bracket": ("Wall bracket", "bolt1", 158, 105, 17),
    "gearbox": ("Two-stage gearbox", "inpinion", -116, -67, 25),
    "pulley": ("Flanged pulley", "bush", -75, -20, 16),
    "surface": (cad.get("studyTitle","Reference mesh"), parts[0]["id"], -130, 216 if len(parts)==1 else -27, 18),
    "catalogue": (cad.get("studyTitle", "Workshop study"), parts[0]["id"], -120, -68, 23),
    "step": ("STEP assembly", parts[0]["id"], -120, -68, 23),
}
title, target_id, start_angle, end_angle, elevation = profile[kind]
focus_part = next(p for p in parts if p["id"] == target_id)
frames, fps = 288, 24
aspect = 16/9
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.name = "RONIN  /  " + title
scene["assembly_sha256"] = fingerprint
scene["provenance"] = "CC0 mesh, illustrative reference scale" if kind=="surface" else "Imported solids, illustrative motion" if kind=="step" else "Illustrative study, not a certified design"
scene.unit_settings.system = "METRIC"
scene.unit_settings.length_unit = "MILLIMETERS"
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 24
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 4
scene.render.resolution_x = 1920
scene.render.resolution_y = 1080
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGB"
scene.render.filepath = "//Frames/RONIN-"
scene.render.fps = fps
scene.frame_start, scene.frame_end = 1, frames
scene.world = bpy.data.worlds.new("Graphite")
scene.world.color = (0.04, 0.05, 0.065)
world = scene.world.node_tree.nodes.get("Background")
world.inputs["Color"].default_value = (0.22, 0.25, 0.31, 1)
world.inputs["Strength"].default_value = 0.40
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "AgX - Medium High Contrast"
for at, label in [(1,"Overture"),(37,"Assembled"),(65,"Turntable" if len(parts)==1 else "Separate"),(132,focus_part["name"]),
                  (188,"Profile" if len(parts)==1 else "Reassemble"),(251,"Final position")]:
    scene.timeline_markers.new(label, frame=at)
scene["cue"] = focus_part["detail"]

def group(label):
    layer = bpy.data.collections.new(label)
    scene.collection.children.link(layer)
    return layer

bodies, studio, legend = group("01   Parts"), group("02   Light stage"), group("03   Captions")

def add(layer, label, data):
    obj = bpy.data.objects.new(label, data)
    layer.objects.link(obj)
    return obj

def surface(label, color, metal=.72, rough=.26, glow=False):
    mat = bpy.data.materials.new(label)
    mat.diffuse_color = (*color,1)
    tree = mat.node_tree
    if glow:
        tree.nodes.clear()
        light = tree.nodes.new("ShaderNodeEmission")
        light.inputs["Color"].default_value = (*color,1)
        light.inputs["Strength"].default_value = 2.2
        tree.links.new(light.outputs[0],tree.nodes.new("ShaderNodeOutputMaterial").inputs[0])
    else:
        node = tree.nodes.get("Principled BSDF")
        node.inputs["Base Color"].default_value = (*color,1)
        node.inputs["Metallic"].default_value = metal
        node.inputs["Roughness"].default_value = rough
    return mat
finishes = {k:surface(k,c) for k,c in {
    "aluminium":(.72,.79,.87), "titanium":(.29,.345,.42), "graphite":(.105,.14,.19),
    "brass":(.96,.52,.122), "copper":(.86,.285,.095)}.items()}
ivory = surface("Ivory",(1.0,.947,.83),glow=True)
gold = surface("Amber",(.985,.486,.112),glow=True)

def smooth(x):
    t=min(max(x,0.),1.)
    return t*t*(3-2*t)

def pose(p, phase):
    begin, end = p["interval"]
    return (Vector(p["origin"])+Vector(p["travel"])*smooth((phase-begin)/(end-begin)))*.001

def phase_at(f):
    return smooth((f-64)/68)*smooth((251-f)/63)

def mesh(layer,label,vertices,triangles,material):
    data = bpy.data.meshes.new(label)
    data.from_pydata(vertices,[],triangles)
    if data.validate():
        raise ValueError("Invalid mesh")
    data.update()
    shape = add(layer,label,data)
    data.materials.append(material)
    return shape

def triples(seq):
    return list(zip(*[iter(seq)]*3))


# A section through the actual lid and near wall opens only after reassembly.
# Both are the same width in this study. Their local X coordinates align.
# This is a material reveal. All verified solids stay intact in the project.
def section_material(material):
    transparent=material.copy()
    transparent.name=material.name+"  /  Section"
    tree=transparent.node_tree
    shader=tree.nodes.get("Principled BSDF")
    shader.location=(-100,160)
    out=next(n for n in tree.nodes if n.type=="OUTPUT_MATERIAL" and n.is_active_output)
    out.location=(820,220)
    def node(tag,x,y):
        n=tree.nodes.new("ShaderNode"+tag)
        n.location=(x,y)
        return n
    tex=node("TexCoord",-1110,680)
    xyz=node("SeparateXYZ",-880,680)
    tree.links.new(tex.outputs["Generated"],xyz.inputs[0])
    boundary=node("Value",-860,420)
    boundary.name="Section limit"
    for frame,position in [(1,1.03),(250,1.03),(284,.087),(288,.087)]:
        boundary.outputs[0].default_value=position
        boundary.outputs[0].keyframe_insert("default_value",frame=frame)
    difference=node("Math",-650,680)
    difference.operation="SUBTRACT"
    tree.links.new(xyz.outputs["X"],difference.inputs[0])
    tree.links.new(boundary.outputs[0],difference.inputs[1])
    visible=node("Math",-430,800)
    visible.operation="GREATER_THAN"
    tree.links.new(difference.outputs[0],visible.inputs[0])
    visible.inputs[1].default_value=0.
    rim=node("Math",-430,530)
    rim.operation="COMPARE"
    tree.links.new(difference.outputs[0],rim.inputs[0])
    rim.inputs[1].default_value=0.
    rim.inputs[2].default_value=.0026
    light=node("Emission",150,-160)
    light.inputs["Color"].default_value=(1.,.52,.125,1.)
    light.inputs["Strength"].default_value=2.8
    clear=node("BsdfTransparent",120,560)
    clear.inputs["Color"].default_value=(1.,1.,1.,1.)
    reveal=node("MixShader",340,380)
    tree.links.new(visible.outputs[0],reveal.inputs[0])
    tree.links.new(shader.outputs[0],reveal.inputs[1])
    tree.links.new(clear.outputs[0],reveal.inputs[2])
    edge=node("MixShader",570,220)
    tree.links.new(rim.outputs[0],edge.inputs[0])
    tree.links.new(reveal.outputs[0],edge.inputs[1])
    tree.links.new(light.outputs[0],edge.inputs[2])
    tree.links.new(edge.outputs[0],out.inputs["Surface"])
    return transparent

sections={}
cut_ids=sorted(p["id"] for p in parts if kind=="gearbox" and p["cover"] and p["id"] in {"lid","front"})
if cut_ids:
    scene.timeline_markers.new("Illustrative section",frame=251)
    scene["section_note"]="Camera view in Rendered mode. Only the material of the front wall and lid is cut away."

objects = {}
for p in parts:
    vertices = [tuple(x*.001 for x in xyz) for xyz in triples(p["vertices"])]
    material=finishes[p["finish"]]
    if p["id"] in cut_ids:
        if p["finish"] not in sections:
            sections[p["finish"]]=section_material(material)
        material=sections[p["finish"]]
    body = mesh(bodies,p["name"],vertices,triples(p["faces"]),material)
    body["id"], body["parent_id"], body["function"] = p["id"],p["parent"],p["detail"]
    body["origin_mm"], body["explode_mm"], body["volume_mm3"] = p["origin"],p["travel"],p["volume"]
    objects[p["id"]] = body
    if kind not in ("step","catalogue","surface") and p["id"] not in {"mount", "base", "lid"}:
        # Small optical edge highlights, leaving the source mesh and centres intact.
        radius = min(.00035, min(max(x)-min(x) for x in zip(*vertices))*.035)
        if radius>.00001:
            bevel = body.modifiers.new("Edge light","BEVEL")
            bevel.width = radius
            bevel.segments = 3
            bevel.harden_normals = True
            bevel.angle_limit = math.radians(35)
            bevel.use_clamp_overlap = True
            weight = body.modifiers.new("Face reflections", "WEIGHTED_NORMAL")
            weight.keep_sharp = True
    for f in [1]+list(range(64,133))+list(range(188,252))+[frames]:
        body.location = pose(p, phase_at(f))
        body.keyframe_insert("location",frame=f)

bpy.context.view_layer.update()
boxes = {p["id"]:[Vector(v) for v in objects[p["id"]].bound_box] for p in parts}
def limits(pts):
    a=list(zip(*pts))
    lo,hi=Vector(tuple(map(min,a))),Vector(tuple(map(max,a)))
    return (lo+hi)*.5,(hi-lo).length,lo.z
def corners(phase):
    for p in parts:
        centre = pose(p,phase)
        for v in boxes[p["id"]]:
            yield centre+v

# Size ratios stay independent of the part units and window resolution.
centroid,span,_=limits(corners(0))
opened,wide,low=limits(corners(1))
if span<.0001 or max(span,wide)>90:
    raise ValueError("Unsupported stage scale")
floor_z=low-.05*span
base = mesh(studio,"Slate",[(x*span*45,y*span*45,0) for x,y in [(-1,-1),(1,-1),(1,1),(-1,1)]],
            [(0,1,2,3)],surface("Slate",(.002,.003,.005),.68,.56))
base.location = (opened.x,opened.y,floor_z)
def softbox(name,xyz,width,height,watts,rgb):
    data = bpy.data.lights.new(name,"AREA")
    data.shape = "RECTANGLE"
    data.size, data.size_y = width*span, height*span
    data.energy = watts*span*span
    data.color = rgb
    light = add(studio,name,data)
    light.location = centroid+Vector(xyz)*span
    light.rotation_euler = (centroid-light.location).to_track_quat("-Z","Y").to_euler()
side = 1 if kind=="bracket" else -1
softbox("Key",(-1.45,side*1.9,1.8),1.4,2.4,108,(1,.865,.72))
softbox("Line",(1.25,-side*1.55,1.35),2.2,.35,138,(.63,.81,1))
softbox("Fill",(1.85,side*1.25,.52),.54,2.2,48,(.65,.84,1))
softbox("Crown",(-.15,-.05,2.8),2.6,.46,65,(1,.96,.88))
softbox("Edge",(-1.6,-side*1.25,.6),.3,1.5,75,(1,.54,.16))
cam = add(studio,"Orbit",bpy.data.cameras.new("Orbit"))
scene.camera = cam
cam.data.lens,cam.data.sensor_width = 54,36
cam.data.sensor_fit = "HORIZONTAL"
cam.data.clip_start,cam.data.clip_end = span*.001,max(wide,span)*110
cam.data.dof.use_dof = False
cam.data.dof.aperture_fstop = max(7.1,4/span)
cam.data.dof.aperture_blades = 8
cam.rotation_mode = "QUATERNION"
# A constant focal plane for lettering keeps it sharp over a moving focus pull.
half = cam.data.sensor_width/(2*cam.data.lens)
focus_depth = span*.32
def overlay_point(x,y):
    return Vector(((x*2-1)*half,(y*2-1)*half/aspect,-1))*focus_depth
def annotation(obj):
    obj.parent=cam
    obj.visible_shadow=obj.visible_diffuse=obj.visible_glossy=obj.visible_transmission=False
    return obj
def caption(name,words,x,y,size,material):
    data=bpy.data.curves.new(name,"FONT")
    data.body=words
    data.size=size*2*focus_depth*half
    data.align_y="CENTER"
    data.materials.append(material)
    label=annotation(add(legend,name,data))
    label.location=overlay_point(x,y)
    return label
caption("Classification","R O N I N     /     " + ("S T E P" if kind=="step" else "S T U D I O"),.052,.928,.013,gold)
caption("Title",title,.051,.865,min(.032,.84/max(len(title),1)),ivory)
caption("Provenance","CC0  /  reference mesh" if kind=="surface" else "Imported  /  inferred motion" if kind=="step" else "Illustrative study",.052,.057,.0155,ivory)
caption("Index",str(len(parts))+("  MESH" if len(parts)==1 else "  GROUPS" if kind=="surface" else "  PARTS"),.857,.057,.013,gold)
if cut_ids:
    note=caption("Section","C U T A W A Y",.052,.117,.012,gold)
    for f,hidden in [(1,True),(251,True),(252,False)]:
        note.hide_render=hidden
        note.keyframe_insert("hide_render",frame=f)

def feature(label):
    for f,hidden in [(1,True),(128,True),(129,False),(190,False),(191,True)]:
        label.hide_render=hidden
        label.keyframe_insert("hide_render",frame=f)
        label.hide_viewport=hidden
        label.keyframe_insert("hide_viewport",frame=f)
    return label
feature(caption("Component",focus_part["name"],.052,.234,.021,ivory))
feature(caption("Surface",("REFERENCE SCALE" if kind=="surface" else "UNVERIFIED" if kind=="step" else focus_part["finish"].upper()+"  /  FINISH"),.052,.188,.014,gold))
def segment(label):
    data=bpy.data.curves.new(label,"CURVE")
    data.dimensions="3D"
    data.bevel_depth=.00071*focus_depth
    data.bevel_resolution=2
    data.materials.append(gold)
    line=data.splines.new("POLY")
    line.points.add(1)
    line.points[0].co=(0,0,0,1)
    line.points[1].co=(1,0,0,1)
    return feature(annotation(add(legend,label,data)))
def aim(line,start,stop,f=None):
    line.location=start
    direction=stop-start
    line.rotation_euler.z=math.atan2(direction.y,direction.x)
    line.scale.x=direction.length
    if f is not None:
        line.keyframe_insert("rotation_euler",frame=f)
        line.keyframe_insert("scale",frame=f)
pivot=overlay_point(.231,.277)
aim(segment("Anchor"),overlay_point(.052,.277),pivot)
arrow=segment("Leader")
spot=feature(caption("Pin","+ ",.5,.5,.018,gold))
spot_name=spot.name  # Blender disambiguates part names such as Pin.
spot.data.align_x="CENTER"
spot.data.body="+"

# Fit the actual projected component bounds, including intermediate positions.
# A smooth distance envelope avoids a camera jerk when the limiting corner changes.
poses=[]
for f in range(1,frames+1):
    phase=phase_at(f)
    theta=math.radians(start_angle+(end_angle-start_angle)*smooth(f/frames) + 14*smooth((f-190)/98))
    phi=math.radians(elevation+11*math.sin(math.pi*f/frames)+4*smooth((f-213)/75))
    if cut_ids:
        # A head-on shot projects the separate side walls almost flush with
        # the lid and base. Show their depth before the final section reveal.
        theta+=math.radians(32*phase)
        phi+=math.radians(10*smooth((f-243)/43))
    radial=Vector((math.cos(theta)*math.cos(phi),math.sin(theta)*math.cos(phi),math.sin(phi)))
    rotation=(-radial).to_track_quat("-Z","Y")
    look=centroid.lerp(opened,phase)
    inv=rotation.inverted()
    # First and final framing leave breathing room. The leader occupies the left.
    offset=.058+.072*phase
    room=.946-.5-offset
    def distance(pt):
        v=inv@(pt-look)
        return v.z+max(abs(v.x)/(room*2*half),abs(v.y)*aspect/(.744*half))
    d=max(distance(pt) for pt in corners(phase))
    d*=1.04+.18*(1-smooth((f-1)/50))+.05*smooth((f-251)/37)
    poses.append((look,rotation,radial,d,offset))

for i,(look,rot,radial,d,offset) in enumerate(poses):
    f=i+1
    steps=poses[max(0,i-9):i+10]
    dist=max(d, sum(p[3] for p in steps)/len(steps))
    right=rot@Vector((1,0,0))
    cam.location=look+radial*dist-right*(offset*2*half*dist)
    cam.rotation_quaternion=rot
    cam.data.dof.focus_distance=dist
    cam.keyframe_insert("location",frame=f)
    cam.keyframe_insert("rotation_quaternion",frame=f)
    cam.data.dof.keyframe_insert("focus_distance",frame=f)
    if 129<=f<=190:
        point=rot.inverted()@(pose(focus_part,phase_at(f))-cam.location)
        u=.5-point.x/(2*point.z*half)
        v=.5-point.y*aspect/(2*point.z*half)
        marker=overlay_point(u,v)
        aim(arrow,pivot,marker+(pivot-marker).normalized()*.007*focus_depth,f)
        spot.location=marker
        spot.keyframe_insert("location",frame=f)
scene.frame_set(1)
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type=="VIEW_3D":
            area.spaces.active.region_3d.view_perspective="CAMERA"
            area.spaces.active.overlay.show_overlays=False
            area.spaces.active.shading.color_type="MATERIAL"
native=job/"RONIN.blend"
bpy.ops.wm.save_as_mainfile(filepath=str(native),check_existing=False,compress=True)
stage("reopen")
bpy.ops.wm.open_mainfile(filepath=str(native),load_ui=False,use_scripts=False)
scene=bpy.context.scene
cam=scene.camera
models={obj["id"]:obj for obj in scene.objects if "id" in obj}
if set(models)!=set(objects) or scene["assembly_sha256"]!=fingerprint:
    raise ValueError("Lost component")
stage("check")
max_error=0.
margin=1.
point_error=0.
for f in range(1,frames+1):
    scene.frame_set(f)
    phase=phase_at(f)
    if cut_ids and (f in (1,250,268,288)):
        for key in cut_ids:
            material=models[key].data.materials[0]
            limit=material.node_tree.nodes["Section limit"].outputs[0].default_value
            if (f<=250 and limit<=1.) or (f==268 and not .1<limit<.95) or (f==288 and abs(limit-.087)>.0001):
                raise ValueError("Section timing mismatch")
    for p in parts:
        body=models[p["id"]]
        # Endpoints are checked directly against the immutable source arrays.
        expected=pose(p,phase)
        if f==1 or f==frames:
            expected=Vector(p["origin"])*.001
        elif f==160:
            expected=(Vector(p["origin"])+Vector(p["travel"]))*0.001
        error=(body.matrix_world.translation-expected).length
        max_error=max(max_error,error)
        if abs(body.matrix_world.to_scale().length-math.sqrt(3))>.000001 or body.matrix_world.to_quaternion().angle>.00001:
            raise ValueError("Mesh orientation changed")
        for corner in boxes[p["id"]]:
            x,y,z=world_to_camera_view(scene,cam,body.matrix_world@corner)
            if not cam.data.clip_start<z<cam.data.clip_end:
                raise ValueError("Clipping plane")
            margin=min(margin,x,y,1-x,1-y)
    if 129<=f<=190:
        outline=scene.objects[spot_name].matrix_world.translation
        target=models[target_id].matrix_world.translation
        diff=world_to_camera_view(scene,cam,outline)-world_to_camera_view(scene,cam,target)
        point_error=max(point_error,abs(diff.x),abs(diff.y))
if margin<.026 or max_error>1.e-6 or point_error>.0001:
    raise ValueError("Motion tolerance %f %f %f"%(margin,max_error,point_error))
renders = {}
if mode=="review":
    renders={"establish":18,"exploded":156,"return":222,"hero":288}
elif mode=="frame":
    renders={"hero":288}
if renders:
    stage("render")
    scene.render.resolution_percentage=50 if mode=="review" else 100
    scene.cycles.samples=4 if mode=="review" else 12
    scene.render.threads_mode="FIXED"
    scene.render.threads=2
    for name,f in renders.items():
        scene.frame_set(f)
        scene.render.filepath=str(job/(name+".png"))
        bpy.ops.render.render(write_still=True)
with (job/"motion.json").open("x",encoding="utf-8") as out:
    json.dump(dict(version=bpy.app.version_string,source=fingerprint,frames=frames,fps=fps,
        count=len(models),mode=mode,sections=cut_ids,units="mm",maxErrorMm=max_error*1000.,minMargin=margin,
        callout=target_id,calloutError=point_error,renders=renders),out,allow_nan=False)
