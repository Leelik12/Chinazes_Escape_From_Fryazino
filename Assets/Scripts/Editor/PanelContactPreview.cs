using System;
using System.IO;
using System.Linq;
using System.Reflection;
using RacingProject.Car;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RacingProject.EditorTools
{
    // A render-only lighting rig, not a Play Mode recording; does not spawn any inputs, AI, network, or motion SDK.
    public static class PanelContactPreview
    {
        private const int StageLayer = 30;
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        public static void ValidateAndRender()
        {
            RacingAvValidation.Run();
            Render();
        }

        public static void Render()
        {
            Debug.Log("PANEL_CONTACT_RENDER_START");
            CheckClassification();
            var city = EditorSceneManager.OpenScene("Assets/Scenes/SovietCity.unity", OpenSceneMode.Single);
            var car = city.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<CarDeformation>(true))
                .First(d => d.GetComponent<PlayerHealth>() != null);
            var sedanAsset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/EnemySedan.prefab");
            if (sedanAsset == null) throw new InvalidOperationException("Enemy sedan prefab is missing.");
            var stage = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(stage);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.22f, .27f, .36f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(.036f, .049f, .074f);
            RenderSettings.fogDensity = .018f;
            var tahoe = new GameObject("Tahoe / render geometry");
            var sedan = new GameObject("Sedan / render geometry");
            Bounds a = Dress(car.transform, tahoe.transform);
            Bounds b = Dress(sedanAsset.transform, sedan.transform);
            EditorSceneManager.CloseScene(city, true);
            SceneManager.SetActiveScene(stage);
            tahoe.transform.position = Vector3.down * a.min.y;
            sedan.transform.rotation = Quaternion.Euler(0f, -4f, 0f);
            sedan.transform.position = new Vector3(a.max.x - b.min.x + 0.10f, -b.min.y, a.size.z * .265f);
            float contactX = a.max.x;
            float contactZ = a.min.z + a.size.z * .43f;
            Vector3 spot = new Vector3(contactX, Mathf.Clamp(a.size.y * .37f, .49f, 1.15f), contactZ);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new InvalidOperationException("URP Lit is missing.");
            var asphaltSource = AssetDatabase.LoadAssetAtPath<Material>("Assets/Content/Roads/Materials/Road_AsphaltWorn.mat");
            var asphalt = asphaltSource != null ? new Material(asphaltSource) : new Material(lit);
            asphalt.SetFloat("_Smoothness", .47f);
            MakeCube("Pavement", new Vector3(0, -.13f, 8), new Vector3(68, .25f, 125), asphalt);
            Material pale = new Material(lit);
            pale.SetColor("_BaseColor", new Color(.36f,.325f,.25f));
            for (int i = -3; i <= 5; i++)
                MakeCube("Center line", new Vector3(a.min.x - 1.1f, .003f, i * 6.4f), new Vector3(.10f, .012f, 2.45f), pale);
            Material concrete = new Material(lit);
            concrete.SetColor("_BaseColor", new Color(.19f,.20f,.22f));
            for (int i = 0; i < 6; i++)
            {
                MakeCube("Yard wall", new Vector3(-9.5f, 1.4f, -5f + 6.1f * i), new Vector3(.27f, 2.8f, 5.85f), concrete);
                MakeCube("Posts", new Vector3(-9.44f, 1.50f, -8f + 6.1f * i), new Vector3(.55f, 3f, .61f), concrete);
            }

            Lamp(LightType.Directional, new Vector3(0,10,0), new Vector3(.9f,-1,.38f), new Color(.49f,.65f,.91f), .37f, 1f, 0);
            Lamp(LightType.Spot, new Vector3(-4.3f,7.2f,-1.7f), new Vector3(5,-7,4.2f), new Color(1f,.76f,.48f), 3.2f, 25f, 83);
            Lamp(LightType.Spot, new Vector3(5.5f,4.6f,3.8f), new Vector3(-5,-4,-1f), new Color(.71f,.81f,1f), 1.7f, 19f, 67);
            Lamp(LightType.Spot, new Vector3(1.0f,.84f,9f), new Vector3(.09f,-.2f,-1), new Color(1f,.76f,.57f), 1.0f, 18f, 53);

            var cue = tahoe.AddComponent<CarDeformation>();
            // No gameplay scene object is duplicated; the cue reader only needs a local crew identity.
            var hp = tahoe.AddComponent<PlayerHealth>();
            typeof(CarDeformation).GetField("crewHealth",Hidden).SetValue(cue,hp);
            Type vfxType = typeof(CarDeformation).Assembly.GetType("RacingProject.Car.SideContactVfx", true);
            Component vfx = tahoe.AddComponent(vfxType);
            vfxType.GetMethod("Bind",Hidden).Invoke(vfx,new object[]{cue});
            var writeCue = typeof(CarDeformation).GetMethod("ApplySideCue",Hidden);
            var tick = vfxType.GetMethod("Tick",Hidden);
            ParticleSystem particles = null;
            for (int i = 0; i < 7; i++)
            {
                var point = spot + new Vector3(0, .026f * Mathf.Sin(i), -.48f + i * .135f);
                writeCue.Invoke(cue,new object[]{tahoe.transform.InverseTransformPoint(point),Vector3.right,-Vector3.forward,.86f,Vector3.forward * 3f});
                tick.Invoke(vfx,new object[]{1f/60f});
                if (particles == null) particles = tahoe.GetComponentInChildren<ParticleSystem>(true);
                if (particles == null) throw new InvalidOperationException("The real side contact renderer did not create its particle system.");
                particles.Simulate(1f/60f,false,false,false);
            }
            foreach (Transform child in tahoe.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = StageLayer;
            foreach (Light light in tahoe.GetComponentsInChildren<Light>(true)) light.cullingMask = 1 << StageLayer;
            if (particles.particleCount <= 0) throw new InvalidOperationException("No contact particles to render.");

            var cameraObject = new GameObject("Proof / chase camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.cullingMask = 1 << StageLayer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.047f,.060f,.086f);
            camera.fieldOfView = 42f;
            camera.allowHDR = true;
            camera.nearClipPlane = .08f;
            camera.farClipPlane = 135f;
            camera.transform.position = spot + new Vector3(3.2f, 1.77f, -Mathf.Max(7.5f, a.size.z * .90f));
            camera.transform.LookAt(new Vector3(spot.x, spot.y + .15f, spot.z + .42f));
            Save(camera, "Logs/PanelContactNight.png", 1440,810);
            camera.fieldOfView = 43f;
            camera.transform.position = spot + new Vector3(1.6f, .67f, -3.2f);
            camera.transform.LookAt(spot + new Vector3(.1f, .12f, .45f));
            Save(camera, "Logs/PanelContactClose.png", 1280,720);
            Debug.Log($"PANEL_CONTACT_RENDER_PASS particles={particles.particleCount} Tahoe={a.size} Sedan={b.size}");
        }

        public static void CheckClassification()
        {
            if (CarDeformation.PanelContactIntensity(.93f,.08f,8.2f,1.3f) < .5f ||
                CarDeformation.PanelContactIntensity(-.93f,.08f,-8.2f,1.3f) < .5f ||
                CarDeformation.PanelContactIntensity(.08f,.1f,8.2f,1.3f) != 0f ||
                CarDeformation.PanelContactIntensity(.93f,.6f,8.2f,1.3f) != 0f ||
                CarDeformation.PanelContactIntensity(.93f,.08f,0f,11f) != 0f)
                throw new InvalidOperationException("Bilateral side classification / wall-bumper-ground rejection failed.");
        }

        private static Bounds Dress(Transform source, Transform root)
        {
            bool first = true;
            Bounds total = default;
            var lod0 = new System.Collections.Generic.HashSet<Renderer>();
            var distantLods = new System.Collections.Generic.HashSet<Renderer>();
            foreach (var group in source.GetComponentsInChildren<LODGroup>(true))
            {
                var levels = group.GetLODs();
                for (int i = 0; i < levels.Length; ++i)
                    foreach (var item in levels[i].renderers) (i == 0 ? lod0 : distantLods).Add(item);
            }
            foreach (var r in source.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.enabled || r.forceRenderingOff || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly ||
                    (distantLods.Contains(r) && !lod0.Contains(r)) ||
                    r.name.IndexOf("crack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.sharedMaterials.Any(m => m != null && m.shader != null &&
                        m.shader.name.IndexOf("Silhouette", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                var m = r.GetComponent<MeshFilter>();
                if (m == null || m.sharedMesh == null) continue;
                if ((r.transform.position - source.position).sqrMagnitude > 400f) continue;
                var part = new GameObject(r.name) { layer = StageLayer };
                part.transform.SetParent(root, false);
                Quaternion inv = Quaternion.Inverse(source.rotation);
                part.transform.localPosition = inv * (r.transform.position - source.position);
                part.transform.localRotation = inv * r.transform.rotation;
                part.transform.localScale = r.transform.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = m.sharedMesh;
                var copy = part.AddComponent<MeshRenderer>();
                copy.sharedMaterials = r.sharedMaterials;
                copy.shadowCastingMode = ShadowCastingMode.On;
                copy.receiveShadows = true;
                if (first) { total = copy.bounds; first = false; }
                else total.Encapsulate(copy.bounds);
            }
            if (first || total.size.sqrMagnitude < 0.1f) throw new InvalidOperationException("No render geometry for " + source.name);
            return total;
        }

        private static void MakeCube(string name, Vector3 pos, Vector3 scale, Material mat)
        {
            var o = GameObject.CreatePrimitive(PrimitiveType.Cube);
            o.name = name;
            o.layer = StageLayer;
            o.transform.SetPositionAndRotation(pos, Quaternion.identity);
            o.transform.localScale = scale;
            o.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static void Lamp(LightType type, Vector3 pos, Vector3 fwd, Color hue, float energy, float range, float angle)
        {
            var o = new GameObject("Proof / local light");
            o.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd,Vector3.up));
            Light l = o.AddComponent<Light>();
            l.type = type; l.cullingMask = 1<<StageLayer; l.color = hue; l.intensity = energy; l.range = range;
            if (type == LightType.Spot) l.spotAngle = angle;
        }

        private static void Save(Camera c, string path, int w, int h)
        {
            var rt = new RenderTexture(w,h,24,RenderTextureFormat.ARGB32);
            var t = new Texture2D(w,h,TextureFormat.RGB24,false);
            var before = RenderTexture.active;
            c.targetTexture=rt;
            Debug.Log("PANEL_CONTACT_CAMERA " + path);
            try
            {
                c.Render();
                RenderTexture.active=rt;
                t.ReadPixels(new Rect(0,0,w,h),0,0);
                File.WriteAllBytes(path,t.EncodeToPNG());
            }
            finally
            {
                c.targetTexture=null;
                RenderTexture.active=before;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(t);
            }
        }
    }
}
