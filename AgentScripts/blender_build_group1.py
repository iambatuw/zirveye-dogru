import math
import os
import bpy
import bmesh
from mathutils import Vector, Matrix

TEX_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Textures"
EXPORT_VEHICLE_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Vehicles"
EXPORT_ROAD_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Road"
os.makedirs(EXPORT_VEHICLE_DIR, exist_ok=True)
os.makedirs(EXPORT_ROAD_DIR, exist_ok=True)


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
             coat=0.0, coat_rough=0.05, emission=None, emission_strength=0.0,
             base_tex=None, normal_tex=None, rough_tex=None):
    mat = bpy.data.materials.get(name)
    if mat is not None:
        bpy.data.materials.remove(mat, do_unlink=True)
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = base_color
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = coat
        bsdf.inputs["Coat Roughness"].default_value = coat_rough
    if emission is not None and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = emission
        bsdf.inputs["Emission Strength"].default_value = emission_strength

    if base_tex:
        p = os.path.join(TEX_DIR, base_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "sRGB"
            node = nt.nodes.new("ShaderNodeTexImage")
            node.image = img
            nt.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
    if rough_tex:
        p = os.path.join(TEX_DIR, rough_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "Non-Color"
            node = nt.nodes.new("ShaderNodeTexImage")
            node.image = img
            nt.links.new(node.outputs["Color"], bsdf.inputs["Roughness"])
    if normal_tex:
        p = os.path.join(TEX_DIR, normal_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "Non-Color"
            tnode = nt.nodes.new("ShaderNodeTexImage")
            tnode.image = img
            nmap = nt.nodes.new("ShaderNodeNormalMap")
            nmap.inputs["Strength"].default_value = 0.85
            nt.links.new(tnode.outputs["Color"], nmap.inputs["Color"])
            nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def set_smooth_by_angle(mesh, angle_deg=35.0):
    mesh.polygons.foreach_set("use_smooth", [True] * len(mesh.polygons))
    mesh.update()


def box_project_uv(obj, scale=1.0):
    me = obj.data
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")
    uv_layer = me.uv_layers.active.data
    for poly in me.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop_idx in poly.loop_indices:
            v = me.vertices[me.loops[loop_idx].vertex_index].co
            if az >= ax and az >= ay:
                uv_layer[loop_idx].uv = (v.x * scale, v.y * scale)
            elif ax >= ay:
                uv_layer[loop_idx].uv = (v.y * scale, v.z * scale)
            else:
                uv_layer[loop_idx].uv = (v.x * scale, v.z * scale)


def create_lod_copy(src_obj, lod_name, ratio, col_name):
    dup = src_obj.copy()
    dup.data = src_obj.data.copy()
    dup.name = lod_name
    dup.data.name = lod_name
    link_to_col(dup, col_name)
    mod = dup.modifiers.new(name="Decimate", type="DECIMATE")
    mod.ratio = ratio
    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = dup.evaluated_get(depsgraph)
    new_me = bpy.data.meshes.new_from_object(eval_obj)
    new_me.name = lod_name
    old_me = dup.data
    dup.modifiers.clear()
    dup.data = new_me
    bpy.data.meshes.remove(old_me)
    return dup


def build_wheel_mesh(name, radius=0.36, width=0.29, col_name="VEHICLES"):
    """Detailed concave forged Y-spoke wheel + low-profile tire centered at origin, rolling axis = X."""
    bm = bmesh.new()
    segs = 32
    tire_mat_idx = 0
    rim_mat_idx = 1
    disc_mat_idx = 2

    # Tire cross section revolved around X axis
    hw = width * 0.5
    rim_r = radius * 0.68
    tire_profile = [
        (-hw * 0.88, rim_r),
        (-hw * 1.00, rim_r + (radius - rim_r) * 0.35),
        (-hw * 0.96, radius * 0.96),
        (-hw * 0.78, radius),
        (hw * 0.78, radius),
        (hw * 0.96, radius * 0.96),
        (hw * 1.00, rim_r + (radius - rim_r) * 0.35),
        (hw * 0.88, rim_r),
    ]
    rings = []
    for x, r in tire_profile:
        ring = []
        for s in range(segs):
            ang = s * math.tau / segs
            ring.append(bm.verts.new((x, math.cos(ang) * r, math.sin(ang) * r)))
        rings.append(ring)
    for i in range(len(rings)):
        r0 = rings[i]
        r1 = rings[(i + 1) % len(rings)]
        for s in range(segs):
            sn = (s + 1) % segs
            f = bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
            f.material_index = tire_mat_idx

    # Rim outer barrel & concave inner lip
    rim_prof = [
        (-hw * 0.86, rim_r * 0.90),
        (-hw * 0.86, rim_r * 1.02),
        (hw * 0.86, rim_r * 1.02),
        (hw * 0.86, rim_r * 0.92),
        (hw * 0.70, rim_r * 0.88),
        (-hw * 0.60, rim_r * 0.88),
    ]
    rrings = []
    for x, r in rim_prof:
        ring = [bm.verts.new((x, math.cos(s * math.tau / segs) * r, math.sin(s * math.tau / segs) * r)) for s in range(segs)]
        rrings.append(ring)
    for i in range(len(rrings) - 1):
        for s in range(segs):
            sn = (s + 1) % segs
            f = bm.faces.new((rrings[i][s], rrings[i][sn], rrings[i + 1][sn], rrings[i + 1][s]))
            f.material_index = rim_mat_idx

    # Center hub cap + nut
    hub = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=16,
                                radius1=rim_r * 0.25, radius2=rim_r * 0.21, depth=width * 0.42,
                                matrix=Matrix.Rotation(math.pi * 0.5, 4, "Y") @ Matrix.Translation((0, 0, hw * 0.42)))
    for v in hub["verts"]:
        for f in v.link_faces:
            f.material_index = rim_mat_idx

    # 10 concave Y-spokes (5 pairs)
    for pair in range(5):
        base_ang = pair * math.tau / 5.0
        for side in (-1, 1):
            ang_out = base_ang + side * 0.22
            ang_in = base_ang + side * 0.08
            p_in = Vector((hw * 0.44, math.cos(ang_in) * rim_r * 0.20, math.sin(ang_in) * rim_r * 0.20))
            p_out = Vector((hw * 0.82, math.cos(ang_out) * rim_r * 0.94, math.sin(ang_out) * rim_r * 0.94))
            mid = (p_in + p_out) * 0.5
            delta = p_out - p_in
            length = delta.length
            rot = delta.normalized().to_track_quat("X", "Z").to_matrix().to_4x4()
            mat = Matrix.Translation(mid) @ rot @ Matrix.Diagonal((length, 0.032, 0.024, 1.0))
            ret = bmesh.ops.create_cube(bm, size=1.0, matrix=mat)
            for v in ret["verts"]:
                for f in v.link_faces:
                    f.material_index = rim_mat_idx

    # Inner brake disc
    disc = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=24,
                                 radius1=rim_r * 0.78, radius2=rim_r * 0.78, depth=0.035,
                                 matrix=Matrix.Rotation(math.pi * 0.5, 4, "Y") @ Matrix.Translation((0, 0, hw * 0.05)))
    for v in disc["verts"]:
        for f in v.link_faces:
            f.material_index = disc_mat_idx

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    set_smooth_by_angle(me)
    obj = bpy.data.objects.new(name, me)
    link_to_col(obj, col_name)

    obj.data.materials.append(bpy.data.materials["MAT_Araba_Lastik"])
    obj.data.materials.append(bpy.data.materials["MAT_Araba_Jant"])
    obj.data.materials.append(bpy.data.materials["MAT_Araba_Fren"])
    box_project_uv(obj, scale=2.0)
    return obj


def _car_profile_station(y, hw_low, hw_mid, hw_top, z_bot, z_belt, z_top, arch_dip=0.0, crown=0.06):
    """Returns 10 symmetric points for half-cross-section (right side, x>=0, bottom -> side -> roof -> center)."""
    return [
        (0.0, y, z_bot),
        (hw_low * 0.65, y, z_bot),
        (hw_low, y, z_bot + arch_dip * 0.5 + 0.05),
        (hw_mid, y, (z_bot + z_belt) * 0.52 + arch_dip * 0.4),
        (hw_mid * 0.96, y, z_belt + arch_dip * 0.25),
        (hw_top, y, z_belt + 0.05),
        (hw_top * 0.76, y, z_top - crown * 0.35),
        (0.0, y, z_top),
    ]


def build_supercar():
    """Builds SM_Araba_Super_01 (facing Blender +Y, Z-up) with sculpted aero body, arches, glass, diffuser, wing, lights."""
    # Materials
    m_paint = make_mat("MAT_Araba_Boya", (0.85, 0.16, 0.07, 1.0), metallic=0.68, roughness=0.14, coat=1.0, coat_rough=0.04)
    m_carbon = make_mat("MAT_Araba_Karbon", (0.06, 0.065, 0.075, 1.0), metallic=0.25, roughness=0.34, coat=0.6)
    m_glass = make_mat("MAT_Araba_Cam", (0.04, 0.06, 0.09, 1.0), metallic=0.92, roughness=0.06, coat=1.0)
    m_rim = make_mat("MAT_Araba_Jant", (0.76, 0.78, 0.82, 1.0), metallic=0.96, roughness=0.18)
    m_tire = make_mat("MAT_Araba_Lastik", (0.055, 0.058, 0.064, 1.0), metallic=0.0, roughness=0.84)
    m_brake = make_mat("MAT_Araba_Fren", (0.58, 0.59, 0.62, 1.0), metallic=0.88, roughness=0.32)
    m_head = make_mat("MAT_Araba_Far_On", (0.98, 0.96, 0.90, 1.0), roughness=0.1,
                      emission=(1.0, 0.95, 0.82, 1.0), emission_strength=6.0)
    m_tail = make_mat("MAT_Araba_Far_Stop", (0.88, 0.07, 0.05, 1.0), roughness=0.15,
                      emission=(1.0, 0.08, 0.04, 1.0), emission_strength=4.5)
    m_caliper = make_mat("MAT_Araba_Kaliper", (0.92, 0.32, 0.08, 1.0), metallic=0.4, roughness=0.28, coat=0.8)

    # Half-body loft stations from rear (-2.28) to nose (+2.30)
    # (y, hw_low, hw_mid, hw_top, z_bot, z_belt, z_top, arch_flare, crown)
    stations = [
        (-2.26, 0.82, 0.88, 0.62, 0.24, 0.72, 0.82, 0.00, 0.03),
        (-2.05, 0.95, 1.02, 0.76, 0.16, 0.78, 0.90, 0.04, 0.04),
        (-1.68, 1.01, 1.08, 0.84, 0.14, 0.85, 0.97, 0.10, 0.05),
        (-1.35, 1.04, 1.11, 0.86, 0.28, 0.90, 1.02, 0.16, 0.05),  # rear wheel arch peak
        (-0.98, 1.01, 1.07, 0.82, 0.13, 0.86, 1.04, 0.08, 0.06),
        (-0.52, 0.93, 0.98, 0.74, 0.12, 0.80, 1.14, 0.00, 0.08),  # sculpted waist intake
        (-0.08, 0.93, 0.99, 0.70, 0.12, 0.79, 1.17, 0.00, 0.08),  # roof apex
        (0.45,  0.94, 1.00, 0.73, 0.12, 0.77, 1.11, 0.00, 0.07),  # windshield slope
        (0.92,  0.96, 1.02, 0.78, 0.13, 0.75, 0.84, 0.06, 0.04),  # cowl
        (1.35,  1.00, 1.06, 0.82, 0.28, 0.79, 0.82, 0.13, 0.04),  # front wheel arch peak
        (1.75,  0.95, 1.01, 0.76, 0.13, 0.66, 0.70, 0.05, 0.04),
        (2.12,  0.84, 0.88, 0.62, 0.14, 0.49, 0.54, 0.00, 0.03),
        (2.30,  0.64, 0.66, 0.44, 0.17, 0.36, 0.40, 0.00, 0.02),
    ]

    bm = bmesh.new()
    rings = []
    for st in stations:
        pts = _car_profile_station(*st)
        rings.append([bm.verts.new(p) for p in pts])

    # Create body shell faces (mat 0 = paint, mat 1 = carbon underbody, mat 2 = glass)
    for i in range(len(rings) - 1):
        r0, r1 = rings[i], rings[i + 1]
        y_mid = (stations[i][0] + stations[i + 1][0]) * 0.5
        for j in range(len(r0) - 1):
            f = bm.faces.new((r0[j], r1[j], r1[j + 1], r0[j + 1]))
            if j == 0:
                f.material_index = 1  # underbody carbon
            elif j >= 5 and -0.95 < y_mid < 0.90:
                f.material_index = 2 if j == 5 else 2  # greenhouse glass band
            elif j == 6 and -0.80 < y_mid < 0.45:
                f.material_index = 0  # painted roof cap
            elif j == 6 and -1.85 < y_mid <= -0.80:
                f.material_index = 1  # engine louver deck carbon
            else:
                f.material_index = 0

    # Roof cap adjustment: keep front windshield (0.35..0.92) & side windows glass, top roof center painted
    for f in bm.faces:
        c = f.calc_center_median()
        if c.z > 1.09 and -0.58 < c.y < 0.18 and abs(c.x) < 0.56:
            f.material_index = 0
        elif c.z > 0.78 and -0.95 < c.y < 0.90 and abs(c.x) > 0.58:
            f.material_index = 2
        elif c.z > 0.76 and 0.40 < c.y < 0.92 and abs(c.x) <= 0.68:
            f.material_index = 2

    # Cap front nose & rear fascia
    for end_ring, flip in ((rings[0], True), (rings[-1], False)):
        center_y = end_ring[0].co.y
        center_z = 0.48 if flip else 0.28
        cv = bm.verts.new((0.0, center_y, center_z))
        for j in range(len(end_ring) - 1):
            verts = (end_ring[j], end_ring[j + 1], cv) if flip else (end_ring[j + 1], end_ring[j], cv)
            f = bm.faces.new(verts)
            f.material_index = 1 if (flip and j < 4) else (1 if (not flip and j < 2) else 0)

    # Front carbon splitter lip
    sp = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((0.44, 2.16, 0.13)) @ Matrix.Diagonal((0.88, 0.44, 0.045, 1.0)))
    for v in sp["verts"]:
        for f in v.link_faces:
            f.material_index = 1

    # Side carbon skirts
    sk = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((0.97, 0.0, 0.145)) @ Matrix.Diagonal((0.14, 1.98, 0.075, 1.0)))
    for v in sk["verts"]:
        for f in v.link_faces:
            f.material_index = 1

    # Side air intake blade housing
    intake = bmesh.ops.create_cube(bm, size=1.0,
                                   matrix=Matrix.Translation((0.96, -0.58, 0.56)) @ Matrix.Rotation(0.22, 4, "Z") @ Matrix.Diagonal((0.12, 0.48, 0.34, 1.0)))
    for v in intake["verts"]:
        for f in v.link_faces:
            f.material_index = 1

    # Side wing mirror + stalk
    stalk = bmesh.ops.create_cube(bm, size=1.0,
                                  matrix=Matrix.Translation((0.97, 0.56, 0.80)) @ Matrix.Rotation(-0.35, 4, "Y") @ Matrix.Diagonal((0.18, 0.06, 0.03, 1.0)))
    mirror = bmesh.ops.create_cube(bm, size=1.0,
                                   matrix=Matrix.Translation((1.06, 0.54, 0.84)) @ Matrix.Rotation(-0.14, 4, "Z") @ Matrix.Diagonal((0.16, 0.10, 0.065, 1.0)))
    for ret, midx in ((stalk, 1), (mirror, 0)):
        for v in ret["verts"]:
            for f in v.link_faces:
                f.material_index = midx

    # Rear aggressive carbon diffuser + vertical strakes
    diff = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((0.42, -2.20, 0.21)) @ Matrix.Rotation(-0.22, 4, "X") @ Matrix.Diagonal((0.84, 0.34, 0.16, 1.0)))
    for v in diff["verts"]:
        for f in v.link_faces:
            f.material_index = 1
    for fx in (0.18, 0.38, 0.58, 0.76):
        fin = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((fx, -2.28, 0.18)) @ Matrix.Diagonal((0.025, 0.26, 0.19, 1.0)))
        for v in fin["verts"]:
            for f in v.link_faces:
                f.material_index = 1

    # Twin exhaust tips (right side -> mirrored to quad exhaust!)
    for ex_x in (0.28, 0.42):
        cyl = bmesh.ops.create_cone(bm, cap_ends=True, segments=14, radius1=0.052, radius2=0.052, depth=0.16,
                                    matrix=Matrix.Translation((ex_x, -2.30, 0.34)) @ Matrix.Rotation(math.pi * 0.5, 4, "X"))
        for v in cyl["verts"]:
            for f in v.link_faces:
                f.material_index = 3  # chrome/rim steel

    # Dark recessed wheel arch liners so wheels sit in crisp deep arches
    for wy in (1.35, -1.35):
        liner = bmesh.ops.create_cone(bm, cap_ends=True, segments=20, radius1=0.41, radius2=0.41, depth=0.38,
                                      matrix=Matrix.Translation((0.81, wy, 0.36)) @ Matrix.Rotation(math.pi * 0.5, 4, "Y"))
        for v in liner["verts"]:
            for f in v.link_faces:
                f.material_index = 1

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Araba_Super_01_LOD0")
    bm.to_mesh(me)
    bm.free()

    car_obj = bpy.data.objects.new("SM_Araba_Super_01_LOD0", me)
    link_to_col(car_obj, "VEHICLES")
    for m in (m_paint, m_carbon, m_glass, m_rim):
        car_obj.data.materials.append(m)

    # Mirror modifier + bevel + smooth shading
    mod_m = car_obj.modifiers.new("Mirror", "MIRROR")
    mod_m.use_axis[0] = True
    mod_m.use_clip = True
    mod_m.merge_threshold = 0.005
    mod_s = car_obj.modifiers.new("Subsurf", "SUBSURF")
    mod_s.levels = 1
    mod_s.render_levels = 1

    # Apply modifiers cleanly
    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = car_obj.evaluated_get(depsgraph)
    final_me = bpy.data.meshes.new_from_object(eval_obj)
    final_me.name = "SM_Araba_Super_01_LOD0"
    old_me = car_obj.data
    car_obj.modifiers.clear()
    car_obj.data = final_me
    bpy.data.meshes.remove(old_me)
    set_smooth_by_angle(car_obj.data)
    box_project_uv(car_obj, scale=0.65)

    # Rear compact wing on base GT model (separate or merged — make aero kits separate objects!)
    def make_wing(wname, width, chord, height_z, y_pos, endplate_h, extra_chin=False):
        wbm = bmesh.new()
        blade = bmesh.ops.create_cube(wbm, size=1.0,
                                      matrix=Matrix.Translation((0.0, y_pos, height_z)) @ Matrix.Rotation(-0.14, 4, "X") @ Matrix.Diagonal((width, chord, 0.042, 1.0)))
        for sx in (-0.42, 0.42):
            upr = bmesh.ops.create_cube(wbm, size=1.0,
                                        matrix=Matrix.Translation((sx, y_pos + 0.04, (height_z + 0.80) * 0.5)) @ Matrix.Rotation(0.28, 4, "X") @ Matrix.Diagonal((0.045, 0.14, height_z - 0.78, 1.0)))
        for sx in (-width * 0.5, width * 0.5):
            ep = bmesh.ops.create_cube(wbm, size=1.0,
                                       matrix=Matrix.Translation((sx, y_pos, height_z - 0.01)) @ Matrix.Diagonal((0.025, chord * 1.45, endplate_h, 1.0)))
        if extra_chin:
            chin = bmesh.ops.create_cube(wbm, size=1.0,
                                         matrix=Matrix.Translation((0.0, 2.24, 0.16)) @ Matrix.Diagonal((1.72, 0.24, 0.055, 1.0)))
        bmesh.ops.recalc_face_normals(wbm, faces=wbm.faces)
        wme = bpy.data.meshes.new(wname)
        wbm.to_mesh(wme)
        wbm.free()
        set_smooth_by_angle(wme)
        wobj = bpy.data.objects.new(wname, wme)
        wobj.data.materials.append(m_carbon)
        box_project_uv(wobj, scale=1.0)
        link_to_col(wobj, "VEHICLES")
        return wobj

    wing_gt = make_wing("SM_Araba_Aero_GT", 1.72, 0.24, 1.02, -2.14, 0.14, extra_chin=False)
    wing_vektor = make_wing("SM_Araba_Aero_Vektor", 2.04, 0.36, 1.18, -2.22, 0.24, extra_chin=True)
    # Rally/Alpine snow lip + fog bar mount
    wing_kuzey = make_wing("SM_Araba_Aero_Kuzey", 1.62, 0.20, 0.96, -2.10, 0.12, extra_chin=True)

    # Separate Headlight & Taillight emissive meshes for night/brake reactivity
    hbm = bmesh.new()
    for sx in (-1.0, 1.0):
        bmesh.ops.create_cube(hbm, size=1.0,
                              matrix=Matrix.Translation((sx * 0.68, 2.06, 0.56)) @ Matrix.Rotation(-0.34, 4, "X") @ Matrix.Rotation(sx * -0.26, 4, "Z") @ Matrix.Diagonal((0.36, 0.16, 0.068, 1.0)))
        # DRL blade strip
        bmesh.ops.create_cube(hbm, size=1.0,
                              matrix=Matrix.Translation((sx * 0.72, 2.18, 0.44)) @ Matrix.Rotation(sx * -0.32, 4, "Z") @ Matrix.Diagonal((0.28, 0.06, 0.028, 1.0)))
    h_me = bpy.data.meshes.new("SM_Araba_Far_On")
    hbm.to_mesh(h_me)
    hbm.free()
    head_obj = bpy.data.objects.new("SM_Araba_Far_On", h_me)
    head_obj.data.materials.append(m_head)
    link_to_col(head_obj, "VEHICLES")

    tbm = bmesh.new()
    # Full-width razor LED tail light bar + side hooks
    bmesh.ops.create_cube(tbm, size=1.0, matrix=Matrix.Translation((0.0, -2.26, 0.68)) @ Matrix.Diagonal((1.72, 0.06, 0.048, 1.0)))
    for sx in (-1.0, 1.0):
        bmesh.ops.create_cube(tbm, size=1.0, matrix=Matrix.Translation((sx * 0.84, -2.22, 0.65)) @ Matrix.Diagonal((0.08, 0.12, 0.12, 1.0)))
    t_me = bpy.data.meshes.new("SM_Araba_Far_Stop")
    tbm.to_mesh(t_me)
    tbm.free()
    tail_obj = bpy.data.objects.new("SM_Araba_Far_Stop", t_me)
    tail_obj.data.materials.append(m_tail)
    link_to_col(tail_obj, "VEHICLES")

    # Wheel template (front & rear size slightly staggered visually, single clean asset at origin)
    wheel_obj = build_wheel_mesh("SM_Araba_Teker_01", radius=0.36, width=0.30, col_name="VEHICLES")

    # Place 4 preview wheel instances for Blender render verification
    wheel_positions = [
        ("FL_Prev", (-0.87, 1.35, 0.36), True),
        ("FR_Prev", (0.87, 1.35, 0.36), False),
        ("RL_Prev", (-0.89, -1.35, 0.36), True),
        ("RR_Prev", (0.89, -1.35, 0.36), False),
    ]
    preview_wheels = []
    for wn, pos, flip_x in wheel_positions:
        w = wheel_obj.copy()
        w.name = wn
        w.location = pos
        if flip_x:
            w.rotation_euler = (0.0, 0.0, math.pi)
        link_to_col(w, "VEHICLES")
        preview_wheels.append(w)

    # Hide alternate aero kits and origin wheel template during beauty render
    wing_vektor.hide_render = True
    wing_vektor.hide_viewport = True
    wing_kuzey.hide_render = True
    wing_kuzey.hide_viewport = True
    wheel_obj.hide_render = True
    wheel_obj.hide_viewport = True

    # Build LOD1 and LOD2 of car body (keep hidden during render, export all!)
    lod1 = create_lod_copy(car_obj, "SM_Araba_Super_01_LOD1", 0.50, "VEHICLES")
    lod2 = create_lod_copy(car_obj, "SM_Araba_Super_01_LOD2", 0.25, "VEHICLES")
    for lo in (lod1, lod2):
        lo.hide_render = True
        lo.hide_viewport = True

    print(f"Car LOD0 tris={len(car_obj.data.polygons)}, LOD1={len(lod1.data.polygons)}, LOD2={len(lod2.data.polygons)}")
    return car_obj, lod1, lod2, wing_gt, wing_vektor, wing_kuzey, head_obj, tail_obj, wheel_obj, preview_wheels


def build_road_module(name, arc_angle_deg=0.0, length=24.0, width=14.0, turn_dir=1, col_name="ROAD"):
    """Modular highway segment starting at (0,0,0) heading +Y with asphalt UVs, curbs, steel guardrails, reflector posts."""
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
    uv_layer = bm.loops.layers.uv.new("UVMap")
    steps = 16 if abs(arc_angle_deg) > 0.1 else 6
    hw = width * 0.5
    curb_w = 0.55
    curb_h = 0.22
    rail_off = hw + curb_w * 0.55

    prev_pts = None
    dist_acc = 0.0
    if abs(arc_angle_deg) > 0.1:
        ang_rad = math.radians(abs(arc_angle_deg))
        radius = length / ang_rad
    else:
        ang_rad = 0.0
        radius = 0.0

    def sample_frame(t):
        if ang_rad > 0.0:
            theta = t * ang_rad
            x = turn_dir * radius * (1.0 - math.cos(theta))
            y = radius * math.sin(theta)
            fwd = Vector((turn_dir * math.sin(theta), math.cos(theta), 0.0)).normalized()
        else:
            x, y = 0.0, t * length
            fwd = Vector((0.0, 1.0, 0.0))
        right = Vector((fwd.y, -fwd.x, 0.0)).normalized()
        return Vector((x, y, 0.0)), fwd, right

    last_pos = None
    for i in range(steps + 1):
        t = i / steps
        pos, fwd, right = sample_frame(t)
        if last_pos is not None:
            dist_acc += (pos - last_pos).length
        last_pos = pos
        v_uv = dist_acc / 12.0

        # Road deck + curbs cross-section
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
        cur_verts = [bm.verts.new(p) for p, _ in pts]
        if prev_pts is not None:
            pv, prev_vuv = prev_pts
            for k in range(len(cur_verts) - 1):
                f = bm.faces.new((pv[k], cur_verts[k], cur_verts[k + 1], pv[k + 1]))
                f.material_index = 0 if k == 3 else 1
                u0, u1 = pts[k][1], pts[k + 1][1]
                for loop, uv in zip(f.loops, ((u0, prev_vuv), (u0, v_uv), (u1, v_uv), (u1, prev_vuv))):
                    loop[uv_layer].uv = uv
        prev_pts = (cur_verts, v_uv)

        # W-beam steel guardrail posts & reflector every 2 steps
        if i % 2 == 0:
            for side in (-1, 1):
                post_pos = pos + right * (side * rail_off) + Vector((0, 0, curb_h + 0.42))
                rot = fwd.to_track_quat("Y", "Z").to_matrix().to_4x4()
                ret = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation(post_pos) @ rot @ Matrix.Diagonal((0.10, 0.14, 0.84, 1.0)))
                for v in ret["verts"]:
                    for f in v.link_faces:
                        f.material_index = 2
                # Small orange delineator reflector on inner face
                rpos = pos + right * (side * (rail_off - side * 0.08)) + Vector((0, 0, curb_h + 0.72))
                rret = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation(rpos) @ rot @ Matrix.Diagonal((0.04, 0.08, 0.14, 1.0)))
                for v in rret["verts"]:
                    for f in v.link_faces:
                        f.material_index = 3

    # Continuous guardrail horizontal beam on both sides
    for side in (-1, 1):
        prev_beam = None
        for i in range(steps + 1):
            pos, fwd, right = sample_frame(i / steps)
            bc = pos + right * (side * (rail_off - side * 0.09)) + Vector((0, 0, curb_h + 0.62))
            ring = [
                bm.verts.new(bc + Vector((0, 0, -0.17))),
                bm.verts.new(bc + right * (side * -0.06) + Vector((0, 0, -0.06))),
                bm.verts.new(bc + right * (side * 0.02)),
                bm.verts.new(bc + right * (side * -0.06) + Vector((0, 0, 0.06))),
                bm.verts.new(bc + Vector((0, 0, 0.17))),
            ]
            if prev_beam is not None:
                for k in range(len(ring) - 1):
                    f = bm.faces.new((prev_beam[k], ring[k], ring[k + 1], prev_beam[k + 1]))
                    f.material_index = 2
            prev_beam = ring

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name + "_LOD0")
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name + "_LOD0", me)
    for m in (m_road, m_curb, m_rail, m_refl):
        obj.data.materials.append(m)
    link_to_col(obj, col_name)

    lod1 = create_lod_copy(obj, name + "_LOD1", 0.55, col_name)
    lod2 = create_lod_copy(obj, name + "_LOD2", 0.30, col_name)
    for lo in (lod1, lod2):
        lo.hide_render = True
        lo.hide_viewport = True
    return obj, lod1, lod2


def setup_studio_and_render(targets, render_path):
    col = get_col("STUDIO")
    for o in list(col.objects):
        bpy.data.objects.remove(o, do_unlink=True)

    # Neutral bright alpine studio backdrop (no purple/neon!)
    world = bpy.context.scene.world or bpy.data.worlds.new("World")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.58, 0.68, 0.78, 1.0)
        bg.inputs["Strength"].default_value = 0.85

    # Ground plane
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=60.0)
    gme = bpy.data.meshes.new("StudioFloor")
    bm.to_mesh(gme)
    bm.free()
    gobj = bpy.data.objects.new("StudioFloor", gme)
    gobj.data.materials.append(make_mat("MAT_StudioFloor", (0.28, 0.31, 0.35, 1.0), roughness=0.72))
    link_to_col(gobj, "STUDIO")

    # Sun key light
    sun_d = bpy.data.lights.new("StudioSun", type="SUN")
    sun_d.energy = 4.2
    sun_d.color = (1.0, 0.95, 0.86)
    sun = bpy.data.objects.new("StudioSun", sun_d)
    sun.rotation_euler = (math.radians(48), math.radians(15), math.radians(135))
    link_to_col(sun, "STUDIO")

    # Soft cool fill
    fill_d = bpy.data.lights.new("StudioFill", type="AREA")
    fill_d.energy = 260.0
    fill_d.size = 6.0
    fill_d.color = (0.78, 0.88, 1.0)
    fill = bpy.data.objects.new("StudioFill", fill_d)
    fill.location = (-6.0, 5.0, 4.0)
    fill.rotation_euler = (math.radians(60), 0.0, math.radians(-125))
    link_to_col(fill, "STUDIO")

    # Camera framed on hero car
    cam_d = bpy.data.cameras.new("StudioCam")
    cam_d.lens = 48.0
    cam = bpy.data.objects.new("StudioCam", cam_d)
    cam.location = (4.6, 5.2, 1.85)
    direction = Vector((0.0, 0.1, 0.55)) - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    link_to_col(cam, "STUDIO")
    bpy.context.scene.camera = cam

    bpy.context.scene.render.resolution_x = 1280
    bpy.context.scene.render.resolution_y = 720
    bpy.context.scene.render.filepath = render_path
    bpy.ops.render.render(write_still=True)
    print("Rendered:", render_path)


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
        for area in win.screen.areas:
            if area.type == "VIEW_3D":
                override["area"] = area
                for reg in area.regions:
                    if reg.type == "WINDOW":
                        override["region"] = reg
                        break
                break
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
    print("Exported FBX:", filepath)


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

    car_obj, lod1, lod2, wing_gt, wing_vektor, wing_kuzey, head_obj, tail_obj, wheel_obj, prev_wheels = build_supercar()

    # Build first 3 modular road pieces off to the side so car beauty render stays clean
    r_straight = build_road_module("SM_Yol_Duz_01", arc_angle_deg=0.0, length=24.0, width=14.0)
    r_right = build_road_module("SM_Yol_Viraj_Sag_01", arc_angle_deg=30.0, length=34.0, width=14.0, turn_dir=1)
    r_left = build_road_module("SM_Yol_Viraj_Sol_01", arc_angle_deg=30.0, length=34.0, width=14.0, turn_dir=-1)

    for grp, offset_x in ((r_straight, -22.0), (r_right, 22.0), (r_left, 56.0)):
        for o in grp:
            o.location = (offset_x, 0.0, 0.0)

    # Render car hero beauty shot
    os.makedirs(r"c:\Users\PC\Desktop\oyun\Screenshots\Blender", exist_ok=True)
    setup_studio_and_render([car_obj, wing_gt, head_obj, tail_obj] + prev_wheels,
                            r"c:\Users\PC\Desktop\oyun\Screenshots\Blender\car_hero_render.png")

    # Export clean FBXs (reset road positions to origin before export)
    export_fbx_objects([car_obj, lod1, lod2, wing_gt, wing_vektor, wing_kuzey, head_obj, tail_obj],
                       os.path.join(EXPORT_VEHICLE_DIR, "SM_Araba_Super_01.fbx"))
    wheel_obj.hide_viewport = False
    wheel_obj.location = (0, 0, 0)
    export_fbx_objects([wheel_obj], os.path.join(EXPORT_VEHICLE_DIR, "SM_Araba_Teker_01.fbx"))
    wheel_obj.hide_viewport = True

    for grp, fname in ((r_straight, "SM_Yol_Duz_01.fbx"), (r_right, "SM_Yol_Viraj_Sag_01.fbx"), (r_left, "SM_Yol_Viraj_Sol_01.fbx")):
        saved = grp[0].location.copy()
        for o in grp:
            o.location = (0, 0, 0)
        export_fbx_objects(list(grp), os.path.join(EXPORT_ROAD_DIR, fname))
        for o in grp:
            o.location = saved

    # Save group1 blend file
    bpy.ops.wm.save_as_mainfile(filepath=r"c:\Users\PC\Desktop\oyun\AgentScripts\group1_car_roads.blend")
    print("Group 1 complete.")


if __name__ == "__main__":
    run_all()
