# 背景モデル(FBX)の三角形を、Unityのワールド座標で書き出す(NavMeshを焼き直す前でも、今のマップの形が分かるように)
# 使い方: blender -b --factory-startup --python export_mesh.py -- <出力フォルダ> <fbx> [<fbx> ...]
# 出力: <名前>.tri (float32。三角形1つ = 9個の数) と <名前>.json (物ごとの名前と範囲)
# 背景モデルは Field_Common / BackgroundBuildings で原点に回転なしで置かれているので、モデルの座標がそのままワールド座標になる
import bpy, sys, os, json, array

args = sys.argv[sys.argv.index("--") + 1:]
out, files = args[0], args[1:]
os.makedirs(out, exist_ok=True)

for path in files:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    try:
        bpy.ops.wm.fbx_import(filepath=path)
    except Exception:
        bpy.ops.import_scene.fbx(filepath=path)
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    data, objects = array.array("f"), []
    for ob in bpy.context.scene.objects:
        if ob.type != "MESH":
            continue
        ev = ob.evaluated_get(deps)
        me = ev.to_mesh()
        me.calc_loop_triangles()
        # Blender(右手・Z上) → Unity(左手・Y上)
        vs = []
        for v in me.vertices:
            w = ob.matrix_world @ v.co
            vs.append((-w.x, w.z, -w.y))
        start = len(data) // 9
        for t in me.loop_triangles:
            for i in t.vertices:
                data.extend(vs[i])
        if vs:
            lo = [round(min(v[k] for v in vs), 2) for k in range(3)]
            hi = [round(max(v[k] for v in vs), 2) for k in range(3)]
            objects.append({"name": ob.name, "mesh": ob.data.name, "start": start, "count": len(data) // 9 - start, "min": lo, "max": hi})
        ev.to_mesh_clear()
    name = os.path.splitext(os.path.basename(path))[0]
    with open(os.path.join(out, name + ".tri"), "wb") as f:
        data.tofile(f)
    with open(os.path.join(out, name + ".json"), "w", encoding="utf-8") as f:
        json.dump(objects, f, ensure_ascii=False)
    print("EXPORT", name, "objects", len(objects), "tris", len(data) // 9,
          "min", [min(o["min"][k] for o in objects) for k in range(3)] if objects else None,
          "max", [max(o["max"][k] for o in objects) for k in range(3)] if objects else None)
