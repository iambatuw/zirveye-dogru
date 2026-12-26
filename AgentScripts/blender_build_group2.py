import math
import os
import random
import bpy
import bmesh
from mathutils import Vector, Matrix

TEX_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Textures"
OUT_ROAD = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Road"
OUT_BLDG = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Buildings"
OUT_TREE = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Trees"
OUT_MTN = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Mountain"
OUT_PROP = r"c:\Users\PC\Desktop\oyun\My project\Assets\Models\Props"
for d in (OUT_ROAD, OUT_BLDG, OUT_TREE, OUT_MTN, OUT_PROP):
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


def make_mat(name, base_color=(0.75, 0.75, 0.75, 1.0), metallic=0.0, roughness=0.55,
             base_tex=None, normal_tex=None, rough_tex=None, emis_tex=None, emis_color=None, emis_strength=0.0,
             alpha_clip=False):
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
    if emis_color is not None and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = emis_color
        bsdf.inputs["Emission Strength"].default_value = emis_strength
    if base_tex:
        p = os.path.join(TEX_DIR, base_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "sRGB"
            node = nt.nodes.new("ShaderNodeTexImage")
            node.image = img
            nt.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
            if alpha_clip:
                nt.links.new(node.outputs["Alpha"], bsdf.inputs["Alpha"])
                if hasattr(mat, "blend_method"):
                    mat.blend_method = "CLIP"
                if hasattr(mat, "surface_render_method"):
                    mat.surface_render_method = "DITHERED"
    if rough_tex:
        p = os.path.join(TEX_DIR, rough_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "Non-Color"
            rnode = nt.nodes.new("ShaderNodeTexImage")
            rnode.image = img
            nt.links.new(rnode.outputs["Color"], bsdf.inputs["Roughness"])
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
    if emis_tex:
        p = os.path.join(TEX_DIR, emis_tex)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "sRGB"
            enode = nt.nodes.new("ShaderNodeTexImage")
            enode.image = img
            nt.links.new(enode.outputs["Color"], bsdf.inputs["Emission Color"])
            bsdf.inputs["Emission Strength"].default_value = emis_strength
    return mat


def box_uv(obj, scale_x=0.12, scale_y=0.12):
    me = obj.data
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")
    uv_layer = me.uv_layers.active.data
    for poly in me.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            v = me.vertices[me.loops[li].vertex_index].co
            if az >= ax and az >= ay:
                uv_layer[li].uv = (v.x * scale_x, v.y * scale_y)
            elif ax >= ay:
                uv_layer[li].uv = (v.y * scale_x, v.z * scale_y)
            else:
                uv_layer[li].uv = (v.x * scale_x, v.z * scale_y)


def create_lod(src_obj, lod_name, ratio, col_name):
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


def export_fbx(objs, path):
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
            filepath=path,
            use_selection=True,
            apply_scale_options="FBX_SCALE_ALL",
            axis_forward="-Z",
            axis_up="Y",
            mesh_smooth_type="FACE",
            use_mesh_modifiers=True,
            add_leaf_bones=False,
            bake_space_transform=True,
        )
    print("Exported:", os.path.basename(path))


def _add_box(bm, center, size, mat_idx=0, rot=None):
    m = Matrix.Translation(center)
    if rot is not None:
        m = m @ rot
    m = m @ Matrix.Diagonal((size[0], size[1], size[2], 1.0))
    ret = bmesh.ops.create_cube(bm, size=1.0, matrix=m)
    for v in ret["verts"]:
        for f in v.link_faces:
            f.material_index = mat_idx
    return ret


def build_remaining_roads():
    m_road = make_mat("MAT_Asfalt_Otoban", (0.2, 0.2, 0.22, 1.0), roughness=0.78,
                      base_tex="TEX_Asfalt_Base.png", normal_tex="TEX_Asfalt_Normal.png", rough_tex="TEX_Asfalt_Rough.png")
    m_conc = make_mat("MAT_Beton_Yapi", (0.56, 0.57, 0.58, 1.0), roughness=0.86)
    m_steel = make_mat("MAT_Celik_Yapi", (0.36, 0.40, 0.44, 1.0), metallic=0.84, roughness=0.38)
    m_light = make_mat("MAT_Tunel_Lamba", (1.0, 0.88, 0.65, 1.0), roughness=0.2,
                       emis_color=(1.0, 0.86, 0.58, 1.0), emis_strength=5.5)
    m_tunnel_wall = make_mat("MAT_Tunel_Duvar", (0.30, 0.32, 0.34, 1.0), roughness=0.78)
    m_accent = make_mat("MAT_Kemer_Turuncu", (0.90, 0.36, 0.14, 1.0), roughness=0.42)

    created = {}

    # 1. Slope piece (SM_Yol_Yokus_01)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    length, width, rise = 30.0, 14.0, 3.0
    steps = 10
    hw = width * 0.5
    prev = None
    for i in range(steps + 1):
        t = i / steps
        y = t * length
        z = rise * (t * t * (3.0 - 2.0 * t))
        vuv = y / 12.0
        pts = [(-hw - 0.6, y, z + 0.24), (-hw, y, z), (hw, y, z), (hw + 0.6, y, z + 0.24)]
        vs = [bm.verts.new(p) for p in pts]
        if prev is not None:
            pv, pvuv = prev
            for k in range(3):
                f = bm.faces.new((pv[k], vs[k], vs[k + 1], pv[k + 1]))
                f.material_index = 0 if k == 1 else 1
                u0, u1 = (0.0, 0.0) if k == 0 else ((0.0, 1.0) if k == 1 else (1.0, 1.0))
                for lp, uvc in zip(f.loops, ((u0, pvuv), (u0, vuv), (u1, vuv), (u1, pvuv))):
                    lp[uv].uv = uvc
        prev = (vs, vuv)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Yol_Yokus_01_LOD0")
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new("SM_Yol_Yokus_01_LOD0", me)
    for m in (m_road, m_conc):
        obj.data.materials.append(m)
    link_to_col(obj, "ROAD")
    created["SM_Yol_Yokus_01"] = obj

    # 2. Tunnel piece (SM_Yol_Tunel_01) with concrete portal rings, arched vault, overhead sodium strips
    bm = bmesh.new()
    t_len, t_w, t_h = 36.0, 14.0, 7.6
    _add_box(bm, (0, t_len * 0.5, -0.25), (t_w + 2.4, t_len, 0.5), 0)
    # Vault arch shell
    arch_segs = 14
    rings_in = []
    rings_out = []
    for iy in range(7):
        y = iy * t_len / 6.0
        rin, rout = [], []
        for s in range(arch_segs + 1):
            ang = math.pi * s / arch_segs
            x = -math.cos(ang) * (t_w * 0.5 + 1.0)
            z = math.sin(ang) * t_h
            rin.append(bm.verts.new((x, y, z)))
            rout.append(bm.verts.new((x * 1.12, y, z + 0.9)))
        rings_in.append(rin)
        rings_out.append(rout)
    for iy in range(6):
        for s in range(arch_segs):
            fi = bm.faces.new((rings_in[iy][s], rings_in[iy][s + 1], rings_in[iy + 1][s + 1], rings_in[iy + 1][s]))
            fi.material_index = 2
            fo = bm.faces.new((rings_out[iy][s], rings_out[iy + 1][s], rings_out[iy + 1][s + 1], rings_out[iy][s + 1]))
            fo.material_index = 1
    # Side concrete portal collars & walkways
    for sy in (0.6, t_len - 0.6):
        _add_box(bm, (-(t_w * 0.5 + 1.2), sy, 3.8), (1.8, 1.4, 8.2), 1)
        _add_box(bm, ((t_w * 0.5 + 1.2), sy, 3.8), (1.8, 1.4, 8.2), 1)
        _add_box(bm, (0, sy, 8.0), (t_w + 4.4, 1.4, 1.4), 1)
        _add_box(bm, (0, sy - 0.72 if sy < 10 else sy + 0.72, 7.35), (t_w + 2.6, 0.14, 0.35), 4)
    for sx in (-1, 1):
        _add_box(bm, (sx * (t_w * 0.5 + 0.45), t_len * 0.5, 0.45), (0.9, t_len, 0.9), 1)
    # Ceiling LED/sodium light bars
    for ly in (6.0, 14.0, 22.0, 30.0):
        _add_box(bm, (-2.6, ly, t_h - 0.55), (0.45, 2.8, 0.16), 3)
        _add_box(bm, (2.6, ly, t_h - 0.55), (0.45, 2.8, 0.16), 3)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Yol_Tunel_01_LOD0")
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new("SM_Yol_Tunel_01_LOD0", me)
    for m in (m_road, m_conc, m_tunnel_wall, m_light, m_accent):
        obj.data.materials.append(m)
    box_uv(obj, 0.08, 0.08)
    link_to_col(obj, "ROAD")
    created["SM_Yol_Tunel_01"] = obj

    # 3. Cable-stayed highway bridge (SM_Yol_Kopru_01)
    bm = bmesh.new()
    b_len, b_w = 48.0, 14.0
    _add_box(bm, (0, b_len * 0.5, -0.45), (b_w + 2.0, b_len, 0.9), 0)
    # Concrete edge girders & parapets
    for sx in (-1, 1):
        _add_box(bm, (sx * (b_w * 0.5 + 0.65), b_len * 0.5, 0.55), (0.7, b_len, 1.35), 1)
        _add_box(bm, (sx * (b_w * 0.5 + 0.72), b_len * 0.5, 1.45), (0.22, b_len, 0.48), 2)
    # Twin A-frame steel pylons + cables at mid-span
    for py in (14.0, 34.0):
        for sx in (-1, 1):
            _add_box(bm, (sx * (b_w * 0.5 + 1.0), py, 6.5), (1.1, 1.2, 22.0), 2)
            _add_box(bm, (sx * (b_w * 0.5 + 0.9), py, -9.5), (2.2, 2.8, 14.0), 1)
        _add_box(bm, (0, py, 16.5), (b_w + 3.2, 1.1, 1.1), 2)
        _add_box(bm, (0, py, 17.3), (b_w + 3.2, 0.35, 0.35), 3)
        # Diagonal stay cables
        for cy_off in (-11.0, -7.0, 7.0, 11.0):
            for sx in (-1, 1):
                p0 = Vector((sx * (b_w * 0.5 + 0.8), py, 15.8))
                p1 = Vector((sx * (b_w * 0.5 + 0.8), py + cy_off, 1.0))
                d = p1 - p0
                rot = d.normalized().to_track_quat("Z", "X").to_matrix().to_4x4()
                _add_box(bm, (p0 + p1) * 0.5, (0.10, 0.10, d.length), 2, rot)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Yol_Kopru_01_LOD0")
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new("SM_Yol_Kopru_01_LOD0", me)
    for m in (m_road, m_conc, m_steel, m_accent):
        obj.data.materials.append(m)
    box_uv(obj, 0.08, 0.08)
    link_to_col(obj, "ROAD")
    created["SM_Yol_Kopru_01"] = obj

    for name, o in created.items():
        l1 = create_lod(o, name + "_LOD1", 0.55, "ROAD")
        l2 = create_lod(o, name + "_LOD2", 0.30, "ROAD")
        export_fbx([o, l1, l2], os.path.join(OUT_ROAD, name + ".fbx"))
    return created


def _facade_uv_box(obj, tile_u=14.0, tile_v=14.0):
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
                uv[li].uv = (v.x / tile_u, v.y / tile_v)
            elif ax >= ay:
                uv[li].uv = (v.y / tile_u, v.z / tile_v)
            else:
                uv[li].uv = (v.x / tile_u, v.z / tile_v)


def build_buildings():
    m_roof = make_mat("MAT_Bina_Cati", (0.24, 0.26, 0.29, 1.0), roughness=0.88)
    m_trim = make_mat("MAT_Bina_Metal", (0.48, 0.52, 0.56, 1.0), metallic=0.72, roughness=0.38)
    m_glow = make_mat("MAT_Bina_TepeIsik", (0.95, 0.42, 0.14, 1.0), emis_color=(0.95, 0.35, 0.12, 1.0), emis_strength=3.5)

    def make_bldg(name, tex_key, builder_fn, tile_u=16.0, tile_v=18.0):
        m_fac = make_mat(
            f"MAT_Bina_{tex_key}", (0.8, 0.8, 0.8, 1.0), roughness=0.52,
            base_tex=f"TEX_Bina_{tex_key}_Base.png",
            normal_tex=f"TEX_Bina_{tex_key}_Normal.png",
            emis_tex=f"TEX_Bina_{tex_key}_Emis.png",
            emis_strength=1.35,
        )
        bm = bmesh.new()
        builder_fn(bm)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        me = bpy.data.meshes.new(name + "_LOD0")
        bm.to_mesh(me)
        bm.free()
        obj = bpy.data.objects.new(name + "_LOD0", me)
        for m in (m_fac, m_roof, m_trim, m_glow):
            obj.data.materials.append(m)
        _facade_uv_box(obj, tile_u, tile_v)
        link_to_col(obj, "BUILDINGS")
        return obj

    # A: Stepped glass curtain skyscraper with chamfered crown & twin spires
    def b_kule_a(bm):
        _add_box(bm, (0, 0, 5.0), (22, 22, 10), 2)
        _add_box(bm, (0, 0, 26.0), (17.5, 17.5, 36), 0)
        _add_box(bm, (0, 0, 48.0), (13.0, 13.0, 10), 0)
        _add_box(bm, (0, 0, 53.6), (13.6, 13.6, 1.2), 1)
        _add_box(bm, (-3.2, 0, 59.0), (0.6, 0.6, 10.5), 2)
        _add_box(bm, (3.2, 0, 57.5), (0.5, 0.5, 7.5), 2)
        _add_box(bm, (-3.2, 0, 64.4), (0.9, 0.9, 0.8), 3)
        # Vertical mullion fins
        for s in (-1, 1):
            for o in (-6, -2, 2, 6):
                _add_box(bm, (o, s * 8.95, 26.0), (0.45, 0.5, 36.0), 2)
                _add_box(bm, (s * 8.95, o, 26.0), (0.5, 0.45, 36.0), 2)

    # B: Brutalist stepped concrete office block with recessed arcade podium
    def b_ofis_b(bm):
        _add_box(bm, (0, 0, 2.8), (24, 15, 5.6), 1)
        for ox in (-10, -5, 0, 5, 10):
            _add_box(bm, (ox, -7.8, 2.8), (1.1, 1.1, 5.6), 2)
            _add_box(bm, (ox, 7.8, 2.8), (1.1, 1.1, 5.6), 2)
        _add_box(bm, (0, 0, 14.5), (26, 17, 18.0), 0)
        _add_box(bm, (-4.0, 0, 26.8), (16, 13, 6.8), 0)
        _add_box(bm, (-4.0, 0, 30.6), (16.8, 13.8, 0.8), 1)
        _add_box(bm, (6.0, 1.5, 25.4), (5.5, 4.5, 3.8), 2)

    # C: Terracotta mid-rise residential apartment with stacked balcony wings
    def b_konut_c(bm):
        _add_box(bm, (-3.0, 0, 11.5), (14, 13, 23), 0)
        _add_box(bm, (5.5, 1.8, 8.5), (10, 10, 17), 0)
        _add_box(bm, (-3.0, 0, 23.4), (14.8, 13.8, 0.9), 1)
        _add_box(bm, (5.5, 1.8, 17.4), (10.8, 10.8, 0.9), 1)
        for z in (4.5, 8.0, 11.5, 15.0, 18.5):
            _add_box(bm, (-3.0, -7.0, z), (10.5, 1.6, 0.95), 2)
            _add_box(bm, (-3.0, 7.0, z), (10.5, 1.6, 0.95), 2)

    # D: Horizontal ribbon modernist civic plaza with cantilevered upper terrace
    def b_plaza_d(bm):
        _add_box(bm, (0, 0, 4.5), (28, 16, 9.0), 0)
        _add_box(bm, (2.5, -2.0, 11.8), (32, 19, 5.6), 0)
        _add_box(bm, (0, 0, 17.6), (22, 14, 6.2), 0)
        _add_box(bm, (0, 0, 21.1), (23, 15, 0.8), 1)
        _add_box(bm, (-9.0, 3.0, 22.8), (4.2, 4.2, 2.6), 2)

    # E: Industrial highway showroom / garage workshop with sawtooth skylights
    def b_atolye_e(bm):
        _add_box(bm, (0, 0, 4.8), (24, 18, 9.6), 0)
        for sx in (-8.0, -2.5, 3.0, 8.5):
            rot = Matrix.Rotation(0.32, 4, "Y")
            _add_box(bm, (sx, 0, 10.5), (5.6, 17.4, 2.4), 1, rot)
        _add_box(bm, (0, -9.2, 8.8), (24.4, 0.8, 1.1), 3)

    # F: Slender sandstone-and-bronze tapered landmark tower
    def b_kule_f(bm):
        _add_box(bm, (0, 0, 11.0), (16, 16, 22), 0)
        _add_box(bm, (0, 0, 29.0), (13.4, 13.4, 16), 0)
        _add_box(bm, (0, 0, 42.5), (10.4, 10.4, 12), 0)
        _add_box(bm, (0, 0, 49.4), (11.2, 11.2, 1.6), 2)
        # Crown chamfer pyramid
        _add_box(bm, (0, 0, 52.0), (7.2, 7.2, 3.8), 1)
        _add_box(bm, (0, 0, 54.4), (2.2, 2.2, 1.6), 3)

    specs = [
        ("SM_Bina_Kule_A", "KuleA", b_kule_a, 18.0, 22.0),
        ("SM_Bina_Ofis_B", "OfisB", b_ofis_b, 16.0, 14.0),
        ("SM_Bina_Konut_C", "KonutC", b_konut_c, 12.0, 14.0),
        ("SM_Bina_Plaza_D", "PlazaD", b_plaza_d, 18.0, 12.0),
        ("SM_Bina_Atolye_E", "AtolyeE", b_atolye_e, 14.0, 10.0),
        ("SM_Bina_Kule_F", "KuleF", b_kule_f, 14.0, 18.0),
    ]
    out = []
    for i, (nm, tk, fn, tu, tv) in enumerate(specs):
        o = make_bldg(nm, tk, fn, tu, tv)
        l1 = create_lod(o, nm + "_LOD1", 0.65, "BUILDINGS")
        l2 = create_lod(o, nm + "_LOD2", 0.40, "BUILDINGS")
        export_fbx([o, l1, l2], os.path.join(OUT_BLDG, nm + ".fbx"))
        o.location = (i * 34.0, 0, 0)
        out.append(o)
    return out


def _add_branch_tube(bm, points, r_start, r_end, segs=6, mat_idx=0):
    rings = []
    for i, p in enumerate(points):
        t = i / max(1, len(points) - 1)
        r = r_start + (r_end - r_start) * t
        if i < len(points) - 1:
            fwd = (points[i + 1] - p).normalized()
        else:
            fwd = (p - points[i - 1]).normalized()
        up_ref = Vector((0, 0, 1)) if abs(fwd.z) < 0.9 else Vector((1, 0, 0))
        u = fwd.cross(up_ref).normalized()
        v = fwd.cross(u).normalized()
        ring = [bm.verts.new(p + (u * math.cos(s * math.tau / segs) + v * math.sin(s * math.tau / segs)) * r) for s in range(segs)]
        rings.append(ring)
    for i in range(len(rings) - 1):
        for s in range(segs):
            sn = (s + 1) % segs
            f = bm.faces.new((rings[i][s], rings[i][sn], rings[i + 1][sn], rings[i + 1][s]))
            f.material_index = mat_idx


def _add_leaf_card(bm, uv_layer, center, dir_vec, size_w, size_h, bend=0.22, mat_idx=1):
    d = dir_vec.normalized()
    up_ref = Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))
    side = d.cross(up_ref).normalized()
    nrm = side.cross(d).normalized()
    # Slightly arched 2-quad leaf card for natural 3D volume from all angles!
    p0l = center - side * (size_w * 0.5)
    p0r = center + side * (size_w * 0.5)
    p1l = center + d * (size_h * 0.52) - side * (size_w * 0.52) + nrm * bend
    p1r = center + d * (size_h * 0.52) + side * (size_w * 0.52) + nrm * bend
    p2l = center + d * size_h - side * (size_w * 0.42) - nrm * (bend * 0.4)
    p2r = center + d * size_h + side * (size_w * 0.42) - nrm * (bend * 0.4)
    v0l, v0r = bm.verts.new(p0l), bm.verts.new(p0r)
    v1l, v1r = bm.verts.new(p1l), bm.verts.new(p1r)
    v2l, v2r = bm.verts.new(p2l), bm.verts.new(p2r)
    f1 = bm.faces.new((v0l, v0r, v1r, v1l))
    f2 = bm.faces.new((v1l, v1r, v2r, v2l))
    f1.material_index = mat_idx
    f2.material_index = mat_idx
    for lp, uvc in zip(f1.loops, ((0, 0), (1, 0), (1, 0.5), (0, 0.5))):
        lp[uv_layer].uv = uvc
    for lp, uvc in zip(f2.loops, ((0, 0.5), (1, 0.5), (1, 1), (0, 1))):
        lp[uv_layer].uv = uvc


def build_trees():
    rng = random.Random(42)
    m_bark = make_mat("MAT_Agac_Kabuk", (0.28, 0.20, 0.14, 1.0), roughness=0.92,
                      base_tex="TEX_Kabuk_Base.png", normal_tex="TEX_Kabuk_Normal.png")
    m_leaf_b = make_mat("MAT_Yaprak_Genis", (0.28, 0.46, 0.18, 1.0), roughness=0.72,
                        base_tex="TEX_Yaprak_Genis.png", alpha_clip=True)
    m_leaf_p = make_mat("MAT_Yaprak_Cam", (0.14, 0.30, 0.18, 1.0), roughness=0.76,
                        base_tex="TEX_Yaprak_Cam.png", alpha_clip=True)
    m_leaf_s = make_mat("MAT_Yaprak_Cali", (0.22, 0.40, 0.16, 1.0), roughness=0.76,
                        base_tex="TEX_Yaprak_Cali.png", alpha_clip=True)

    trees = []

    # 1. Broadleaf deciduous tree (SM_Agac_Yaprakli_01) — tapered trunk, forked boughs, arched leaf cards
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    trunk = [Vector((0, 0, 0)), Vector((0.08, -0.05, 1.8)), Vector((-0.06, 0.06, 3.6)), Vector((0.04, 0.02, 5.2))]
    _add_branch_tube(bm, trunk, 0.36, 0.16, 8, 0)
    bough_tips = []
    for i in range(6):
        ang = i * math.tau / 6.0 + rng.uniform(-0.22, 0.22)
        z0 = rng.uniform(2.8, 4.4)
        base = Vector((0, 0, z0))
        mid = base + Vector((math.cos(ang) * 1.35, math.sin(ang) * 1.35, rng.uniform(1.0, 1.8)))
        tip = mid + Vector((math.cos(ang + rng.uniform(-0.25, 0.25)) * 1.65, math.sin(ang + rng.uniform(-0.25, 0.25)) * 1.65, rng.uniform(0.9, 1.6)))
        _add_branch_tube(bm, [base, mid, tip], 0.14, 0.04, 5, 0)
        bough_tips.extend([mid, tip])
    bough_tips.append(Vector((0, 0, 6.2)))
    for tip in bough_tips:
        for _ in range(5):
            off = Vector((rng.uniform(-0.85, 0.85), rng.uniform(-0.85, 0.85), rng.uniform(-0.4, 0.9)))
            d = Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(0.25, 1.0))).normalized()
            _add_leaf_card(bm, uv, tip + off - d * 0.4, d, rng.uniform(1.9, 2.7), rng.uniform(1.8, 2.6), 0.35, 1)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Agac_Yaprakli_01_LOD0")
    bm.to_mesh(me)
    bm.free()
    t1 = bpy.data.objects.new("SM_Agac_Yaprakli_01_LOD0", me)
    t1.data.materials.append(m_bark)
    t1.data.materials.append(m_leaf_b)
    link_to_col(t1, "TREES")
    trees.append(("SM_Agac_Yaprakli_01", t1))

    # 2. Lush alpine conifer / spruce (SM_Agac_Cam_01) — 14 overlapping drooping needle whorls + fill cards
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    _add_branch_tube(bm, [Vector((0, 0, 0)), Vector((0.04, 0.02, 5.5)), Vector((0, 0, 11.8))], 0.30, 0.04, 7, 0)
    tiers = 14
    for ti in range(tiers):
        frac = ti / (tiers - 1)
        z = 1.2 + frac * 9.8
        span = ((1.0 - frac * 0.80) ** 0.92) * 3.3 + 0.55
        n_cards = 10 if ti < 7 else 7
        for c in range(n_cards):
            ang = c * math.tau / n_cards + ti * 0.62 + rng.uniform(-0.18, 0.18)
            droop = -0.58 + frac * 0.50 + rng.uniform(-0.12, 0.12)
            d = Vector((math.cos(ang), math.sin(ang), droop)).normalized()
            _add_leaf_card(bm, uv, Vector((0, 0, z)), d, span * 0.95, span * 1.28, -0.26, 1)
        # Angled interior fill cards to hide bare trunk between tiers
        if ti < tiers - 2:
            for c in range(3):
                ang = c * math.tau / 3.0 + ti * 1.1
                d = Vector((math.cos(ang) * 0.65, math.sin(ang) * 0.65, -0.75)).normalized()
                _add_leaf_card(bm, uv, Vector((0, 0, z + 0.4)), d, span * 0.72, span * 0.95, -0.15, 1)
    for c in range(5):
        ang = c * math.tau / 5.0
        _add_leaf_card(bm, uv, Vector((0, 0, 10.6)), Vector((math.cos(ang) * 0.32, math.sin(ang) * 0.32, 1.0)), 1.15, 2.0, 0.08, 1)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Agac_Cam_01_LOD0")
    bm.to_mesh(me)
    bm.free()
    t2 = bpy.data.objects.new("SM_Agac_Cam_01_LOD0", me)
    t2.data.materials.append(m_bark)
    t2.data.materials.append(m_leaf_p)
    link_to_col(t2, "TREES")
    trees.append(("SM_Agac_Cam_01", t2))

    # 3. Low shrub / bush (SM_Agac_Cali_01) — woody stems + dense crossed foliage sprays
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    for s in range(5):
        ang = s * math.tau / 5.0
        _add_branch_tube(bm, [Vector((0, 0, 0)), Vector((math.cos(ang) * 0.4, math.sin(ang) * 0.4, 0.65))], 0.06, 0.025, 4, 0)
    for k in range(14):
        ang = k * math.tau / 14.0 + rng.uniform(-0.2, 0.2)
        dist = rng.uniform(0.05, 0.55)
        origin = Vector((math.cos(ang) * dist, math.sin(ang) * dist, rng.uniform(0.05, 0.35)))
        d = Vector((math.cos(ang) * 0.75, math.sin(ang) * 0.75, rng.uniform(0.55, 1.0))).normalized()
        _add_leaf_card(bm, uv, origin, d, rng.uniform(1.15, 1.65), rng.uniform(1.0, 1.45), 0.18, 1)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Agac_Cali_01_LOD0")
    bm.to_mesh(me)
    bm.free()
    t3 = bpy.data.objects.new("SM_Agac_Cali_01_LOD0", me)
    t3.data.materials.append(m_bark)
    t3.data.materials.append(m_leaf_s)
    link_to_col(t3, "TREES")
    trees.append(("SM_Agac_Cali_01", t3))

    for i, (nm, obj) in enumerate(trees):
        l1 = create_lod(obj, nm + "_LOD1", 0.60, "TREES")
        export_fbx([obj, l1], os.path.join(OUT_TREE, nm + ".fbx"))
        obj.location = (i * 12.0, 0, 0)
    return trees


def build_props_and_mountain():
    m_steel = make_mat("MAT_Direk_Celik", (0.34, 0.38, 0.42, 1.0), metallic=0.85, roughness=0.35)
    m_lamp = make_mat("MAT_Lamba_Isik", (1.0, 0.88, 0.62, 1.0), emis_color=(1.0, 0.82, 0.50, 1.0), emis_strength=6.0)
    m_sign_o = make_mat("MAT_Tabela_Otoban", (0.9, 0.9, 0.9, 1.0), roughness=0.38, base_tex="TEX_Tabela_Otoban.png")
    m_sign_z = make_mat("MAT_Tabela_Zirve", (0.9, 0.9, 0.9, 1.0), roughness=0.38, base_tex="TEX_Tabela_Zirve.png")
    m_accent = make_mat("MAT_Apex_Turuncu", (0.95, 0.42, 0.19, 1.0), roughness=0.38)
    m_snow = make_mat("MAT_Kar_Dagi", (0.92, 0.94, 0.97, 1.0), roughness=0.68, base_tex="TEX_Kar_Base.png", normal_tex="TEX_Kar_Normal.png")
    m_rock = make_mat("MAT_Kaya_Granit", (0.36, 0.37, 0.40, 1.0), roughness=0.88, base_tex="TEX_Kaya_Base.png", normal_tex="TEX_Kaya_Normal.png")

    # 1. Street lamp (SM_Lamba_Sokak_01)
    bm = bmesh.new()
    _add_box(bm, (0, 0, 4.4), (0.22, 0.22, 8.8), 0)
    _add_box(bm, (0, 0, 0.35), (0.46, 0.46, 0.7), 0)
    _add_box(bm, (1.15, 0, 8.65), (2.4, 0.16, 0.18), 0, Matrix.Rotation(-0.14, 4, "Y"))
    _add_box(bm, (2.2, 0, 8.75), (0.85, 0.42, 0.16), 0)
    _add_box(bm, (2.2, 0, 8.64), (0.72, 0.32, 0.08), 1)
    me = bpy.data.meshes.new("SM_Lamba_Sokak_01")
    bm.to_mesh(me)
    bm.free()
    lamp = bpy.data.objects.new("SM_Lamba_Sokak_01", me)
    lamp.data.materials.append(m_steel)
    lamp.data.materials.append(m_lamp)
    box_uv(lamp, 0.3, 0.3)
    link_to_col(lamp, "PROPS")
    export_fbx([lamp], os.path.join(OUT_PROP, "SM_Lamba_Sokak_01.fbx"))

    # 2. Highway billboard gantry (SM_Tabela_Pano_01)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    _add_box(bm, (-5.2, 0, 3.8), (0.38, 0.38, 7.6), 0)
    _add_box(bm, (5.2, 0, 3.8), (0.38, 0.38, 7.6), 0)
    _add_box(bm, (0, 0, 6.2), (11.2, 0.35, 3.2), 0)
    # Front textured panel face facing -Y
    v0 = bm.verts.new((-5.4, -0.20, 4.75))
    v1 = bm.verts.new((5.4, -0.20, 4.75))
    v2 = bm.verts.new((5.4, -0.20, 7.65))
    v3 = bm.verts.new((-5.4, -0.20, 7.65))
    fp = bm.faces.new((v0, v1, v2, v3))
    fp.material_index = 1
    for lp, uvc in zip(fp.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
        lp[uv].uv = uvc
    me = bpy.data.meshes.new("SM_Tabela_Pano_01")
    bm.to_mesh(me)
    bm.free()
    sign = bpy.data.objects.new("SM_Tabela_Pano_01", me)
    sign.data.materials.append(m_steel)
    sign.data.materials.append(m_sign_o)
    link_to_col(sign, "PROPS")
    export_fbx([sign], os.path.join(OUT_PROP, "SM_Tabela_Pano_01.fbx"))

    # 3. Steel jersey barrier prop (SM_Bariyer_Celik_01)
    bm = bmesh.new()
    _add_box(bm, (0, 0, 0.45), (0.55, 4.0, 0.90), 0)
    _add_box(bm, (0, 0, 0.92), (0.62, 4.0, 0.14), 1)
    me = bpy.data.meshes.new("SM_Bariyer_Celik_01")
    bm.to_mesh(me)
    bm.free()
    bar = bpy.data.objects.new("SM_Bariyer_Celik_01", me)
    bar.data.materials.append(m_steel)
    bar.data.materials.append(m_accent)
    box_uv(bar, 0.4, 0.4)
    link_to_col(bar, "PROPS")
    export_fbx([bar], os.path.join(OUT_PROP, "SM_Bariyer_Celik_01.fbx"))

    # 4. Summit victory gantry arch (SM_Zirve_Taki_01)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    for sx in (-1, 1):
        _add_box(bm, (sx * 6.8, 0, 4.2), (1.1, 1.4, 8.4), 0)
        _add_box(bm, (sx * 6.8, -0.74, 4.2), (0.45, 0.12, 8.4), 2)
    _add_box(bm, (0, 0, 7.6), (15.0, 1.5, 2.5), 0)
    # Front banner
    v0 = bm.verts.new((-5.8, -0.78, 6.5))
    v1 = bm.verts.new((5.8, -0.78, 6.5))
    v2 = bm.verts.new((5.8, -0.78, 8.7))
    v3 = bm.verts.new((-5.8, -0.78, 8.7))
    fb = bm.faces.new((v0, v1, v2, v3))
    fb.material_index = 1
    for lp, uvc in zip(fb.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
        lp[uv].uv = uvc
    # Back banner
    bv0 = bm.verts.new((5.8, 0.78, 6.5))
    bv1 = bm.verts.new((-5.8, 0.78, 6.5))
    bv2 = bm.verts.new((-5.8, 0.78, 8.7))
    bv3 = bm.verts.new((5.8, 0.78, 8.7))
    fb2 = bm.faces.new((bv0, bv1, bv2, bv3))
    fb2.material_index = 1
    for lp, uvc in zip(fb2.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
        lp[uv].uv = uvc
    me = bpy.data.meshes.new("SM_Zirve_Taki_01")
    bm.to_mesh(me)
    bm.free()
    arch = bpy.data.objects.new("SM_Zirve_Taki_01", me)
    for m in (m_steel, m_sign_z, m_accent):
        arch.data.materials.append(m)
    link_to_col(arch, "PROPS")
    export_fbx([arch], os.path.join(OUT_PROP, "SM_Zirve_Taki_01.fbx"))

    # 5. Faceted natural alpine mountain mass (SM_Dag_Kutle_01) with snow ridges & granite cliffs
    bm = bmesh.new()
    segs_x, segs_y = 28, 28
    verts = []
    for iy in range(segs_y + 1):
        row = []
        ny = (iy / segs_y) * 2.0 - 1.0
        for ix in range(segs_x + 1):
            nx = (ix / segs_x) * 2.0 - 1.0
            r = math.hypot(nx, ny)
            ridge = max(0.0, 1.0 - r * 0.96)
            crag = (
                math.sin(nx * 5.2 + ny * 3.1) * 0.14
                + math.cos(nx * 9.3 - ny * 7.4) * 0.08
                + math.sin(nx * 14.0 + ny * 11.2) * 0.04
            )
            h = max(0.0, (ridge ** 1.25) * 96.0 + ridge * crag * 58.0)
            row.append(bm.verts.new((nx * 115.0, ny * 115.0, h)))
        verts.append(row)
    for iy in range(segs_y):
        for ix in range(segs_x):
            f = bm.faces.new((verts[iy][ix], verts[iy][ix + 1], verts[iy + 1][ix + 1], verts[iy + 1][ix]))
            f.material_index = 0 if f.normal.z > 0.62 and f.calc_center_median().z > 24.0 else 1
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Dag_Kutle_01_LOD0")
    bm.to_mesh(me)
    bm.free()
    mtn = bpy.data.objects.new("SM_Dag_Kutle_01_LOD0", me)
    mtn.data.materials.append(m_snow)
    mtn.data.materials.append(m_rock)
    box_uv(mtn, 0.025, 0.025)
    link_to_col(mtn, "MOUNTAIN")
    ml1 = create_lod(mtn, "SM_Dag_Kutle_01_LOD1", 0.45, "MOUNTAIN")
    export_fbx([mtn, ml1], os.path.join(OUT_MTN, "SM_Dag_Kutle_01.fbx"))

    # 6. Alpine rock boulder (SM_Dag_Kaya_01)
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=4.5)
    rng = random.Random(123)
    for v in bm.verts:
        s = 0.72 + rng.random() * 0.52
        v.co.x *= s * 1.25
        v.co.y *= s * 0.95
        v.co.z = max(-1.2, v.co.z * s * 0.78)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Dag_Kaya_01")
    bm.to_mesh(me)
    bm.free()
    rock = bpy.data.objects.new("SM_Dag_Kaya_01", me)
    rock.data.materials.append(m_rock)
    box_uv(rock, 0.14, 0.14)
    link_to_col(rock, "MOUNTAIN")
    export_fbx([rock], os.path.join(OUT_MTN, "SM_Dag_Kaya_01.fbx"))

    # 7. Narrow snowy cliff-edge road module (SM_Dag_Kenar_Yol_01) & summit trail (SM_Dag_Zirve_Patika)
    m_mroad = make_mat("MAT_Asfalt_Dag", (0.25, 0.27, 0.30, 1.0), roughness=0.72,
                       base_tex="TEX_Asfalt_Dag_Base.png", normal_tex="TEX_Asfalt_Normal.png")
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    steps, length, width = 12, 26.0, 8.2
    hw = width * 0.5
    prev = None
    for i in range(steps + 1):
        t = i / steps
        x = math.sin(t * 0.55) * 3.8
        y = t * length
        z = t * 2.2
        vuv = y / 10.0
        pts = [(-hw - 1.6, y, z - 2.4), (-hw - 0.5, y, z + 0.18), (-hw, y, z), (hw, y, z), (hw + 1.2, y, z + 0.4)]
        vs = [bm.verts.new((px + x, py, pz)) for px, py, pz in pts]
        if prev is not None:
            pv, pvuv = prev
            for k in range(4):
                f = bm.faces.new((pv[k], vs[k], vs[k + 1], pv[k + 1]))
                f.material_index = 0 if k == 2 else (2 if k == 3 else 1)
                for lp, uvc in zip(f.loops, ((0, pvuv), (0, vuv), (1, vuv), (1, pvuv))):
                    lp[uv].uv = uvc
        prev = (vs, vuv)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("SM_Dag_Kenar_Yol_01")
    bm.to_mesh(me)
    bm.free()
    kr = bpy.data.objects.new("SM_Dag_Kenar_Yol_01", me)
    for m in (m_mroad, m_rock, m_snow):
        kr.data.materials.append(m)
    link_to_col(kr, "MOUNTAIN")
    export_fbx([kr], os.path.join(OUT_MTN, "SM_Dag_Kenar_Yol_01.fbx"))

    # Summit trail & plaza ring
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=32, radius1=32.0, radius2=28.0, depth=6.0,
                          matrix=Matrix.Translation((0, 0, -3.0)))
    for f in bm.faces:
        f.material_index = 0 if f.normal.z > 0.7 else 1
    me = bpy.data.meshes.new("SM_Dag_Zirve_Patika")
    bm.to_mesh(me)
    bm.free()
    zp = bpy.data.objects.new("SM_Dag_Zirve_Patika", me)
    zp.data.materials.append(m_snow)
    zp.data.materials.append(m_rock)
    box_uv(zp, 0.04, 0.04)
    link_to_col(zp, "MOUNTAIN")
    export_fbx([zp], os.path.join(OUT_MTN, "SM_Dag_Zirve_Patika.fbx"))


def render_showcase(path, loc, target, lens=35.0):
    world = bpy.context.scene.world or bpy.data.worlds.new("World")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.52, 0.66, 0.84, 1.0)
        bg.inputs["Strength"].default_value = 0.9
    if "ShowcaseSun" not in bpy.data.objects:
        sd = bpy.data.lights.new("ShowcaseSun", type="SUN")
        sd.energy = 3.8
        sd.color = (1.0, 0.95, 0.88)
        so = bpy.data.objects.new("ShowcaseSun", sd)
        so.rotation_euler = (math.radians(52), math.radians(12), math.radians(135))
        link_to_col(so, "STUDIO")
    cam = bpy.context.scene.camera
    if cam is None:
        cd = bpy.data.cameras.new("ShowcaseCam")
        cam = bpy.data.objects.new("ShowcaseCam", cd)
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

    build_remaining_roads()
    bldgs = build_buildings()
    render_showcase(r"c:\Users\PC\Desktop\oyun\Screenshots\Blender\buildings_lineup.png", (85.0, -96.0, 42.0), (85.0, 0.0, 22.0), 30.0)

    # Clear buildings before tree showcase render
    for o in list(get_col("BUILDINGS").objects):
        bpy.data.objects.remove(o, do_unlink=True)
    build_trees()
    render_showcase(r"c:\Users\PC\Desktop\oyun\Screenshots\Blender\trees_lineup.png", (12.0, -24.0, 7.5), (12.0, 0.0, 4.8), 38.0)

    build_props_and_mountain()
    bpy.ops.wm.save_as_mainfile(filepath=r"c:\Users\PC\Desktop\oyun\AgentScripts\group2_world_assets.blend")
    print("Group 2 complete.")


if __name__ == "__main__":
    run_all()
