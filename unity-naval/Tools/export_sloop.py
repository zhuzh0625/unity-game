"""Export Small_Sloop_R07_WeatheringTrial_Ammo.blend into the fleet used by the single-player game.

blender -b Small_Sloop_R07_WeatheringTrial_Ammo.blend --python-exit-code 1 -P Tools/export_sloop.py -- <Unity project root>
"""
import json
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from fleet_mesh import ShipMesh, boarding_ladder, ladder_name, source_identity, export_ammo_boxes, cannon_muzzle

source = Path(bpy.data.filepath)
assert source.name == "Small_Sloop_R07_WeatheringTrial_Ammo.blend" and bpy.app.background
design = source.parents[1]
sys.path.insert(0, str(design))
from ship_drawing import Ship
from fleet_swivel import export_swivels

spec = json.loads((design / "drawings/R03/model-spec.json").read_text(encoding="utf8"))
shape = Ship(spec)
hatch_aft, hatch_fore, hatch_y_min, hatch_y_max = spec["deck_fittings"]["grating_bounds_xy"]
out = Path(sys.argv[sys.argv.index("--") + 1]) / "Assets/Naval/Resources/Fleet/Sloop"
out.mkdir(parents=True, exist_ok=True)
scene = bpy.data.scenes["01 全船"]
assert scene["模型修订"] == "R07"
bpy.context.window.scene = scene
bpy.context.view_layer.update()
baseline = -spec["keel_lower_z_midship"]
ship = ShipMesh(offset=(0, baseline, 0))


def direction(blender):
    return (-blender[1], blender[2], blender[0])


def position(blender):
    return (-blender[1], blender[2] + baseline, blender[0])


def vector(values):
    return {axis: round(float(value), 5) for axis, value in zip("xyz", values)}


def marker(label, location, heading=(0, 0, 1)):
    return dict(name=label, position=vector(location), forward=vector(heading))


def split_export(obj, sections):
    """Retain evaluated bevels, source materials and normals when splitting moving parts."""
    deps = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(deps)
    full = bpy.data.meshes.new_from_object(evaluated, depsgraph=deps)
    chosen = [set() for _ in sections]
    for poly in full.polygons:
        for i, (_, _, predicate) in enumerate(sections):
            if predicate(poly, full):
                chosen[i].add(poly.index)
                break
        else:
            raise ValueError(obj.name)
    for (group, pivot, _), keep in zip(sections, chosen):
        assert keep, group
        mesh = full.copy()
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.index not in keep], context='FACES')
        bm.to_mesh(mesh)
        bm.free()
        part = bpy.data.objects.new("Export subset", mesh)
        scene.collection.objects.link(part)
        part.matrix_world = obj.matrix_world
        bpy.context.view_layer.update()
        ship.add_object(part, group, pivot=pivot)
        bpy.data.objects.remove(part, do_unlink=True)
        bpy.data.meshes.remove(mesh)
    bpy.data.meshes.remove(full)


def flag_variants(flag):
    selector = next(mod for mod in flag.modifiers if mod.type == 'NODES')
    menu = next(socket for socket in selector.node_group.interface.items_tree
                if getattr(socket, "socket_type", "") == "NodeSocketMenu")
    for group, label in (("FlagsPirate", "海盗旗"), ("FlagsBritish", "英国国旗")):
        getattr(selector.properties.inputs, menu.identifier).value = label
        flag.update_tag()
        bpy.context.view_layer.update()
        ship.add_object(flag, group, uv_layer="Cloth UV")


def export_visuals():
    for obj in list(scene.objects):
        name = obj.name
        if (obj.type not in ("MESH", "CURVE") or obj.hide_render or name == "摄影地面" or
                obj.get("role", "").startswith(("swivel_", "ammo_"))):
            continue
        if name == "燕尾短旗":
            flag_variants(obj)
        elif obj.get("role") == "boarding_ladder":
            ship.add_object(obj, ladder_name(obj))
        elif name.startswith("舵轮"):
            ship.add_object(obj, "Wheel", pivot=position(obj.matrix_world.translation))
        elif name == "手压水泵":
            pivot = obj.matrix_world @ Vector((.145, -.035, 1.087))
            def lever_face(poly, mesh):
                material = mesh.materials[poly.material_index].name
                if any(pigment in material for pigment in ("927049", "bf9864")):
                    return True
                # Outer segment of the iron toe forward of the stationary through-pin.
                return ("锻铁" in material and poly.center.x > .18 and poly.center.z > .99)
            split_export(obj, [("PumpLever0", position(pivot), lever_face),
                               ("PumpBody", (0, 0, 0), lambda p, m: True)])
        elif name.startswith(("主帆", "艏帆")) and name != "主帆桅环":
            main = name.startswith("主帆")
            head = spec["rig"]["main_sail"]["peak"] if main else spec["rig"]["jib"]["head"]
            ship.add_object(obj, "SailMain" if main else "SailJib", pivot=position(head))
        elif name.startswith(("左舷舷墙", "右舷舷墙")):
            side = "Port" if name.startswith("左") else "Starboard"
            split_export(obj, [
                ("INNER_" + side, (0, 0, 0), lambda p, m: m.materials[p.material_index].name == "舷墙内板"),
                ("HULL_" + side, (0, 0, 0), lambda p, m: True)])
        elif name.startswith(("左舷 · ", "右舷 · ")):
            ship.add_object(obj, "HULL_" + ("Port" if name.startswith("左") else "Starboard"))
        elif name.startswith(("艉封板", "横艉舷墙")):
            ship.add_object(obj, "HULL_Transom")
        elif obj.get("舷别"):
            ship.add_object(obj, "DeckGuns")
        elif obj.type == "CURVE":
            ship.add_object(obj, "Cordage")
        elif name == "格栅舱口":
            ship.add_object(obj, "HatchGrating")
        elif name.startswith("贯通露天甲板"):
            ship.add_object(obj, "WeatherDeck")
        else:
            ship.add_object(obj, "TimberAndFittings")


class Collision:
    def __init__(self):
        self.vertices = []
        self.triangles = []

    def quad(self, corners, outward):
        first = len(self.vertices)
        self.vertices.extend(corners)
        for indices in ((0, 1, 2), (0, 2, 3)):
            a, b, c = (Vector(corners[i]) for i in indices)
            normal = (b - a).cross(c - a)
            if normal.length_squared < 1e-12:
                continue
            if normal.dot(Vector(outward)) < 0:
                indices = indices[::-1]
            self.triangles.append(tuple(first + i for i in indices))

    def box(self, xlo, xhi, ylo, yhi, zlo, zhi):
        def ring(y):
            return [(xlo, y, zlo), (xhi, y, zlo), (xhi, y, zhi), (xlo, y, zhi)]
        bottom, top = ring(ylo), ring(yhi)
        self.quad(top, (0, 1, 0))
        for i, normal in enumerate(((0, 0, -1), (1, 0, 0), (0, 0, 1), (-1, 0, 0))):
            j = (i + 1) % 4
            self.quad((bottom[i], bottom[j], top[j], top[i]), normal)

    def write(self, name):
        ship.add_geometry("Collision_" + name, self.vertices, self.triangles)


def export_collision():
    deck, shell, furniture = Collision(), Collision(), Collision()
    # Keep the amidships collision samples used along the hull.
    stations = sorted(set(shape.xs + [6.36, hatch_aft, hatch_fore, 10.74]))
    for a, b in zip(stations, stations[1:]):
        for row in range(8):
            corners = []
            for z, ratio in ((a, row/4-1), (a, (row+1)/4-1),
                             (b, (row+1)/4-1), (b, row/4-1)):
                x = ratio * shape.breadth(z)
                corners.append((x, baseline + shape.surface(z, x), z))
            deck.quad(corners, (0, 1, 0))
        for side in (-1, 1):
            def hull(z, fraction):
                width, y = shape.half_section(z, fraction)
                return (side * width, y + baseline, z)
            profile = [f for f, _ in spec["section_profile"]]
            for lo, hi in zip(profile, profile[1:]):
                shell.quad((hull(a, lo), hull(b, lo), hull(b, hi), hull(a, hi)), (side, 0, 0))
            def rail(z, t, inner):
                if inner:
                    # Match the timber and cap, including the low gun notches.
                    x = max(0, shape.breadth(z) * (1-.02*t) - .06)
                    return side*x, baseline+shape.deck(z)+(shape.wall_height(z)+.04)*t, z
                return position(shape.wall(z, -side, t))
            for inner in (True, False):
                shell.quad((rail(a,0,inner), rail(b,0,inner), rail(b,1,inner), rail(a,1,inner)),
                           (-side if inner else side,0,0))
    # Seal the fixed lattice with one smooth step at the height of the slats.
    grating = scene.objects["格栅舱口"]
    heights = [position(grating.matrix_world @ Vector(v))[1] for v in grating.bound_box]
    deck.box(-hatch_y_max, -hatch_y_min, min(heights), max(heights), hatch_aft, hatch_fore)

    # Both sides of the transom stop incoming shots and the sailor at the stern.
    for lo, hi in zip(spec["section_profile"], spec["section_profile"][1:]):
        w0, y0 = shape.half_section(0, lo[0])
        w1, y1 = shape.half_section(0, hi[0])
        shell.quad([(-w0, baseline+y0, 0), (w0, baseline+y0, 0),
                    (w1, baseline+y1, 0), (-w1, baseline+y1, 0)], (0, 0, -1))
    w, y = shape.breadth(0), baseline + shape.deck(0)
    for z, top, normal in ((0,.55,-1), (.065,.59,1)):
        shell.quad([(-w,y,z),(w,y,z),(w,y+top,z),(-w,y+top,z)], (0,0,normal))

    # Low broad features follow the actual fittings.
    for name, inset in (("木质货物箱",0),("舵台 · 舵柱",.015),
                        ("左艏系缆桩",0),("右艏系缆桩",0)):
        obj = scene.objects[name]
        pts = [position(obj.matrix_world @ Vector(v)) for v in obj.bound_box]
        (xl,xh), (yl,yh), (zl,zh) = [(min(p[i] for p in pts), max(p[i] for p in pts)) for i in range(3)]
        furniture.box(xl+inset,xh-inset,yl,yh,zl+inset,zh-inset)
    for z, half, height in ((10.2,.185,3.3), (11.8,.15,1.02)):
        y = baseline + shape.surface(z,0)
        furniture.box(-half,half,y,y+height,z-half,z+half)
    for z in shape.guns:
        for side in (-1, 1):
            xl, xh = sorted(side*(shape.breadth(z)-inset) for inset in (.92, .10))
            y = baseline + shape.deck(z)
            furniture.box(xl,xh,y,y+.30,z-.23,z+.23)
    deck.write("WeatherDeck")
    shell.write("HullAndBulwarks")
    furniture.write("DeckFittings")


def hit(planks, z, y, side, inside):
    origin = Vector((z, 0 if inside else side * 4, y))
    ray = Vector((0, side if inside else -side, 0))
    hits = []
    for obj in planks:
        inverse = obj.matrix_world.inverted()
        found, at, normal, _ = obj.ray_cast(inverse @ origin, inverse.to_3x3() @ ray)
        if found:
            at = obj.matrix_world @ at
            normal = (inverse.transposed().to_3x3() @ normal).normalized()
            assert normal.dot(ray) < -.5, (obj.name, z, inside)
            hits.append(((at-origin).length, position(at), direction(normal)))
    if not hits:
        raise ValueError((z, y, side, inside))
    return min(hits)[1:]


def measurements():
    guns, inside, outside, stands = [], [], [], []
    muzzles = []
    for side, prefix in ((1,"P"),(-1,"S")):
        for i, z in enumerate(shape.guns):
            label = prefix + str(i + 1)
            obj, = [o for o in scene.objects if o.get("序号") == i+1 and o.get("舷别") == ("左" if side > 0 else "右")]
            muzzles.append(marker(label + "_Muzzle", position(cannon_muzzle(obj, side)), (-side, 0, 0)))
            # Breech interaction marker ahead of the player's chest, below the muzzle.
            gun = (z, side*(shape.breadth(z)-1.01), shape.deck(z)+.32)
            guns.append(marker(prefix+str(i+1), position(gun), (-side,0,0)))
    # The two drill breaches must be visible over the rail beside the solid ammunition
    # boxes. Keep the aft breach between the carriage and the box and the fore one beyond both.
    bays = ((1,4.32,-1), (2,8.0,1), (3,10.8,-1),
            (5,2.7,-1), (6,8.55,-1), (7,10.4,1), (4,15.48,1))
    for index, z, side in bays:
        prefix = "左舷" if side == 1 else "右舷"
        walls = [obj for obj in scene.objects if obj.name.startswith(prefix + "舷墙")]
        boards = [obj for obj in scene.objects if obj.name.startswith(prefix + " · ")]
        inner, normal = hit(walls,z,shape.deck(z)+.28,side,True)
        inside.append(marker("Inner breach "+str(index), inner, normal))
        # Avoid the narrow caulking seam passing this forward quarter at y=1.65.
        # The wider exterior split needs clearance from the adjacent aft repair bay.
        # The smaller interior patch sits 23 cm aft, on the exposed side of the crate.
        exterior_z = 4.55 if index == 1 else z
        outside.append(marker("Outer breach "+str(index), *hit(boards,exterior_z,1.69,side,False)))
        # From the open deck the low repair mark competes with the higher jib
        # sheet and breeches for the nearest interaction to the sailor's chest.
        foot_x = inner[0] + side * .48
        stands.append(marker("Repair stand "+str(index), (foot_x, baseline+shape.surface(z,foot_x), z), (-side,0,0)))
    deck = baseline + min(shape.deck(z) for z in shape.xs)
    crown = baseline + max(shape.surface(z,0) for z in shape.xs)
    max_height = baseline + max(shape.deck(z) + shape.wall_height(z) for z in shape.xs)
    widths = []
    for row in range(51):
        y = row * max_height / 50 - baseline
        for col in range(62):
            z = col * shape.length / 61
            bottom, edge, width = shape.bottom(z), shape.deck(z), shape.breadth(z)
            if y < bottom or edge <= bottom:
                value = 0
            elif y >= edge:
                value = width * (1 - .02 * min(1, (y-edge)/.55))
            else:
                value = width * shape.section_width((y-bottom)/(edge-bottom))
            widths.append(round(value, 4))
    helm = position(scene.objects["舵轮 · 八柄"].matrix_world.translation)
    pump = scene.objects["手压水泵"].matrix_world.translation
    # The jib sheet meets the deck beside the mast. The forward starboard bitt
    # is the anchor cable station on this open boat without a capstan drum.
    return dict(length=shape.length, beam=spec["max_beam_at_deck_edge"], dryDraft=1.65, dryHeight=.45,
                lowerDeck=deck, mainDeck=deck, upperDeck=deck, deckCrown=round(crown,5),
                holdAft=.08, holdFore=17.92, holdCeiling=deck-.16, liningInset=.06,
                lowerAft=0, lowerFore=shape.length, maxHullHeight=round(max_height,5), widths=widths,
                spawn=marker("Aft watch",position((1.25,-.45,shape.surface(1.25,-.45)))),
                helm=marker("Helm", (helm[0],helm[1],helm[2]-.10)),
                sails=marker("Jib sheet",position((10.86,.922,3.085))),
                capstan=marker("Anchor cable bitt",position((16.08,-.42,shape.surface(16.2,.42)+.43))),
                pumps=[marker("Pump handle",position(pump+Vector((-.73,-.035,1.24))))],
                wheelAxis=vector((0,0,1)),pumpAxis=vector((1,0,0)),
                guns=guns,gunMuzzles=muzzles,inside=inside,outside=outside,repairStands=stands)


data = measurements()
data["boardingLadders"] = [boarding_ladder(obj, scene.objects[("左" if obj["side"] > 0 else "右") + "舷扶手沿条"],
                                           shape.surface, baseline)
                           for obj in scene.objects if obj.get("role") == "boarding_ladder"]
assert len(data["boardingLadders"]) == 2
data.update(source_identity(source))
data["ammoBoxes"], data["ammoBoxStands"] = export_ammo_boxes(scene, ship, position, out, 4)
export_visuals()
export_collision()
data["swivelGuns"] = export_swivels(scene, ship, position, direction)
assert len(data["swivelGuns"]) == 2
ship.write(out / "Model.r13mesh")
(out / "Rig.json").write_text(json.dumps(data, separators=(",", ":")), encoding="utf8")
print("R07 sloop exported", out, len(data["guns"]), "guns,", len(data["inside"]), "breach pairs")
