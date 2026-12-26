import math
import os
import bpy
import bmesh
from mathutils import Vector, Matrix

TEX_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Textures"
EXPORT_VEHICLE_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Vehicles"
EXPORT_ROAD_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Road"
RENDER_DIR = r"c:\Users\PC\Desktop\oyun\Screenshots\Blender"
for d in (EXPORT_VEHICLE_DIR, EXPORT_ROAD_DIR, RENDER_DIR):
    os.makedirs(d, exist_ok=True)


def get_col(name):
    col = bpy.data.collections.get(name)
    if col is None:
        col = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(col)
    return col


def link_to_col(obj, col_name):
    col = get_col(col_name)
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    col.objects.link(obj)


def make_mat(name, base_color=(0.8, 0.8, 0.8, 1.0), metallic=0.0, roughness=0.5,
             coat=0.0, coat_rough=0.04, emission=None, emission_strength=0.0,
             base_tex=None, normal_tex=None, rough_tex=None):
    mat = bpy.data.materials.get(name)
    if mat is not None:
        bpy.data.materials.remove(mat, do_unlink=True)
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = base_color
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = coat
        bsdf.inputs["Coat Roughness"].default_value = coat_rough
    if emission is not None and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = emission
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    nt = mat.node_tree
    if base_tex:
        p = os.path.join(TEX_DIR, base_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "sRGB"
            n = nt.nodes.new("ShaderNodeTexImage")
            n.image = img
            nt.links.new(n.outputs["Color"], bsdf.inputs["Base Color"])
    if rough_tex:
        p = os.path.join(TEX_DIR, rough_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "Non-Color"
            n = nt.nodes.new("ShaderNodeTexImage")
            n.image = img
            nt.links.new(n.outputs["Color"], bsdf.inputs["Roughness"])
    if normal_tex:
        p = os.path.join(TEX_DIR, normal_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "Non-Color"
            tn = nt.nodes.new("ShaderNodeTexImage")
            tn.image = img
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nm.inputs["Strength"].default_value = 0.85
            nt.links.new(tn.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def box_uv(obj, scale=0.65):
    me = obj.data
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")
    uv = me.uv_layers.active.data
    for poly in me.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            v = me.vertices[me.loops[li].vertex_index].co
            if az >= ax and az >= ay:
                uv[li].uv = (v.x * scale, v.y * scale)
            elif ax >= ay:
                uv[li].uv = (v.y * scale, v.z * scale)
            else:
                uv[li].uv = (v.x * scale, v.z * scale)


def apply_modifiers_to_mesh(obj, new_name=None):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev)
    if new_name:
        me.name = new_name
    old = obj.data
    obj.modifiers.clear()
    obj.data = me
    bpy.data.meshes.remove(old)
    me.polygons.foreach_set("use_smooth", [False] * len(me.polygons))
    me.update()


def set_sharp_smooth(obj, angle_deg=38.0):
    me = obj.data
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    me.update()
    mod = obj.modifiers.new("EdgeSplit", "EDGE_SPLIT")
    mod.split_angle = math.radians(angle_deg)
    mod.use_edge_angle = True
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    new_me = bpy.data.meshes.new_from_object(ev)
    new_me.name = me.name
    old = obj.data
    obj.modifiers.clear()
    obj.data = new_me
    bpy.data.meshes.remove(old)


def create_lod_copy(src_obj, lod_name, ratio, col_name):
    dup = src_obj.copy()
    dup.data = src_obj.data.copy()
    dup.name = lod_name
    dup.data.name = lod_name
    link_to_col(dup, col_name)
    mod = dup.modifiers.new("Decimate", "DECIMATE")
    mod.ratio = ratio
    dg = bpy.context.evaluated_depsgraph_get()
    ev = dup.evaluated_get(dg)
    new_me = bpy.data.meshes.new_from_object(ev)
    new_me.name = lod_name
    old = dup.data
    dup.modifiers.clear()
    dup.data = new_me
    bpy.data.meshes.remove(old)
    return dup


def export_fbx_objects(objs, filepath):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.hide_viewport = False
        o.select_set(True)
    win = bpy.context.window or (bpy.data.window_managers[0].windows[0] if bpy.data.window_managers and bpy.data.window_managers[0].windows else None)
    override = {"selected_objects": list(objs), "active_object": objs[0]}
    if win is not None:
        override["window"] = win
        override["screen"] = win.screen
    with bpy.context.temp_override(**override):
        bpy.ops.export_scene.fbx(
            filepath=filepath,
            use_selection=True,
            apply_scale_options="FBX_SCALE_ALL",
            axis_forward="-Z",
            axis_up="Y",
            mesh_smooth_type="FACE",
            use_mesh_modifiers=True,
            add_leaf_bones=False,
            bake_space_transform=True,
        )
    print("Exported:", os.path.basename(filepath))


def _bool_diff(target, cutter, solver="EXACT"):
    mod = target.modifiers.new("BoolCut", "BOOLEAN")
    mod.operation = "DIFFERENCE"
    mod.solver = solver
    mod.object = cutter
    dg = bpy.context.evaluated_depsgraph_get()
    ev = target.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev)
    me.name = target.data.name
    old = target.data
    target.modifiers.clear()
    target.data = me
    bpy.data.meshes.remove(old)


def _make_part(name, bm, mat, col_name="VEHICLES", bevel_w=0.0, bevel_segs=2):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name, me)
    obj.data.materials.append(mat)
    link_to_col(obj, col_name)
    if bevel_w > 0.0:
        bev = obj.modifiers.new("Bevel", "BEVEL")
        bev.width = bevel_w
        bev.segments = bevel_segs
        bev.limit_method = "ANGLE"
        bev.angle_limit = math.radians(32.0)
        apply_modifiers_to_mesh(obj, name)
    return obj


def build_wheel_mesh(name, radius=0.36, width=0.31, col_name="VEHICLES"):
    bm = bmesh.new()
    segs = 36
    hw = width * 0.5
    rim_r = radius * 0.69

    # Detailed low-profile tire cross-section
    t_prof = [
        (-hw * 0.88, rim_r * 0.99),
        (-hw * 1.00, rim_r + (radius - rim_r) * 0.34),
        (-hw * 0.96, radius * 0.955),
        (-hw * 0.80, radius),
        (hw * 0.80, radius),
        (hw * 0.96, radius * 0.955),
        (hw * 1.00, rim_r + (radius - rim_r) * 0.34),
        (hw * 0.88, rim_r * 0.99),
    ]
    rings = [[bm.verts.new((x, math.cos(s * math.tau / segs) * r, math.sin(s * math.tau / segs) * r)) for s in range(segs)] for x, r in t_prof]
    for i in range(len(rings)):
        r0, r1 = rings[i], rings[(i + 1) % len(rings)]
        for s in range(segs):
            sn = (s + 1) % segs
            bm.faces.new((r0[s], r0[sn], r1[sn], r1[s])).material_index = 0

    # Deep concave metallic barrel
    r_prof = [
        (-hw * 0.82, rim_r * 0.88),
        (-hw * 0.82, rim_r * 1.01),
        (hw * 0.88, rim_r * 1.01),
        (hw * 0.88, rim_r * 0.92),
        (hw * 0.72, rim_r * 0.88),
        (-hw * 0.58, rim_r * 0.86),
    ]
    rr = [[bm.verts.new((x, math.cos(s * math.tau / segs) * r, math.sin(s * math.tau / segs) * r)) for s in range(segs)] for x, r in r_prof]
    for i in range(len(rr) - 1):
        for s in range(segs):
            sn = (s + 1) % segs
            bm.faces.new((rr[i][s], rr[i][sn], rr[i + 1][sn], rr[i + 1][s])).material_index = 1

    # Center lock hub + apex orange cap ring
    hub = bmesh.ops.create_cone(bm, cap_ends=True, segments=18, radius1=rim_r * 0.24, radius2=rim_r * 0.19, depth=width * 0.32,
                                matrix=Matrix.Translation((hw * 0.28, 0, 0)) @ Matrix.Rotation(math.pi * 0.5, 4, "Y"))
    for v in hub["verts"]:
        for f in v.link_faces:
            f.material_index = 1
    nut = bmesh.ops.create_cone(bm, cap_ends=True, segments=12, radius1=rim_r * 0.12, radius2=rim_r * 0.10, depth=0.06,
                                matrix=Matrix.Translation((hw * 0.52, 0, 0)) @ Matrix.Rotation(math.pi * 0.5, 4, "Y"))
    for v in nut["verts"]:
        for f in v.link_faces:
            f.material_index = 3

    # 5 crisp forged twin Y-spokes
    for pair in range(5):
        base_ang = pair * math.tau / 5.0
        for side in (-1, 1):
            p_in = Vector((hw * 0.36, math.cos(base_ang + side * 0.10) * rim_r * 0.19, math.sin(base_ang + side * 0.10) * rim_r * 0.19))
            p_out = Vector((hw * 0.82, math.cos(base_ang + side * 0.27) * rim_r * 0.94, math.sin(base_ang + side * 0.27) * rim_r * 0.94))
            d = p_out - p_in
            rot = d.normalized().to_track_quat("X", "Z").to_matrix().to_4x4()
            ret = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((p_in + p_out) * 0.5) @ rot @ Matrix.Diagonal((d.length, 0.030, 0.022, 1.0)))
            for v in ret["verts"]:
                for f in v.link_faces:
                    f.material_index = 1

    # Ventilated brake disc + orange caliper block
    disc = bmesh.ops.create_cone(bm, cap_ends=True, segments=28, radius1=rim_r * 0.77, radius2=rim_r * 0.77, depth=0.034,
                                 matrix=Matrix.Translation((hw * 0.08, 0, 0)) @ Matrix.Rotation(math.pi * 0.5, 4, "Y"))
    for v in disc["verts"]:
        for f in v.link_faces:
            f.material_index = 2
    cal = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((hw * 0.16, -rim_r * 0.55, 0.04)) @ Matrix.Diagonal((0.10, 0.16, 0.22, 1.0)))
    for v in cal["verts"]:
        for f in v.link_faces:
            f.material_index = 3

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name, me)
    for mn in ("MAT_Araba_Lastik", "MAT_Araba_Jant", "MAT_Araba_Fren", "MAT_Araba_Kaliper"):
        obj.data.materials.append(bpy.data.materials[mn])
    link_to_col(obj, col_name)
    set_sharp_smooth(obj, 42.0)
    box_uv(obj, 2.0)
    return obj


def build_supercar_v2():
    """Sharp sculpted mid-engine exotic supercar with TRUE boolean wheel arches, recessed LED pockets, flush glass & intake."""
    m_paint = make_mat("MAT_Araba_Boya", (0.85, 0.16, 0.065, 1.0), metallic=0.66, roughness=0.14, coat=1.0, coat_rough=0.03)
    m_carbon = make_mat("MAT_Araba_Karbon", (0.045, 0.050, 0.058, 1.0), metallic=0.22, roughness=0.34, coat=0.5)
    m_glass = make_mat("MAT_Araba_Cam", (0.025, 0.042, 0.068, 1.0), metallic=0.90, roughness=0.05, coat=1.0)
    m_rim = make_mat("MAT_Araba_Jant", (0.76, 0.78, 0.82, 1.0), metallic=0.96, roughness=0.17)
    m_tire = make_mat("MAT_Araba_Lastik", (0.048, 0.050, 0.056, 1.0), roughness=0.86)
    m_brake = make_mat("MAT_Araba_Fren", (0.52, 0.54, 0.58, 1.0), metallic=0.90, roughness=0.30)
    m_caliper = make_mat("MAT_Araba_Kaliper", (0.95, 0.36, 0.08, 1.0), metallic=0.35, roughness=0.26, coat=0.8)
    m_head = make_mat("MAT_Araba_Far_On", (1.0, 0.96, 0.88, 1.0), roughness=0.08,
                      emission=(1.0, 0.95, 0.82, 1.0), emission_strength=9.0)
    m_tail = make_mat("MAT_Araba_Far_Stop", (0.92, 0.06, 0.04, 1.0), roughness=0.12,
                      emission=(1.0, 0.06, 0.03, 1.0), emission_strength=7.5)

    # 1. Sculpted lower chassis tub (full width, clean wedge profile, zero blobby subsurf!)
    # (y, half_w_bottom, half_w_fender, half_w_deck, z_bot, z_belt, z_deck_center)
    hull_stations = [
        (-2.26, 0.88, 0.94, 0.84, 0.22, 0.74, 0.76),
        (-2.02, 0.99, 1.06, 0.93, 0.14, 0.80, 0.84),
        (-1.66, 1.03, 1.11, 0.96, 0.13, 0.88, 0.90),
        (-1.35, 1.04, 1.12, 0.96, 0.13, 0.92, 0.91),
        (-0.98, 0.99, 1.06, 0.88, 0.12, 0.86, 0.87),
        (-0.52, 0.91, 0.95, 0.80, 0.12, 0.78, 0.80),  # pinched waist
        (0.05,  0.91, 0.96, 0.82, 0.12, 0.76, 0.78),
        (0.65,  0.94, 1.00, 0.85, 0.12, 0.76, 0.75),
        (1.05,  0.99, 1.05, 0.88, 0.12, 0.80, 0.70),  # front fender crest
        (1.35,  1.00, 1.07, 0.88, 0.12, 0.81, 0.66),
        (1.68,  0.97, 1.03, 0.83, 0.13, 0.70, 0.56),
        (2.04,  0.88, 0.91, 0.72, 0.14, 0.52, 0.44),
        (2.28,  0.70, 0.72, 0.58, 0.17, 0.37, 0.35),
    ]
    bm = bmesh.new()
    rings = []
    for y, wb, wf, wd, zb, zbl, zdc in hull_stations:
        pts = [
            (-wb, y, zb), (-wf, y, zb + 0.16), (-wf * 0.99, y, zbl - 0.10), (-wd, y, zbl),
            (-wd * 0.52, y, zbl * 0.45 + zdc * 0.55), (0.0, y, zdc),
            (wd * 0.52, y, zbl * 0.45 + zdc * 0.55), (wd, y, zbl),
            (wf * 0.99, y, zbl - 0.10), (wf, y, zb + 0.16), (wb, y, zb),
        ]
        rings.append([bm.verts.new(p) for p in pts])
    n = len(rings[0])
    for i in range(len(rings) - 1):
        for j in range(n):
            jn = (j + 1) % n
            bm.faces.new((rings[i][j], rings[i + 1][j], rings[i + 1][jn], rings[i][jn])).material_index = 0
    # Cap rear & front cleanly
    bm.faces.new(list(reversed(rings[0]))).material_index = 0
    bm.faces.new(rings[-1]).material_index = 0
    hull = _make_part("SM_Araba_Hull_Temp", bm, m_paint, bevel_w=0.028, bevel_segs=2)
    hull.data.materials.append(m_carbon)

    # Boolean-cut crisp deep wheel arches (radius 0.41m!) + dark inner liners
    for wy in (1.35, -1.35):
        for sx in (-1.0, 1.0):
            cbm = bmesh.new()
            bmesh.ops.create_cone(cbm, cap_ends=True, segments=32, radius1=0.415, radius2=0.415, depth=0.58,
                                  matrix=Matrix.Translation((sx * 0.94, wy, 0.36)) @ Matrix.Rotation(math.pi * 0.5, 4, "Y"))
            cutter = _make_part("ArchCut", cbm, m_carbon)
            _bool_diff(hull, cutter, solver="EXACT")
            bpy.data.objects.remove(cutter, do_unlink=True)

    # Boolean-cut crisp side door aero intake scallops behind front doors
    for sx in (-1.0, 1.0):
        ibm = bmesh.new()
        bmesh.ops.create_cube(ibm, size=1.0,
                              matrix=Matrix.Translation((sx * 1.02, -0.58, 0.50)) @ Matrix.Rotation(sx * 0.24, 4, "Z") @ Matrix.Diagonal((0.36, 0.72, 0.38, 1.0)))
        ic = _make_part("IntakeCut", ibm, m_carbon)
        _bool_diff(hull, ic, solver="EXACT")
        bpy.data.objects.remove(ic, do_unlink=True)

    # Boolean-cut recessed angular headlight pockets on front sloped nose
    for sx in (-1.0, 1.0):
        pbm = bmesh.new()
        bmesh.ops.create_cube(pbm, size=1.0,
                              matrix=Matrix.Translation((sx * 0.66, 1.98, 0.56)) @ Matrix.Rotation(-0.32, 4, "X") @ Matrix.Rotation(sx * -0.24, 4, "Z") @ Matrix.Diagonal((0.40, 0.32, 0.14, 1.0)))
        pc = _make_part("LampCut", pbm, m_carbon)
        _bool_diff(hull, pc, solver="EXACT")
        bpy.data.objects.remove(pc, do_unlink=True)

    # 2. Inner dark wheel-well backing drums (tucked well inside 0.65m so zero poking!) + intake carbon blades
    cbm = bmesh.new()
    for wy in (1.35, -1.35):
        for sx in (-1.0, 1.0):
            # Inner backing disc behind wheel
            bmesh.ops.create_cone(cbm, cap_ends=True, segments=20, radius1=0.40, radius2=0.40, depth=0.06,
                                  matrix=Matrix.Translation((sx * 0.64, wy, 0.36)) @ Matrix.Rotation(math.pi * 0.5, 4, "Y"))
    # Front aggressive carbon splitter + side end-fins
    bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((0.0, 2.20, 0.125)) @ Matrix.Diagonal((1.96, 0.42, 0.042, 1.0)))
    for sx in (-1.0, 1.0):
        bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((sx * 0.96, 2.12, 0.18)) @ Matrix.Diagonal((0.03, 0.28, 0.14, 1.0)))
        # Side skirt blades
        bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((sx * 0.98, 0.0, 0.125)) @ Matrix.Diagonal((0.18, 1.88, 0.055, 1.0)))
        # Vertical aero fin inside side air intake
        bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((sx * 0.93, -0.58, 0.50)) @ Matrix.Rotation(sx * 0.20, 4, "Z") @ Matrix.Diagonal((0.06, 0.44, 0.34, 1.0)))
        # Dark recessed headlight housing floor + upper eyebrow
        bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((sx * 0.66, 1.94, 0.51)) @ Matrix.Rotation(-0.30, 4, "X") @ Matrix.Rotation(sx * -0.24, 4, "Z") @ Matrix.Diagonal((0.36, 0.24, 0.05, 1.0)))
    # Front hood recessed aero vent channel (flush with hood slope)
    bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((0.0, 1.56, 0.595)) @ Matrix.Rotation(-0.24, 4, "X") @ Matrix.Diagonal((0.68, 0.44, 0.025, 1.0)))
    # Rear dark grille cavity + quad-fin diffuser
    bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((0.0, -2.26, 0.52)) @ Matrix.Diagonal((1.78, 0.08, 0.36, 1.0)))
    bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((0.0, -2.18, 0.21)) @ Matrix.Rotation(-0.18, 4, "X") @ Matrix.Diagonal((1.80, 0.34, 0.18, 1.0)))
    for fx in (-0.72, -0.42, -0.14, 0.14, 0.42, 0.72):
        bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((fx, -2.28, 0.19)) @ Matrix.Diagonal((0.025, 0.24, 0.20, 1.0)))
    # Engine bay slatted louvers behind cabin
    for ly in (-1.05, -1.25, -1.45, -1.65, -1.85):
        bmesh.ops.create_cube(cbm, size=1.0, matrix=Matrix.Translation((0.0, ly, 0.90)) @ Matrix.Rotation(0.28, 4, "X") @ Matrix.Diagonal((0.88, 0.12, 0.032, 1.0)))
    carbon_obj = _make_part("CarbonTrim", cbm, m_carbon)

    # Quad metallic exhaust tips
    ebm = bmesh.new()
    for ex in (-0.42, -0.26, 0.26, 0.42):
        bmesh.ops.create_cone(ebm, cap_ends=True, segments=16, radius1=0.052, radius2=0.052, depth=0.16,
                              matrix=Matrix.Translation((ex, -2.31, 0.38)) @ Matrix.Rotation(math.pi * 0.5, 4, "X"))
    exhaust_obj = _make_part("Exhaust", ebm, m_rim)

    # 3. Sculpted wraparound teardrop cockpit greenhouse + A-pillars + painted roof panel + mirrors
    gbm = bmesh.new()
    g_stations = [
        (-1.12, 0.62, 0.50, 0.84, 0.94),
        (-0.62, 0.72, 0.58, 0.81, 1.12),
        (-0.08, 0.73, 0.56, 0.78, 1.16),
        (0.42,  0.74, 0.58, 0.76, 1.10),
        (0.96,  0.74, 0.64, 0.71, 0.77),
    ]
    grings = []
    for y, wb, wt, zb, zt in g_stations:
        grings.append([gbm.verts.new(p) for p in [(-wb, y, zb), (-wt, y, zt), (0.0, y, zt + 0.03), (wt, y, zt), (wb, y, zb)]])
    for i in range(len(grings) - 1):
        for j in range(4):
            f = gbm.faces.new((grings[i][j], grings[i + 1][j], grings[i + 1][j + 1], grings[i][j + 1]))
            f.material_index = 0
    gbm.faces.new(list(reversed(grings[0]))).material_index = 0
    gbm.faces.new(grings[-1]).material_index = 0
    glass_obj = _make_part("Greenhouse", gbm, m_glass, bevel_w=0.015, bevel_segs=2)

    # Flush painted roof cap + sleek side mirrors + integrated rear haunch buttresses
    rbm = bmesh.new()
    bmesh.ops.create_cube(rbm, size=1.0, matrix=Matrix.Translation((0.0, -0.05, 1.145)) @ Matrix.Diagonal((1.00, 0.84, 0.045, 1.0)))
    for sx in (-1.0, 1.0):
        bmesh.ops.create_cube(rbm, size=1.0, matrix=Matrix.Translation((sx * 1.02, 0.44, 0.85)) @ Matrix.Rotation(sx * -0.16, 4, "Z") @ Matrix.Diagonal((0.18, 0.11, 0.062, 1.0)))
        # Integrated buttress sloping tightly from roof shoulder into rear deck
        p0 = Vector((sx * 0.56, -0.45, 1.11))
        p1 = Vector((sx * 0.78, -1.72, 0.87))
        bd = p1 - p0
        brot = bd.normalized().to_track_quat("Y", "Z").to_matrix().to_4x4()
        bmesh.ops.create_cube(rbm, size=1.0, matrix=Matrix.Translation((p0 + p1) * 0.5) @ brot @ Matrix.Diagonal((0.12, bd.length, 0.11, 1.0)))
    roof_obj = _make_part("RoofAndMirrors", rbm, m_paint, bevel_w=0.015, bevel_segs=2)

    # Join static body pieces into SM_Araba_Super_01_LOD0 (keeping separate material slots!)
    bpy.ops.object.select_all(action="DESELECT")
    parts = [hull, carbon_obj, glass_obj, roof_obj, exhaust_obj]
    for p in parts:
        p.select_set(True)
    with bpy.context.temp_override(selected_objects=parts, active_object=hull):
        bpy.ops.object.join()
    car_obj = hull
    car_obj.name = "SM_Araba_Super_01_LOD0"
    car_obj.data.name = "SM_Araba_Super_01_LOD0"
    set_sharp_smooth(car_obj, 36.0)
    box_uv(car_obj, 0.60)

    # Separate flush LED headlight blades tucked inside the cut pockets!
    hbm = bmesh.new()
    for sx in (-1.0, 1.0):
        bmesh.ops.create_cube(hbm, size=1.0,
                              matrix=Matrix.Translation((sx * 0.66, 1.94, 0.545)) @ Matrix.Rotation(-0.30, 4, "X") @ Matrix.Rotation(sx * -0.24, 4, "Z") @ Matrix.Diagonal((0.28, 0.065, 0.022, 1.0)))
        bmesh.ops.create_cube(hbm, size=1.0,
                              matrix=Matrix.Translation((sx * 0.72, 2.01, 0.505)) @ Matrix.Rotation(-0.28, 4, "X") @ Matrix.Rotation(sx * -0.26, 4, "Z") @ Matrix.Diagonal((0.20, 0.04, 0.016, 1.0)))
    head_obj = _make_part("SM_Araba_Far_On", hbm, m_head)

    # Razor full-width LED tail light bar (cleanly proud of rear black grille)
    tbm = bmesh.new()
    bmesh.ops.create_cube(tbm, size=1.0, matrix=Matrix.Translation((0.0, -2.315, 0.685)) @ Matrix.Diagonal((1.72, 0.045, 0.042, 1.0)))
    for sx in (-1.0, 1.0):
        bmesh.ops.create_cube(tbm, size=1.0, matrix=Matrix.Translation((sx * 0.84, -2.30, 0.635)) @ Matrix.Diagonal((0.09, 0.06, 0.13, 1.0)))
    tail_obj = _make_part("SM_Araba_Far_Stop", tbm, m_tail)

    # 3 distinct aero kits
    def make_wing(wname, width, chord, height_z, y_pos, end_h, extra_chin=False):
        wbm = bmesh.new()
        bmesh.ops.create_cube(wbm, size=1.0, matrix=Matrix.Translation((0.0, y_pos, height_z)) @ Matrix.Rotation(-0.13, 4, "X") @ Matrix.Diagonal((width, chord, 0.038, 1.0)))
        for sx in (-0.38, 0.38):
            bmesh.ops.create_cube(wbm, size=1.0, matrix=Matrix.Translation((sx, y_pos + 0.05, (height_z + 0.80) * 0.5)) @ Matrix.Rotation(0.28, 4, "X") @ Matrix.Diagonal((0.042, 0.14, height_z - 0.78, 1.0)))
        for sx in (-width * 0.5, width * 0.5):
            bmesh.ops.create_cube(wbm, size=1.0, matrix=Matrix.Translation((sx, y_pos, height_z - 0.01)) @ Matrix.Diagonal((0.024, chord * 1.45, end_h, 1.0)))
        if extra_chin:
            bmesh.ops.create_cube(wbm, size=1.0, matrix=Matrix.Translation((0.0, 2.27, 0.15)) @ Matrix.Diagonal((1.84, 0.18, 0.048, 1.0)))
        wo = _make_part(wname, wbm, m_carbon)
        box_uv(wo, 1.0)
        return wo

    wing_gt = make_wing("SM_Araba_Aero_GT", 1.72, 0.24, 1.02, -2.14, 0.14, False)
    wing_vektor = make_wing("SM_Araba_Aero_Vektor", 2.04, 0.34, 1.18, -2.22, 0.24, True)
    wing_kuzey = make_wing("SM_Araba_Aero_Kuzey", 1.62, 0.20, 0.96, -2.10, 0.12, True)

    wheel_obj = build_wheel_mesh("SM_Araba_Teker_01", radius=0.36, width=0.31)
    preview_wheels = []
    for wn, pos, flip_z in (
        ("FL_Prev", (-0.88, 1.35, 0.36), True),
        ("FR_Prev", (0.88, 1.35, 0.36), False),
        ("RL_Prev", (-0.90, -1.35, 0.36), True),
        ("RR_Prev", (0.90, -1.35, 0.36), False),
    ):
        w = wheel_obj.copy()
        w.name = wn
        w.location = pos
        if flip_z:
            w.rotation_euler = (0.0, 0.0, math.pi)
        link_to_col(w, "VEHICLES")
        preview_wheels.append(w)

    wing_vektor.hide_render = wing_vektor.hide_viewport = True
    wing_kuzey.hide_render = wing_kuzey.hide_viewport = True
    wheel_obj.hide_render = wheel_obj.hide_viewport = True

    lod1 = create_lod_copy(car_obj, "SM_Araba_Super_01_LOD1", 0.55, "VEHICLES")
    lod2 = create_lod_copy(car_obj, "SM_Araba_Super_01_LOD2", 0.28, "VEHICLES")
    lod1.hide_render = lod1.hide_viewport = True
    lod2.hide_render = lod2.hide_viewport = True
    print(f"Car v2 LOD0 polys={len(car_obj.data.polygons)}, LOD1={len(lod1.data.polygons)}, LOD2={len(lod2.data.polygons)}")
    return car_obj, lod1, lod2, wing_gt, wing_vektor, wing_kuzey, head_obj, tail_obj, wheel_obj, preview_wheels


def build_road_module(name, arc_angle_deg=0.0, length=24.0, width=14.0, turn_dir=1):
    m_road = bpy.data.materials.get("MAT_Asfalt_Otoban") or make_mat(
        "MAT_Asfalt_Otoban", (0.2, 0.2, 0.22, 1.0), roughness=0.78,
        base_tex="TEX_Asfalt_Base.png", normal_tex="TEX_Asfalt_Normal.png", rough_tex="TEX_Asfalt_Rough.png"
    )
    m_curb = bpy.data.materials.get("MAT_Beton_Bordur") or make_mat("MAT_Beton_Bordur", (0.58, 0.59, 0.60, 1.0), roughness=0.82)
    m_rail = bpy.data.materials.get("MAT_Bariyer_Celik") or make_mat("MAT_Bariyer_Celik", (0.64, 0.67, 0.70, 1.0), metallic=0.85, roughness=0.38)
    m_refl = bpy.data.materials.get("MAT_Reflektor_Turuncu") or make_mat(
        "MAT_Reflektor_Turuncu", (0.95, 0.42, 0.14, 1.0), roughness=0.2,
        emission=(0.95, 0.42, 0.14, 1.0), emission_strength=2.2
    )

    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    steps = 16 if abs(arc_angle_deg) > 0.1 else 6
    hw, curb_w, curb_h = width * 0.5, 0.55, 0.22
    rail_off = hw + curb_w * 0.55
    ang_rad = math.radians(abs(arc_angle_deg)) if abs(arc_angle_deg) > 0.1 else 0.0
    radius = (length / ang_rad) if ang_rad > 0.0 else 0.0

    def frame(t):
        if ang_rad > 0.0:
            th = t * ang_rad
            x = turn_dir * radius * (1.0 - math.cos(th))
            y = radius * math.sin(th)
            fwd = Vector((turn_dir * math.sin(th), math.cos(th), 0.0)).normalized()
        else:
            x, y = 0.0, t * length
            fwd = Vector((0.0, 1.0, 0.0))
        return Vector((x, y, 0.0)), fwd, Vector((fwd.y, -fwd.x, 0.0)).normalized()

    prev = None
    dist_acc = 0.0
    last_pos = None
    for i in range(steps + 1):
        pos, fwd, right = frame(i / steps)
        if last_pos is not None:
            dist_acc += (pos - last_pos).length
        last_pos = pos
        vuv = dist_acc / 12.0
        pts = [
            (pos - right * (hw + curb_w) + Vector((0, 0, -0.35)), 0.0),
            (pos - right * (hw + curb_w) + Vector((0, 0, curb_h)), 0.0),
            (pos - right * hw + Vector((0, 0, curb_h)), 0.02),
            (pos - right * hw, 0.0),
            (pos + right * hw, 1.0),
            (pos + right * hw + Vector((0, 0, curb_h)), 0.98),
            (pos + right * (hw + curb_w) + Vector((0, 0, curb_h)), 1.0),
            (pos + right * (hw + curb_w) + Vector((0, 0, -0.35)), 1.0),
        ]
        vs = [bm.verts.new(p) for p, _ in pts]
        if prev is not None:
            pv, pvuv = prev
            for k in range(len(vs) - 1):
                f = bm.faces.new((pv[k], vs[k], vs[k + 1], pv[k + 1]))
                f.material_index = 0 if k == 3 else 1
                u0, u1 = pts[k][1], pts[k + 1][1]
                for lp, uvc in zip(f.loops, ((u0, pvuv), (u0, vuv), (u1, vuv), (u1, pvuv))):
                    lp[uv].uv = uvc
        prev = (vs, vuv)
        if i % 2 == 0:
            rot = fwd.to_track_quat("Y", "Z").to_matrix().to_4x4()
            for side in (-1, 1):
                pr = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation(pos + right * (side * rail_off) + Vector((0, 0, curb_h + 0.42))) @ rot @ Matrix.Diagonal((0.10, 0.14, 0.84, 1.0)))
                for v in pr["verts"]:
                    for f in v.link_faces:
                        f.material_index = 2
                rr = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation(pos + right * (side * (rail_off - side * 0.08)) + Vector((0, 0, curb_h + 0.72))) @ rot @ Matrix.Diagonal((0.04, 0.08, 0.14, 1.0)))
                for v in rr["verts"]:
                    for f in v.link_faces:
                        f.material_index = 3

    for side in (-1, 1):
        pb = None
        for i in range(steps + 1):
            pos, fwd, right = frame(i / steps)
            bc = pos + right * (side * (rail_off - side * 0.09)) + Vector((0, 0, curb_h + 0.62))
            ring = [
                bm.verts.new(bc + Vector((0, 0, -0.17))),
                bm.verts.new(bc + right * (side * -0.06) + Vector((0, 0, -0.06))),
                bm.verts.new(bc + right * (side * 0.02)),
                bm.verts.new(bc + right * (side * -0.06) + Vector((0, 0, 0.06))),
                bm.verts.new(bc + Vector((0, 0, 0.17))),
            ]
            if pb is not None:
                for k in range(4):
                    bm.faces.new((pb[k], ring[k], ring[k + 1], pb[k + 1])).material_index = 2
            pb = ring

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name + "_LOD0")
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name + "_LOD0", me)
    for m in (m_road, m_curb, m_rail, m_refl):
        obj.data.materials.append(m)
    link_to_col(obj, "ROAD")
    l1 = create_lod_copy(obj, name + "_LOD1", 0.55, "ROAD")
    l2 = create_lod_copy(obj, name + "_LOD2", 0.30, "ROAD")
    l1.hide_render = l1.hide_viewport = True
    l2.hide_render = l2.hide_viewport = True
    return obj, l1, l2


def render_cam(path, loc, target, lens=45.0):
    cam = bpy.context.scene.camera
    if cam is None:
        cd = bpy.data.cameras.new("StudioCam")
        cam = bpy.data.objects.new("StudioCam", cd)
        link_to_col(cam, "STUDIO")
        bpy.context.scene.camera = cam
    cam.data.lens = lens
    cam.location = Vector(loc)
    cam.rotation_euler = (Vector(target) - cam.location).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.render.resolution_x = 1280
    bpy.context.scene.render.resolution_y = 720
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def run_all():
    bpy.ops.wm.read_homefile(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    for eng in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            scene.render.engine = eng
            break
        except Exception:
            pass

    car_obj, lod1, lod2, wing_gt, wing_vektor, wing_kuzey, head_obj, tail_obj, wheel_obj, prev_wheels = build_supercar_v2()

    # Studio backdrop & crisp 3-point sunlit lighting
    world = bpy.context.scene.world or bpy.data.worlds.new("World")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.48, 0.62, 0.78, 1.0)
        bg.inputs["Strength"].default_value = 0.75

    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=50.0)
    gme = bpy.data.meshes.new("StudioFloor")
    bm.to_mesh(gme)
    bm.free()
    gobj = bpy.data.objects.new("StudioFloor", gme)
    gobj.data.materials.append(make_mat("MAT_StudioFloor", (0.20, 0.22, 0.25, 1.0), roughness=0.62))
    link_to_col(gobj, "STUDIO")

    sd = bpy.data.lights.new("KeySun", type="SUN")
    sd.energy = 4.5
    sd.color = (1.0, 0.94, 0.85)
    sun = bpy.data.objects.new("KeySun", sd)
    sun.rotation_euler = (math.radians(46), math.radians(16), math.radians(130))
    link_to_col(sun, "STUDIO")

    fd = bpy.data.lights.new("RimFill", type="AREA")
    fd.energy = 320.0
    fd.size = 6.0
    fd.color = (0.76, 0.88, 1.0)
    fill = bpy.data.objects.new("RimFill", fd)
    fill.location = (-5.5, -4.5, 3.8)
    fill.rotation_euler = (Vector((0, 0, 0.6)) - fill.location).to_track_quat("-Z", "Y").to_euler()
    link_to_col(fill, "STUDIO")

    # Render front-3/4 AND rear-3/4 beauty shots!
    render_cam(os.path.join(RENDER_DIR, "car_hero_render.png"), (4.5, 4.9, 1.55), (0.0, 0.05, 0.52), 46.0)
    render_cam(os.path.join(RENDER_DIR, "car_rear_render.png"), (-4.4, -5.0, 1.65), (0.0, -0.1, 0.52), 46.0)

    # First 3 modular highway pieces
    r_straight = build_road_module("SM_Yol_Duz_01", 0.0, 24.0, 14.0)
    r_right = build_road_module("SM_Yol_Viraj_Sag_01", 30.0, 34.0, 14.0, 1)
    r_left = build_road_module("SM_Yol_Viraj_Sol_01", 30.0, 34.0, 14.0, -1)

    # Hide car briefly to render roads lineup
    for o in [car_obj, wing_gt, head_obj, tail_obj] + prev_wheels:
        o.hide_render = True
    for grp, ox in ((r_straight, -24.0), (r_right, 0.0), (r_left, 34.0)):
        for o in grp:
            o.location = (ox, 0.0, 0.45)
    render_cam(os.path.join(RENDER_DIR, "roads_group1.png"), (4.0, -28.0, 24.0), (4.0, 14.0, 0.5), 32.0)

    # Export clean FBXs at origin
    export_fbx_objects([car_obj, lod1, lod2, wing_gt, wing_vektor, wing_kuzey, head_obj, tail_obj],
                       os.path.join(EXPORT_VEHICLE_DIR, "SM_Araba_Super_01.fbx"))
    wheel_obj.hide_viewport = False
    wheel_obj.location = (0, 0, 0)
    export_fbx_objects([wheel_obj], os.path.join(EXPORT_VEHICLE_DIR, "SM_Araba_Teker_01.fbx"))
    wheel_obj.hide_viewport = True

    for grp, fn in ((r_straight, "SM_Yol_Duz_01.fbx"), (r_right, "SM_Yol_Viraj_Sag_01.fbx"), (r_left, "SM_Yol_Viraj_Sol_01.fbx")):
        for o in grp:
            o.location = (0, 0, 0)
        export_fbx_objects(list(grp), os.path.join(EXPORT_ROAD_DIR, fn))

    bpy.ops.wm.save_as_mainfile(filepath=r"c:\Users\PC\Desktop\oyun\AgentScripts\group1_car_roads.blend")
    print("Group 1 v2 complete.")


if __name__ == "__main__":
    run_all()
