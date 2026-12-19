using UnityEngine;

namespace RacingProject.Enemy
{
    // Звук двигателя врага: высота тона растёт со скоростью. Скорость считается по смещению,
    // потому что у клиента машину двигает NetworkTransform, а не физика
    [RequireComponent(typeof(AudioSource))]
    public class EnemyEngineSound : MonoBehaviour
    {
        [SerializeField] private float minPitch = 0.7f;
        [SerializeField] private float maxPitch = 1.6f;
        [Tooltip("Скорость, при которой тон максимальный, м/с")]
        [SerializeField] private float maxSpeed = 25f;
        [SerializeField] private float smoothing = 3f;

        private AudioSource source;
        private Vector3 lastPosition;
        private float speed, load, filteredPitch;
        private float baseGain;
        private int gear;
        private float shiftEnvelope;

        private void Awake()
        {
            source = GetComponent<AudioSource>();
            baseGain = source.volume;
            filteredPitch = Mathf.Max(.5f, minPitch);
            source.pitch = filteredPitch;
            source.priority = 98;
            source.dopplerLevel = .32f;
            lastPosition = transform.position;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            float distance = Vector3.Distance(transform.position, lastPosition);
            lastPosition = transform.position;
            if (distance > Mathf.Max(8f, dt * 90f)) { speed = 0f; gear = 0; shiftEnvelope = 0f; return; }
            float previous = speed;
            speed = Mathf.Lerp(speed, Mathf.Min(90f, distance / dt), 1f - Mathf.Exp(-Mathf.Max(.1f, smoothing) * dt));
            float normalized = Mathf.Clamp01(speed / Mathf.Max(1f, maxSpeed));
            load = Mathf.Lerp(load, Mathf.Clamp01(.26f + normalized * .30f + (speed - previous) / dt * .12f),
                1f - Mathf.Exp(-5f * dt));
            // Hysteresis prevents audible gear hunting on a remote interpolated transform.
            float speedBand = normalized * 3f;
            int nextGear = gear;
            if (gear < 2 && speedBand > gear + 1.06f) nextGear++;
            if (gear > 0 && speedBand < gear - .12f) nextGear--;
            if (nextGear != gear) { shiftEnvelope = 1f; gear = nextGear; }
            shiftEnvelope = Mathf.MoveTowards(shiftEnvelope, 0f, dt * 4f);
            float cycle = Mathf.Clamp01(speedBand - gear);
            float demand = Mathf.Clamp01(normalized * .54f + cycle * .33f + load * .16f);
            float target = Mathf.Lerp(minPitch, maxPitch, demand) * (1f - shiftEnvelope * .06f);
            filteredPitch = Mathf.Lerp(filteredPitch, target, 1f - Mathf.Exp(-8f * dt));
            source.pitch = filteredPitch;
            source.volume = baseGain * Mathf.Lerp(.59f, 1.13f, load) * (1f - .19f * shiftEnvelope);
        }
    }
}
