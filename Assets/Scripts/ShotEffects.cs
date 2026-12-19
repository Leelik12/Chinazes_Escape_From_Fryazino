using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using RacingProject.Audio;
using RacingProject.Car;

namespace RacingProject
{
    // Общие визуальные эффекты выстрела для оружия игрока и врагов
    public static class ShotEffects
    {
        // Выстрел где-то в мире (у всех игроков): от него, например, взлетают вороны (CityBirds)
        public static event System.Action<Vector3> Fired;

        // Вспышка у дула и короткая подсветка
        public static void PlayMuzzle(MonoBehaviour owner, ParticleSystem muzzleFlash, Light muzzleLight, float lightDuration)
        {
            Fired?.Invoke(owner.transform.position);
            if (muzzleFlash != null && !ChaseContactFx.Muzzle(muzzleFlash.transform.position, muzzleFlash.transform.forward, owner is Enemy.EnemyGun))
                muzzleFlash.Play();
            if (muzzleLight != null && !ChaseContactFx.LightFlash(muzzleLight, lightDuration))
                owner.StartCoroutine(FlashLight(muzzleLight, lightDuration));
        }

        public enum HitSurface { Concrete, Metal, Dirt }
        private static readonly Collider[] surfaceHits = new Collider[24];

        // Из чего поверхность в точке попадания: машины, бочки и прочая техника — металл, террейн — грунт, остальное — камень
        public static HitSurface SurfaceAt(Vector3 point, Vector3 normal)
        {
            int count = Physics.OverlapSphereNonAlloc(point - normal * 0.05f, 0.12f, surfaceHits, ~0, QueryTriggerInteraction.Ignore);
            HitSurface result = HitSurface.Concrete;
            for (int i = 0; i < count; i++)
            {
                Collider collider = surfaceHits[i];
                if (collider is TerrainCollider) { result = HitSurface.Dirt; continue; }
                if (collider.attachedRigidbody != null || collider.GetComponentInParent<CarDeformation>() != null)
                    return HitSurface.Metal;
                PhysicsMaterial material = collider.sharedMaterial;
                if (material != null && material.name.Contains("Gravel")) result = HitSurface.Dirt;
            }
            return result;
        }

        // Пыль и искры в точке попадания, смещённые по нормали, чтобы не утонуть в поверхности. По металлу — только
        // искры, по грунту — только пыль. Звук попадания — по той же поверхности
        public static void SpawnImpact(GameObject dustPrefab, GameObject sparksPrefab, Vector3 point, Vector3 normal, float offset, float lifetime)
        {
            Vector3 position = point + normal * offset;
            if (normal.sqrMagnitude < .00001f) normal = Vector3.up;
            HitSurface surface = SurfaceAt(point, normal);
            if (!ChaseContactFx.Contact(surface, position, normal))
            {
                Quaternion rotation = Quaternion.LookRotation(normal);
                if (surface != HitSurface.Metal) SpawnTimed(dustPrefab, position, rotation, lifetime);
                if (surface != HitSurface.Dirt) SpawnTimed(sparksPrefab, position, rotation, lifetime);
            }
            SoundLibrary.Play(surface == HitSurface.Metal ? SoundLibrary.Sfx.HitMetal
                : surface == HitSurface.Dirt ? SoundLibrary.Sfx.HitDirt : SoundLibrary.Sfx.HitConcrete, point);
        }

        // Эффекты берутся из пула по префабу: при скорострельности пулемёта
        // Instantiate/Destroy на каждое попадание давали лишний мусор для GC
        private static readonly Dictionary<GameObject, Queue<PooledEffect>> pools = new Dictionary<GameObject, Queue<PooledEffect>>();

        private static void SpawnTimed(GameObject prefab, Vector3 position, Quaternion rotation, float lifetime)
        {
            if (prefab == null) return;

            if (!pools.TryGetValue(prefab, out var pool))
            {
                pool = new Queue<PooledEffect>();
                pools.Add(prefab, pool);
            }

            PooledEffect effect = null;
            // После перезагрузки сцены объекты из пула уничтожены — пропускаем их
            while (pool.Count > 0 && effect == null)
                effect = pool.Dequeue();

            if (effect == null)
            {
                GameObject instance = Object.Instantiate(prefab, position, rotation);
                effect = instance.AddComponent<PooledEffect>();
            }
            else
            {
                effect.transform.SetPositionAndRotation(position, rotation);
            }

            effect.Play(pool, lifetime);
        }

        // --- Трассеры ---

        // Материалы трассеров по цвету: яркость задаётся HDR-цветом материала, чтобы трассер ловил bloom
        private static readonly Dictionary<Color, Material> tracerMaterials = new Dictionary<Color, Material>();
        private static readonly Dictionary<Color, Material> enemyTracerMaterials = new Dictionary<Color, Material>();
        private static readonly Queue<Tracer> tracers = new Queue<Tracer>();

        // Светящийся отрезок летит от дула к точке попадания (или на дальность выстрела)
        public static void SpawnTracer(Vector3 from, Vector3 to, Color color) =>
            SpawnTracer(from, to, color, tracerMaterials, "Fx/Fx_Tracer", false);

        // A separate visual profile for NPC tracers. The player material, pooled line and path are unchanged.
        public static void SpawnEnemyTracer(Vector3 from, Vector3 to, Color color) =>
            SpawnTracer(from, to, color, enemyTracerMaterials, "Fx/Fx_EnemyTracerSoft", true);

        private static void SpawnTracer(Vector3 from, Vector3 to, Color color, Dictionary<Color, Material> materialCache,
            string resourcePath, bool npcProfile)
        {
            if (Tracer.ActiveCount >= 64 || (to-from).sqrMagnitude < .0025f) return;
            Material material = ChaseContactFx.RibbonMaterial();
            bool atlas = material != null;
            if (!atlas && (!materialCache.TryGetValue(color, out material) || material == null))
            {
                var source = Resources.Load<Material>(resourcePath);
                if (source == null) return;
                material = new Material(source);
                // Tone the NPC-only clone once, using the existing authored color as the cache key.
                Color tint = npcProfile ? new Color(color.r * 0.9f, color.g * 0.64f, color.b * 1.2f, color.a) : color;
                material.SetColor("_BaseColor", tint);
                materialCache[color] = material;
            }

            Tracer tracer = null;
            while (tracers.Count > 0 && tracer == null)
                tracer = tracers.Dequeue();
            if (tracer == null)
                tracer = new GameObject("Tracer").AddComponent<Tracer>();

            tracer.Launch(tracers, from, to, material, npcProfile, atlas, color);
        }

        // --- Следы от пуль ---

        // Следы — кольцевой буфер: самый старый след переезжает на место нового
        private const int MaxBulletHoles = 120;
        private static readonly List<Transform> bulletHoles = new List<Transform>();
        private static int nextBulletHole;
        private static Mesh quadMesh;
        private static Material holeMaterial;
        private static Material metalHoleMaterial;
        private static Material authoredMarks;
        private static MaterialPropertyBlock markBlock;
        private static readonly int MarkTile = Shader.PropertyToID("_Tile");

        // След остаётся только на неподвижном окружении: коллайдеры машин — упрощённые коробки,
        // и след на них висел бы в воздухе рядом с кузовом
        // На машинах (CarDeformation) след ложится на ближайшую вершину самой сетки кузова и едет вместе с ней
        public static void SpawnBulletHole(RaycastHit hit)
        {
            if (hit.collider == null) return;
            var listener = ActiveListener.Current;
            if (listener != null && (hit.point-listener.transform.position).sqrMagnitude > 100f*100f) return;
            if (holeMaterial == null)
            {
                holeMaterial = Resources.Load<Material>("Fx/Fx_HoleStone");
                metalHoleMaterial = Resources.Load<Material>("Fx/Fx_HoleMetal");
                authoredMarks = Resources.Load<Material>("Fx/ChaseContactMarks");
                if(authoredMarks!=null && !authoredMarks.shader.isSupported) authoredMarks=null;
                quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
                if (holeMaterial == null || quadMesh == null) return;
            }

            CarDeformation car = hit.collider.GetComponentInParent<CarDeformation>();
            if (car != null)
            {
                if (car.FindSurface(hit.point, -hit.normal, 0.6f, out Vector3 point, out Vector3 normal, out Transform parent))
                    PlaceHole(point, normal, parent, metalHoleMaterial != null ? metalHoleMaterial : holeMaterial, Random.Range(0.10f, 0.16f), HitSurface.Metal);
                return;
            }
            if (hit.rigidbody != null) return;
            if (hit.collider.GetComponentInParent<Unity.Netcode.NetworkObject>() != null) return;
            var kind = hit.collider is TerrainCollider ? HitSurface.Dirt : HitSurface.Concrete;
            PlaceHole(hit.point, hit.normal, null, holeMaterial, Random.Range(0.14f, 0.22f), kind);
        }

        private static void PlaceHole(Vector3 point, Vector3 normal, Transform parent, Material material, float size, HitSurface kind)
        {

            if (bulletHoles.Count < MaxBulletHoles)
                bulletHoles.Add(null);
            nextBulletHole %= bulletHoles.Count;
            Transform hole = bulletHoles[nextBulletHole];
            // После перезагрузки сцены следы уничтожены — создаём заново
            if (hole == null)
            {
                var go = new GameObject("BulletHole", typeof(MeshFilter), typeof(MeshRenderer));
                go.GetComponent<MeshFilter>().sharedMesh = quadMesh;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = holeMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                hole = go.transform;
                bulletHoles[nextBulletHole] = hole;
            }
            nextBulletHole++;

            var surfaceRenderer = hole.GetComponent<MeshRenderer>();
            surfaceRenderer.sharedMaterial = authoredMarks != null ? authoredMarks : material;
            if (authoredMarks != null)
            {
                if(markBlock==null) markBlock=new MaterialPropertyBlock();
                // Each pool slot has an original stamp; use the spatial hash as well so recycled slots vary.
                uint hash = ((uint)nextBulletHole * 2654435761u) ^ (uint)Mathf.RoundToInt(point.x * 17f + point.z * 11f);
                int tile = kind == HitSurface.Metal ? 6 + (int)(hash % 5) : (kind == HitSurface.Dirt ? 11 + (int)(hash % 5) : (int)(hash % 6));
                const float pad=1f/512f;
                markBlock.SetVector(MarkTile, new Vector4(.25f-2f*pad,.25f-2f*pad,tile%4*.25f+pad,tile/4*.25f+pad));
                surfaceRenderer.SetPropertyBlock(markBlock);
            }
            else surfaceRenderer.SetPropertyBlock(null);
            // Quad смотрит лицом в -Z, поэтому его Z направлен в поверхность
            hole.SetParent(null, false);
            Quaternion rotation = Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            hole.SetPositionAndRotation(point + normal * (parent != null ? 0.02f : 0.01f), rotation);
            hole.localScale = Vector3.one * size;
            if (parent != null) hole.SetParent(parent, true);
        }

        private static IEnumerator FlashLight(Light light, float duration)
        {
            light.enabled = true;
            yield return new WaitForSeconds(duration);
            light.enabled = false;
        }
    }
}
