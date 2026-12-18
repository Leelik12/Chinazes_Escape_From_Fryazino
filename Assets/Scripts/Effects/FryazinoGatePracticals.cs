using UnityEngine;
using RacingProject.Audio;
using RacingProject.Effects;

namespace FryazinoGateArt
{
    /// <summary>Local, shadowless pools from real luminaire positions. No camera, fog or global light changes.</summary>
    [DisallowMultipleComponent]
    public sealed class FryazinoGatePracticals : MonoBehaviour
    {
        [SerializeField] private Light[] fixtures = new Light[0];
        [SerializeField] private float[] rated = new float[0];
        const float OffDistance = 70f, FullDistance = 43f;
        const int Budget = 2;
        float nextSample;

        void OnEnable() { nextSample = 0f; }
        void OnDisable()
        {
            if (fixtures == null) return;
            foreach (var l in fixtures) if (l) l.enabled = false;
        }
        void LateUpdate()
        {
            // Fixed 6 Hz spatial budget; no per-frame camera lookup, sort or allocations.
            if (Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .1667f;
            var listener = ActiveListener.Current;
            if (!listener) { OnDisable(); return; }
            Sample(listener.transform.position, TimeOfDay.Night, WeatherController.Current != 0);
        }

        public void Sample(Vector3 eye, float night, bool raining)
        {
            if (fixtures == null || rated == null || fixtures.Length != rated.Length) return;
            float best = OffDistance * OffDistance, second = best;
            int firstId = -1, secondId = -1;
            for (int i = 0; i < fixtures.Length; ++i)
            {
                var l = fixtures[i]; if (!l || !l.gameObject.activeInHierarchy) continue;
                float d = (l.transform.position - eye).sqrMagnitude;
                if (d < best) { second = best; secondId = firstId; best = d; firstId = i; }
                else if (d < second) { second = d; secondId = i; }
            }
            float power = Mathf.Lerp(raining ? .44f : .16f, 1f, Mathf.SmoothStep(0f,1f,night));
            for (int i = 0; i < fixtures.Length; ++i)
            {
                var l = fixtures[i]; if (!l) continue;
                float fade = 0f;
                if (i == firstId || (Budget > 1 && i == secondId))
                    fade = 1f - Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(FullDistance,OffDistance,(l.transform.position-eye).magnitude));
                bool wanted = l.gameObject.activeInHierarchy && fade > .012f;
                if (wanted) l.intensity = rated[i] * fade * power;
                if (l.enabled != wanted) l.enabled = wanted;
            }
        }

#if UNITY_EDITOR
        public void ConfigureForBake(Light[] lights, float[] levels)
        {
            fixtures = lights; rated = levels;
        }
#endif
    }
}
