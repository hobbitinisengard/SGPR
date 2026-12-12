"""Prepare the main mesh for Unity import. Run in Blender's Scripting workspace.

Open USAmodel.blend, open this script in the Text Editor and click Run Script.
Inspect the result, then save the blend manually and reimport it in Unity.
The script does not save files. Undo is available when run in the UI.

Triangulation avoids Unity's polygon tessellation of self-crossing boundaries.
It cannot infer the intended surface of a genuinely malformed polygon: inspect
the result for overlapping triangles, holes or a changed silhouette.
"""

import bpy
import bmesh


TARGET_NAME = "main"  # Object name OR mesh datablock name.
# In local Blender units squared. Zero removes only exactly zero-area faces.
MIN_FACE_AREA = 0.0


def repair_mesh(mesh):
    if mesh.library is not None:
        raise RuntimeError("Make the linked mesh local before repairing it.")
    if mesh.shape_keys is not None:
        raise RuntimeError("Mesh has shape keys; changing topology needs manual review.")

    before = len(mesh.polygons)
    # Validate a disposable copy so a failed operation leaves the source intact.
    temporary = mesh.copy()
    bm = bmesh.new()
    try:
        validated = temporary.validate(verbose=True, clean_customdata=False)
        bm.from_mesh(temporary)
        polygons_to_split = sum(len(face.verts) > 3 for face in bm.faces)
        bmesh.ops.triangulate(
            bm,
            faces=[face for face in bm.faces if len(face.verts) > 3],
            quad_method="BEAUTY",
            ngon_method="EAR_CLIP",
        )
        # Match the triangle cross-product area used by the output mesh.
        degenerate = [
            face for face in bm.faces
            if (face.verts[1].co - face.verts[0].co).cross(
                face.verts[2].co - face.verts[0].co
            ).length * 0.5 <= MIN_FACE_AREA
        ]
        removed = len(degenerate)
        if degenerate:
            bmesh.ops.delete(bm, geom=degenerate, context="FACES_ONLY")
        # Splitting overlapping polygons can create duplicate triangles.
        bm.to_mesh(temporary)
        validated_after = temporary.validate(verbose=False, clean_customdata=False)
        bm.clear()
        bm.from_mesh(temporary)
        if not bm.faces or any(len(face.verts) != 3 for face in bm.faces):
            raise RuntimeError("Repair did not produce a nonempty triangle mesh.")

        # Keep existing winding, material indices and loop data (including UVs).
        # Do not weld vertices or recalculate normals: track meshes may contain
        # separate coincident surfaces and intentionally oriented faces.
        bm.normal_update()
        bm.to_mesh(mesh)
        mesh.update()
        print(
            "[Unity mesh repair] {}: {} -> {} faces; triangulated {}; "
            "removed {} zero/small-area triangles; validation changed data: {}".format(
                mesh.name, before, len(mesh.polygons), polygons_to_split, removed,
                validated or validated_after
            )
        )
    finally:
        bm.free()
        bpy.data.meshes.remove(temporary)


def main():
    if MIN_FACE_AREA < 0:
        raise ValueError("MIN_FACE_AREA must be nonnegative.")
    if bpy.context.mode != "OBJECT":
        if not bpy.ops.object.mode_set.poll():
            raise RuntimeError("Switch to Object Mode before running this script.")
        bpy.ops.object.mode_set(mode="OBJECT")

    meshes = {
        obj.data for obj in bpy.data.objects
        if obj.type == "MESH"
        and (obj.name == TARGET_NAME or obj.data.name == TARGET_NAME)
    }
    if not meshes:
        raise RuntimeError("No mesh object or datablock named {!r}.".format(TARGET_NAME))

    for mesh in meshes:
        repair_mesh(mesh)

    if not bpy.app.background:
        bpy.ops.ed.undo_push(message="Prepare mesh for Unity import")
    print("[Unity mesh repair] Inspect the model, save manually, then reimport in Unity.")


if __name__ == "__main__":
    main()
