using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Car
{
    // One world-space emitter and one contact light per crew car, allocated only on first contact.
    // The effect never adds camera impulses, collisions or changes to handling/damage.
    internal sealed class SideContactVfx : MonoBehaviour
    {
        private CarDeformation source;
        private ParticleSystem sparks;
        private Material filament;
        private Light glow;
        private Vector3 previousPoint, previousNormal;
        private float credit, lightLevel;
        private bool flowing;

        internal void Bind(CarDeformation deformation) => source = deformation;

        private void LateUpdate() => Tick(Time.deltaTime);

        private void Tick(float dt)
        {
            if (source == null || !source.TryGetSideContact(out var point, out var normal, out var tangent, out float strength))
            {
                flowing = false;
                credit = 0f;
                FadeLight();
                return;
            }

            // Match the source car rather than leaving sparks fixed in the world when the host sample is between packets.
            float step = Mathf.Min(dt, 0.045f);
            if (step <= 0f) return;
            if (sparks == null && !Create()) return;
            bool starting = !flowing || Vector3.Dot(previousNormal, normal) < 0.45f || (point - previousPoint).sqrMagnitude > 7f;
            Vector3 from = starting ? point : previousPoint;
            previousPoint = point;
            previousNormal = normal;
            flowing = true;
            credit = Mathf.Min(6f, credit + step * Mathf.Lerp(24f, 85f, strength));
            int amount = Mathf.Min(sparks.main.maxParticles - sparks.particleCount, Mathf.FloorToInt(credit) + (starting ? 4 : 0));
            credit -= Mathf.Floor(credit);
            Vector3 carry = source.SideContactCarrier;
            for (int i = 0; i < amount; ++i)
            {
                float a = Unit(), b = Unit(), c = Unit();
                Vector3 origin = Vector3.Lerp(from, point, (i + 1f) / (amount + 1f));
                // Hot metal peels along the seam, with only a small outward fan and gravity on the tail.
                Vector3 velocity = carry * 0.48f + tangent * Mathf.Lerp(3.2f, 10.4f, a) +
                    normal * Mathf.Lerp(0.65f, 2.4f, b) + source.transform.up * Mathf.Lerp(-2.2f, 0.65f, c);
                var emit = new ParticleSystem.EmitParams
                {
                    position = origin + normal * (0.045f + b * 0.065f),
                    velocity = velocity,
                    startLifetime = Mathf.Lerp(0.09f, 0.25f, c),
                    startSize = Mathf.Lerp(0.012f, 0.043f, b) * Mathf.Lerp(0.75f, 1.12f, strength),
                    startColor = Color.Lerp(new Color(1f, 0.38f, 0.07f), new Color(1f, 0.88f, 0.57f), a),
                    randomSeed = rng
                };
                sparks.Emit(emit, 1);
            }

            // Short, stable warm bounce on the doors and at road level, not a screen flash.
            if (glow != null)
            {
                glow.transform.position = point + normal * 0.30f + source.transform.up * 0.07f;
                lightLevel = Mathf.MoveTowards(lightLevel, Mathf.Lerp(0.20f, 0.72f, strength), step * 9f);
                glow.intensity = lightLevel;
                glow.enabled = true;
            }
        }

        private uint rng = 0xbe3c1f75u;
        private float Unit()
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return (rng >> 8) * (1f / 16777216f);
        }

        private bool unavailable;
        private bool Create()
        {
            if (unavailable) return false;
            Shader shader = Resources.Load<Shader>("Fx/PanelContactFilament");
            if (shader == null || !shader.isSupported) { unavailable = true; return false; }
            filament = new Material(shader) { name = "Panel contact / hot metal", hideFlags = HideFlags.DontSave };

            var node = new GameObject("Panel contact / spark filaments");
            node.transform.SetParent(transform, false);
            sparks = node.AddComponent<ParticleSystem>();
            sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = sparks.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Shape;
            main.gravityModifier = 0.65f;
            main.maxParticles = 48;
            var emission = sparks.emission; emission.enabled = false;
            var shape = sparks.shape; shape.enabled = false;
            var life = new Gradient();
            life.SetKeys(new[] {
                new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.49f, 0.10f), 0.56f),
                new GradientColorKey(new Color(0.64f, 0.17f, 0.016f), 1f)
            }, new[] { new GradientAlphaKey(0.80f, 0f), new GradientAlphaKey(0.50f, 0.44f), new GradientAlphaKey(0f, 1f) });
            var over = sparks.colorOverLifetime;
            over.enabled = true; over.color = life;
            var draw = sparks.GetComponent<ParticleSystemRenderer>();
            draw.sharedMaterial = filament;
            draw.renderMode = ParticleSystemRenderMode.Stretch;
            draw.velocityScale = 0.023f;
            draw.cameraVelocityScale = 0f;
            draw.lengthScale = 2.35f;
            draw.shadowCastingMode = ShadowCastingMode.Off;
            draw.receiveShadows = false;
            draw.maxParticleSize = 0.075f;
            sparks.Play();

            var lamp = new GameObject("Panel contact / metal bounce");
            lamp.transform.SetParent(transform, false);
            glow = lamp.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.56f, 0.24f);
            glow.range = 2.45f;
            glow.intensity = 0f;
            glow.shadows = LightShadows.None;
            glow.enabled = false;
            return true;
        }

        private void FadeLight()
        {
            if (glow == null || !glow.enabled) return;
            lightLevel = Mathf.MoveTowards(lightLevel, 0f, Time.deltaTime * 10f);
            glow.intensity = lightLevel;
            if (lightLevel <= 0.001f) glow.enabled = false;
        }

        private void OnDisable()
        {
            flowing = false;
            credit = lightLevel = 0f;
            if (glow != null) glow.enabled = false;
            if (sparks != null) sparks.Clear();
        }

        private void OnDestroy()
        {
            if (filament != null) Destroy(filament);
        }
    }
}
