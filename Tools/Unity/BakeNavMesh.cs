// Перепечка автомобильного NavMesh в сцене SovietCity (execute_code в Unity Editor, C# 6).
// NavMeshSurface собирает физические коллайдеры, но не видит экземпляры деревьев террейна.
// Временные боксы сохраняют существующие вырезы под деревьями и кустами в данных NavMesh.
// SetTerrainObstacles в сцене выключен: создавать те же препятствия при запуске игры не нужно.
// После изменения рельефа или расстановки растительности запечь заново этим скриптом.
// Категории Road / Walkable задаёт NavMeshModifier на Environment/Roads.
var root = GameObject.Find("Environment/NavMesh Surface");
var surf = root != null ? root.GetComponent<Unity.AI.Navigation.NavMeshSurface>() : null;
var terrain = Terrain.activeTerrain;
if (surf == null || terrain == null || terrain.terrainData == null ||
    surf.gameObject.scene.name != "SovietCity" || terrain.gameObject.scene != surf.gameObject.scene)
    throw new System.InvalidOperationException("Open SovietCity with its NavMesh Surface and Terrain before baking.");
if (surf.useGeometry != UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders ||
    surf.collectObjects != Unity.AI.Navigation.CollectObjects.All || (surf.layerMask.value & 1) == 0)
    throw new System.InvalidOperationException("The city bake requires all objects, physics colliders and the Default layer.");

var data = surf.navMeshData;
string path = AssetDatabase.GetAssetPath(data);
if (data == null || string.IsNullOrEmpty(path))
    throw new System.InvalidOperationException("Assign the existing city NavMesh asset before baking.");

var td = terrain.terrainData;
var trees = td.treeInstances;
var tmp = new GameObject("TmpTreeObstacles");
UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(tmp, surf.gameObject.scene);
var t = System.Diagnostics.Stopwatch.StartNew();
try
{
    foreach (var ti in trees)
    {
        var world = Vector3.Scale(ti.position, td.size) + terrain.GetPosition();
        var go = new GameObject("t");
        go.transform.SetParent(tmp.transform, false);
        go.transform.position = world + Vector3.up * 3f;
        var box = go.AddComponent<BoxCollider>();
        box.size = new Vector3(1.4f, 6f, 1.4f) * Mathf.Max(0.6f, ti.widthScale);
    }
    Physics.SyncTransforms();
    surf.BuildNavMesh();
}
finally
{
    UnityEngine.Object.DestroyImmediate(tmp);
}

// Копируем результат в существующий ассет: GUID и ссылка сцены не меняются.
var baked = surf.navMeshData;
if (baked == null || baked == data)
    throw new System.InvalidOperationException("City NavMesh bake did not produce new data.");
surf.RemoveData();
surf.navMeshData = data;
try
{
    EditorUtility.CopySerialized(baked, data);
    EditorUtility.SetDirty(data);
    AssetDatabase.SaveAssets();
}
finally
{
    surf.AddData();
    UnityEngine.Object.DestroyImmediate(baked);
}
return "baked in " + t.Elapsed.TotalSeconds.ToString("0.0") + " s, trees " + trees.Length + ", asset " + path;
