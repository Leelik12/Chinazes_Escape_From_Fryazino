using UnityEngine;
using RacingProject.Audio;
using RacingProject.Management;
using RacingProject.Network;

namespace RacingProject.Turret
{
    // Отметка попадания по врагу: крестик в точке попадания, повёрнутый к камере, с постоянным
    // видимым размером. Коротко «выстреливает» и гаснет; звук — AudioSource на этом же объекте.
    // Видит только стрелок: создаёт её его выстрел
    public class HitMarker : MonoBehaviour
    {
        [SerializeField] private Renderer markerRenderer;
        [SerializeField] private float lifetime = 0.3f;
        [Tooltip("Видимый размер, градусы")]
        [SerializeField] private float angularSize = 3f;
        [Tooltip("Во сколько раз крупнее в первый момент")]
        [SerializeField] private float popScale = 1.6f;
        [Tooltip("Сдвиг к камере, чтобы крестик не утонул в корпусе врага, м")]
        [SerializeField] private float towardCamera = 0.6f;

        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [Header("Отметка убийства")]
        [SerializeField] private Color killColor = new Color(1f, 0.25f, 0.15f, 1f);
        [SerializeField] private float killSizeScale = 2.2f;
        [SerializeField] private float killLifetime = 0.7f;

        private MaterialPropertyBlock block;
        private bool kill;
        private Color baseColor = Color.white;
        private float startTime;
        private Vector3 worldHit;
        private AudioSource sound;
        private static float lastConfirmation = float.NegativeInfinity;
        private static bool lastWasKill;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetConfirmation()
        {
            lastConfirmation = float.NegativeInfinity;
            lastWasKill = false;
        }

        internal static bool TryGetLocalConfirmation(out bool defeated, out float opacity)
        {
            float since = Time.time - lastConfirmation;
            defeated = lastWasKill;
            float finish = defeated ? .75f : .45f;
            opacity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(finish * .55f, finish, since));
            return since >= 0f && since < finish && LocalPlayerRole.Controls(PlayerRole.Gunner);
        }

        private void Awake()
        {
            sound = GetComponent<AudioSource>();
            if (sound != null)
            {
                sound.Stop();
                sound.playOnAwake = false; // ShowAsKill runs after Instantiate; no doubled hit cue.
            }
        }

        public void ShowAsKill()
        {
            kill = true;
            angularSize *= killSizeScale;
            lifetime = killLifetime;
            // Свой звук попадания не нужен — у убийства отдельный
            if (sound != null) sound.enabled = false;
        }

        private void Start()
        {
            if (!LocalPlayerRole.Controls(PlayerRole.Gunner) || DeathReplay.Active)
            {
                if (markerRenderer != null) markerRenderer.enabled = false;
                Destroy(gameObject);
                return;
            }

            startTime = Time.time;
            worldHit = transform.position;
            block = new MaterialPropertyBlock();
            if (markerRenderer != null && markerRenderer.sharedMaterial != null && markerRenderer.sharedMaterial.HasProperty(ColorId))
                baseColor = markerRenderer.sharedMaterial.GetColor(ColorId);
            if (kill)
                baseColor = Color.Lerp(killColor, new Color(1f, .70f, .33f, 1f), .45f);

            // The producer already limits these marks to the local player. Do not let a
            // new hit instantly erase a stronger, still fresh confirmed defeat on the instrument.
            if (kill || !lastWasKill || Time.time - lastConfirmation >= .55f)
            {
                lastConfirmation = Time.time;
                lastWasKill = kill;
            }
            if (!kill && sound != null && sound.enabled && sound.clip != null) sound.Play();
            LateUpdate();
            Destroy(gameObject, Mathf.Max(.04f, lifetime));
        }

        private void LateUpdate()
        {
            if (markerRenderer == null || block == null) return;
            AudioListener ear = ActiveListener.Current;
            Camera cam = ear != null ? ear.GetComponent<Camera>() : null;
            if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
            if (cam == null || !LocalPlayerRole.Controls(PlayerRole.Gunner) || DeathReplay.Active)
            {
                markerRenderer.enabled = false;
                return;
            }

            Vector3 eye = cam.transform.position;
            Vector3 toHit = worldHit - eye;
            float distance = toHit.magnitude;
            bool inFront = Vector3.Dot(cam.transform.forward, toHit) > cam.nearClipPlane + .12f;
            markerRenderer.enabled = inFront;
            if (!inFront) return;
            Vector3 sight = toHit / Mathf.Max(.001f, distance);
            float bias = Mathf.Min(towardCamera, distance * .20f);
            transform.SetPositionAndRotation(worldHit - sight * bias, cam.transform.rotation);
            float t = Mathf.Clamp01((Time.time - startTime) / Mathf.Max(.04f, lifetime));
            float maxAngle = ViewModeService.IsVR ? (kill ? 2.05f : 1.30f) : (kill ? 3.65f : 2.40f);
            float size = 2f * (distance - bias) * Mathf.Tan(Mathf.Min(angularSize, maxAngle) * .5f * Mathf.Deg2Rad);
            float bloom = Mathf.Min(popScale, ViewModeService.IsVR ? 1.16f : 1.36f);
            transform.localScale = Vector3.one * size * Mathf.Lerp(bloom, 1f, Mathf.SmoothStep(0f, 1f, t * 3.5f));

            Color color = baseColor;
            color.a *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kill ? .34f : .28f, 1f, t));
            block.SetColor(ColorId, color);
            markerRenderer.SetPropertyBlock(block);
        }
    }
}
