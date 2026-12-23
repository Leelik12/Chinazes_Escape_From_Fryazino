using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using RacingProject.Audio;
using RacingProject.Network;
using RacingProject.Props;

namespace RacingProject.Effects
{
    // Уличные фонари: большинство горит (натрий — тёплый, ртуть — холодный), часть мигает, часть разбита.
    // Состояние фонаря зависит только от его позиции, поэтому у обоих игроков одно и то же.
    // У горящего — светящийся плафон (виден сквозь туман) и слабый конус света в воздухе; настоящий свет
    // (прожектор вниз, без теней) — только у maxLights ближайших к слушателю, остальные дорого и издалека не видны.
    // Сбитый машиной фонарь (наклон больше 35°) гаснет со снопом искр
    public class StreetLights : MonoBehaviour
    {
        [SerializeField] private Transform[] lamps = new Transform[0];
        [Tooltip("Плафон в координатах фонаря")]
        [SerializeField] private Vector3 headOffset = new Vector3(0f, 15.6f, 4.0f);
        [SerializeField] private Material glowMaterial;
        [SerializeField] private Material beamMaterial;
        [SerializeField] private ParticleSystem sparks;

        [Header("Свет")]
        [SerializeField] private int maxLights = 32;
        [SerializeField] private float intensity = 450f;
        [SerializeField] private float range = 34f;
        [SerializeField] private float spotAngle = 120f;
        [SerializeField] private Color sodium = new Color(1f, 0.68f, 0.36f);
        [SerializeField] private Color mercury = new Color(0.72f, 0.86f, 1f);
        [SerializeField, Range(0f, 1f)] private float mercuryShare = 0.3f;
        [SerializeField, Range(0f, 1f)] private float flickerShare = 0.15f;
        [SerializeField, Range(0f, 1f)] private float brokenShare = 0.15f;
        [SerializeField] private float glowSize = 2.2f;
        [SerializeField] private float beamLength = 15f;
        [SerializeField] private float beamRadius = 6f;
        [SerializeField, Range(0f, 1f)] private float beamAlpha = 0.1f;

        private enum State { On, Flicker, Broken }

        private class Lamp
        {
            public Transform root;
            public State state;
            public Color color;
            public float seed;
            public Renderer glow;
            public Renderer beam;
            public Color glowColor, beamColor;
            public bool wroteGlow, wroteBeam;
            public Vector3 restBase;
            public Vector3 restUp;
            public Quaternion restRotation;
            public Rigidbody body;
            public ushort slot;
            public float level = 1f;
            public bool knocked;
            public bool wasKinematic, passive;
            public bool hasPublished, hasRemotePose, pendingTrip;
            public float nextPublish;
            public PropNetwork.StreetLampPose published, remote;
            public Vector3 tripHead, tripForward;
        }

        private static readonly int ColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BeamColorId = Shader.PropertyToID("_Color");
        private readonly List<Lamp> all = new List<Lamp>();
        private readonly List<Light> pool = new List<Light>();
        private readonly List<Lamp> nearest = new List<Lamp>();
        private MaterialPropertyBlock block;
        private Mesh quad;
        private Mesh cone;
        private float nextSort;
        private static StreetLights local;
        private Lamp[] bySlot;
        private PropNetwork remoteNetwork;
        private PropNetwork authority;

        internal static StreetLights InScene(UnityEngine.SceneManagement.Scene scene) =>
            local != null && local.gameObject.scene == scene ? local : null;
        private static readonly Color SkyTint = new Color(.48f,.64f,.83f);
        internal static Color ContactTint(Vector3 point)
        {
            if (!local || !local.isActiveAndEnabled) return SkyTint;
            float best = 22f*22f; Color tint=SkyTint;
            foreach (Lamp l in local.nearest)
            {
                if (!l.root || l.knocked || l.level<.1f) continue;
                Vector3 v=l.root.TransformPoint(local.headOffset)-point;v.y*=.4f;
                float d=v.sqrMagnitude;if(d>=best)continue;
                best=d;tint=Color.Lerp(SkyTint,l.color,.77f*(1f-Mathf.Sqrt(d)/22f)*l.level);
            }
            return tint;
        }
        private void OnDestroy()
        {
            if (local==this) local=null;
            if(quad)Destroy(quad); if(cone)Destroy(cone);
        }

        private void Awake()
        {
            local=this;
            bySlot = new Lamp[lamps.Length];
            for (int i = 0; i < lamps.Length; i++)
            {
                Transform root = lamps[i];
                if (root == null) continue;
                Vector3 p = root.position;
                // Детерминированный «случай» по позиции: одинаков у обоих игроков
                float h = Hash(p.x * 0.731f + p.z * 1.379f);
                var lamp = new Lamp
                {
                    root = root,
                    restBase = root.position,
                    restUp = root.up,
                    restRotation = root.rotation,
                    body = root.GetComponent<Rigidbody>(),
                    slot = (ushort)i,
                    seed = Hash(p.z * 0.517f - p.x * 0.913f) * 100f,
                    state = h < brokenShare ? State.Broken : h < brokenShare + flickerShare ? State.Flicker : State.On,
                    color = Hash(p.x * 2.17f + p.z * 0.29f) < mercuryShare ? mercury : sodium,
                };
                lamp.wasKinematic = lamp.body != null && lamp.body.isKinematic;
                bySlot[i] = lamp;
                all.Add(lamp);
                SetPassive(lamp, !LocalPlayerRole.SimulatesPhysics);
            }
        }

        private void Start()
        {
            if (GetComponent<CityStreetResponse>() == null) gameObject.AddComponent<CityStreetResponse>();
            block = new MaterialPropertyBlock();
            quad = BuildQuad();
            cone = Searchlight.BuildCone(beamLength, beamRadius, beamAlpha);
            foreach (Lamp lamp in all)
                if (lamp.root != null && lamp.state != State.Broken)
                {
                    CreateVisuals(lamp);
                    if (lamp.knocked)
                    {
                        if (lamp.glow != null) lamp.glow.enabled = false;
                        if (lamp.beam != null) lamp.beam.enabled = false;
                    }
                }
            for (int i = 0; i < Mathf.Clamp(maxLights, 0, 20); i++)
            {
                var go = new GameObject("StreetLight " + i);
                go.transform.SetParent(transform, false);
                var light = go.AddComponent<Light>();
                light.type = LightType.Spot;
                light.shadows = LightShadows.None;
                light.range = range;
                light.spotAngle = spotAngle;
                light.innerSpotAngle = spotAngle * 0.4f;
                light.enabled = false;
                pool.Add(light);
            }
        }

        private static float Hash(float x)
        {
            float s = Mathf.Sin(x * 12.9898f) * 43758.5453f;
            return s - Mathf.Floor(s);
        }

        private void CreateVisuals(Lamp lamp)
        {
            var head = new GameObject("LampGlow");
            head.transform.SetParent(lamp.root, false);
            head.transform.localPosition = headOffset;
            head.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            if (glowMaterial != null)
            {
                head.AddComponent<MeshFilter>().sharedMesh = quad;
                var renderer = head.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = glowMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                head.transform.localScale = Vector3.one * glowSize;
                lamp.glow = renderer;
            }
            if (beamMaterial != null)
            {
                var beam = new GameObject("LampBeam", typeof(MeshFilter), typeof(MeshRenderer));
                beam.transform.SetParent(lamp.root, false);
                beam.transform.localPosition = headOffset - Vector3.up * 0.2f;
                beam.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                beam.GetComponent<MeshFilter>().sharedMesh = cone;
                var renderer = beam.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = beamMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                lamp.beam = renderer;
            }
        }

        // Квадрат 1×1, смотрит вниз после поворота на 90° по X
        private static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "LampGlowQuad" };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void SetPassive(Lamp lamp, bool passive)
        {
            if (lamp.passive == passive) return;
            lamp.passive = passive;
            if (lamp.body != null)
            {
                lamp.body.isKinematic = passive || lamp.wasKinematic;
                if (!lamp.body.isKinematic) lamp.body.Sleep();
            }
        }

        internal void BindRemote(PropNetwork source)
        {
            if (source == null || !source.TracksStreetLamps || source.IsServer || bySlot == null ||
                source.gameObject.scene != gameObject.scene || remoteNetwork == source) return;
            remoteNetwork = source;
            foreach (Lamp lamp in all)
            {
                SetPassive(lamp, true);
                ResetRemote(lamp);
            }
            for (int i = 0; i < source.StreetLampPoseCount; i++)
                ApplyRemote(source, source.GetStreetLampPose(i), true);
        }

        internal void UnbindRemote(PropNetwork source)
        {
            if (remoteNetwork != source) return;
            remoteNetwork = null;
            foreach (Lamp lamp in all) ResetRemote(lamp);
        }

        private static void SetPose(Lamp lamp, Vector3 position, Quaternion rotation)
        {
            if (lamp.body != null)
            {
                lamp.body.position = position;
                lamp.body.rotation = rotation;
            }
            lamp.root.SetPositionAndRotation(position, rotation);
        }

        private static void ResetRemote(Lamp lamp)
        {
            lamp.knocked = lamp.hasRemotePose = lamp.pendingTrip = false;
            if (lamp.root != null) SetPose(lamp, lamp.restBase, lamp.restRotation);
        }

        internal void ApplyRemote(PropNetwork source, PropNetwork.StreetLampPose pose, bool snapshot)
        {
            if (source != remoteNetwork || pose.Slot >= bySlot.Length) return;
            Lamp lamp = bySlot[pose.Slot];
            if (lamp == null || lamp.root == null) return;
            lamp.hasRemotePose = true;
            lamp.remote = pose;
            if (snapshot) SetPose(lamp, pose.Position, pose.Rotation);
            if (!lamp.knocked && pose.Knocked && !snapshot && lamp.state != State.Broken)
            {
                lamp.pendingTrip = true;
                lamp.tripHead = pose.Position + pose.Rotation * Vector3.Scale(headOffset, lamp.root.lossyScale);
                lamp.tripForward = pose.Rotation * Vector3.forward;
            }
            lamp.knocked = pose.Knocked;
            if (lamp.knocked) lamp.level = 0f;
        }

        private static void AnimateRemote(Lamp lamp, float alpha)
        {
            if (!lamp.hasRemotePose || alpha <= 0f) return;
            var target = lamp.remote;
            Vector3 p = lamp.root.position;
            Quaternion r = lamp.root.rotation;
            bool closePosition = (p-target.Position).sqrMagnitude <= .0001f;
            bool closeRotation = Mathf.Abs(Quaternion.Dot(r,target.Rotation)) >= .999999f;
            if (closePosition && closeRotation && p.Equals(target.Position) && r.Equals(target.Rotation)) return;
            SetPose(lamp,
                closePosition ? target.Position : Vector3.Lerp(p, target.Position, alpha),
                closeRotation ? target.Rotation : Quaternion.Slerp(r, target.Rotation, alpha));
        }

        private void AdvanceLocal(Lamp lamp, float time)
        {
            Vector3 p = lamp.root.position;
            Quaternion r = lamp.root.rotation;
            bool tripped = !lamp.knocked && (Vector3.Dot(lamp.restUp, lamp.root.up) < .866f ||
                (p-lamp.restBase).sqrMagnitude > 1.56f);
            if (tripped)
            {
                lamp.knocked = true;
                if (lamp.state != State.Broken)
                {
                    lamp.pendingTrip = true;
                    lamp.tripHead = lamp.root.TransformPoint(headOffset);
                    lamp.tripForward = lamp.root.forward;
                }
            }
            if (authority == null) return;
            var last = lamp.published;
            bool settled = lamp.body == null || lamp.body.isKinematic || lamp.body.IsSleeping();
            bool moved = (p-(lamp.hasPublished ? last.Position : lamp.restBase)).sqrMagnitude > .0009f ||
                Mathf.Abs(Quaternion.Dot(r, lamp.hasPublished ? last.Rotation : lamp.restRotation)) < .99998f;
            bool tripChanged = lamp.knocked && (!lamp.hasPublished || !last.Knocked);
            bool justSettled = settled && lamp.hasPublished && !last.Settled;
            if (!tripChanged && !justSettled && (!moved || time < lamp.nextPublish)) return;
            var next = new PropNetwork.StreetLampPose(lamp.slot, p, r, lamp.knocked, settled);
            authority.PublishStreetLampPose(next);
            lamp.published = next;
            lamp.hasPublished = true;
            lamp.nextPublish = time + .075f;
        }

        private void PlayKnockFeedback(Lamp lamp, Vector3 eye, bool vr)
        {
            if (!lamp.pendingTrip) return;
            lamp.pendingTrip = false;
            Vector3 head = lamp.tripHead;
            CityStreetResponse.Glint(head, Vector3.up + lamp.tripForward * .3f, 1.05f, true);
            if (sparks != null && (head-eye).sqrMagnitude < 58f*58f)
            {
                sparks.transform.position = head;
                sparks.Emit(vr ? 12 : 22);
            }
            if ((head-eye).sqrMagnitude < 72f*72f)
                SoundLibrary.Play(SoundLibrary.Sfx.Glass, head, .8f);
        }

        private void Update()
        {
            float time = Time.time;
            float nightPower = Mathf.Max(Mathf.Lerp(.08f, 1f, Mathf.SmoothStep(0f, 1f, TimeOfDay.Night)), WeatherController.Current == 2 ? .35f : WeatherController.Current == 1 ? .2f : 0f);
            Vector3 eye=ActiveListener.Position; bool vr=RacingProject.Management.ViewModeService.IsVR;
            int lightBudget=vr?10:20;
            var network = PropNetwork.Instance;
            if (network != null && (network.gameObject.scene != gameObject.scene || !network.TracksStreetLamps))
                network = null;
            bool client = !LocalPlayerRole.SimulatesPhysics;
            if (client && network != null) BindRemote(network);
            else if (!ReferenceEquals(remoteNetwork, null)) UnbindRemote(remoteNetwork);
            var publisher = !client && network != null && network.IsServer ? network : null;
            if (authority != publisher)
            {
                authority = publisher;
                foreach (Lamp lamp in all)
                {
                    lamp.hasPublished = false;
                    lamp.nextPublish = 0f;
                }
            }
            float alpha = client ? 1f-Mathf.Exp(-16f*Time.deltaTime) : 0f;
            foreach (Lamp lamp in all)
            {
                if (lamp.root == null) continue;
                SetPassive(lamp, client);
                if (client) AnimateRemote(lamp, alpha);
                else AdvanceLocal(lamp, time);
                PlayKnockFeedback(lamp, eye, vr);
                if (lamp.state == State.Broken) continue;
                lamp.level = lamp.knocked ? 0f : lamp.state == State.Flicker ? Flicker(time, lamp.seed) : 1f;
                SetVisual(lamp, (lamp.root.position-eye).sqrMagnitude, vr);
            }

            if (time >= nextSort)
            {
                nextSort = time + 0.5f;
                SortNearest();
            }
            for (int i = 0; i < pool.Count; i++)
            {
                Light light = pool[i];
                if (i >= lightBudget || i >= nearest.Count || !nearest[i].root || nearest[i].level <= 0.01f)
                {
                    light.enabled = false;
                    continue;
                }
                Lamp lamp = nearest[i];
                light.enabled = true;
                light.transform.SetPositionAndRotation(lamp.root.TransformPoint(headOffset - Vector3.up * 0.3f), lamp.root.rotation * Quaternion.Euler(90f, 0f, 0f));
                light.color = lamp.color;
                float d=(lamp.root.position-eye).magnitude;
                float farFade=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(vr?58f:82f,vr?86f:120f,d));
                light.intensity = intensity * lamp.level * farFade * nightPower; light.enabled=farFade>.005f;
            }
        }

        // Неисправная лампа: подолгу горит, потом трещит сериями вспышек и гаснет на секунду-две
        private static float Flicker(float time, float seed)
        {
            float slow = Mathf.PerlinNoise(time * 0.35f, seed);
            float ballast = Mathf.SmoothStep(.35f, 1f, Mathf.InverseLerp(.25f,.55f,slow));
            return ballast * (.92f + .08f * Mathf.PerlinNoise(time*2.7f,seed+7f));
        }

        private void SetVisual(Lamp lamp, float distanceSq, bool vr)
        {
            // The two renderers belong exclusively to this lamp. Keep its continuous fades
            // and flicker; avoid native uploads for unchanged colours and for hidden beams.
            if (lamp.glow != null)
            {
                bool show = lamp.level > .01f;
                if (show)
                {
                    Color g = lamp.color * (Mathf.Lerp(.25f, 4.1f, TimeOfDay.Night) * lamp.level);
                    g.a = Mathf.Clamp01(lamp.level);
                    SetLampColor(lamp.glow, ColorId, g, ref lamp.glowColor, ref lamp.wroteGlow);
                }
                if (lamp.glow.enabled != show) lamp.glow.enabled = show;
            }
            if (lamp.beam != null)
            {
                float radius = vr ? 78f : 125f;
                float vis = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius * radius * .32f, radius * radius, distanceSq));
                bool show = vis > .04f && lamp.level > .05f;
                if (show)
                {
                    float humidity = (WeatherController.Current == 2 ? 1.18f : WeatherController.Current == 1 ? .88f : .38f) * Mathf.Lerp(.08f, 1f, TimeOfDay.Night);
                    SetLampColor(lamp.beam, BeamColorId, lamp.color * (lamp.level * vis * humidity),
                        ref lamp.beamColor, ref lamp.wroteBeam);
                }
                if (lamp.beam.enabled != show) lamp.beam.enabled = show;
            }
        }

        private void SetLampColor(Renderer target, int property, Color value, ref Color previous, ref bool initialized)
        {
            // Color.Equals compares the actual components, unlike the approximate == operator.
            if (initialized && previous.Equals(value)) return;
            block.Clear();
            block.SetColor(property, value);
            target.SetPropertyBlock(block);
            previous = value;
            initialized = true;
        }

        private void SortNearest()
        {
            Vector3 eye = ActiveListener.Position;
            nearest.Clear();
            foreach (Lamp lamp in all)
                if (lamp.root != null && lamp.state != State.Broken && !lamp.knocked)
                    nearest.Add(lamp);
            nearest.Sort((a, b) => (a.root.position - eye).sqrMagnitude.CompareTo((b.root.position - eye).sqrMagnitude));
            if (nearest.Count > pool.Count) nearest.RemoveRange(pool.Count, nearest.Count - pool.Count);
        }
    }
}
