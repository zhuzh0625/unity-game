"""Export the authored swivel-gun hierarchy and measure its work and launch points."""
from mathutils import Vector


def _face_center(mesh, material_name, front):
    caps = [face for face in mesh.polygons if len(face.vertices) > 4 and
            mesh.materials[face.material_index].name.endswith(material_name)]
    extreme = max if front else min
    return extreme(caps, key=lambda face: face.center.x).center.copy()


def _vector(values):
    return {axis: round(float(value), 5) for axis, value in zip("xyz", values)}


def export_swivels(scene, ship, position, direction):
    """Keep the native base, yaw yoke, and pitch barrel as separate game mesh groups."""
    bases = [obj for obj in scene.objects if obj.get("role") == "swivel_gun" and not obj.hide_render]
    result = []
    for base in sorted(bases, key=lambda obj: (obj.matrix_world.translation.x, -obj["side"])):
        yoke, = base.children
        barrel, = yoke.children
        assert yoke["role"] == "swivel_yoke" and yoke["pivot_axis"] == "Z"
        assert barrel["role"] == "swivel_barrel" and barrel["pivot_axis"] == "Y"
        side = "Port" if base["side"] > 0 else "Starboard"
        name = "SwivelGun_" + base["station"].title() + "_" + side
        ship.add_object(base, name + "_Base")
        ship.add_object(yoke, name + "_Pivot", pivot=position(yoke.matrix_world.translation))
        ship.add_object(barrel, name + "_Barrel", pivot=position(barrel.matrix_world.translation))

        # The darkest front face and the rear rim of the main tube give the closed prop's axis.
        muzzle = _face_center(barrel.data, "炮口暗色", front=True)
        breech = _face_center(barrel.data, "蓝黑铁色", front=False)
        along = barrel.matrix_world.to_3x3()
        muzzle_forward = (along @ (muzzle - breech)).normalized()
        heading = Vector((muzzle_forward.x, muzzle_forward.y, 0)).normalized()
        tail = _face_center(barrel.data, "暗黄铜", front=False)
        station = barrel.matrix_world @ tail - .025 * heading
        result.append(dict(name=name, position=_vector(position(station)),
                           forward=_vector(direction(heading)),
                           muzzle=_vector(position(barrel.matrix_world @ muzzle)),
                           muzzleForward=_vector(direction(muzzle_forward))))
    return result
