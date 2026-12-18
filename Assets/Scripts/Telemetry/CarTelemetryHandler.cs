using _2DOF;
using UnityEngine;
using UnityEngine.InputSystem;
using RacingProject.Hud;
using RacingProject.Management;
using RacingProject.Network;

namespace RacingProject.Telemetry
{
    // Телеметрия машины для платформы водителя 2DOF.
    // Наклоны считает хост, у которого идёт физика машины (водитель), и рассылает по сети; у стрелка по ним
    // поворачивается прокси-точка, которую читает FuturiftTelemetryHandler.
    // В платформу 2DOF данные уходят только с компьютера водителя.
    // Расчёт идёт в FixedUpdate: скорость Rigidbody меняется только на шаге физики,
    // а при опросе по кадрам ускорение зависело от FPS
    public class CarTelemetryHandler : RoleSyncedBehaviour
    {
        private ObjectTelemetryData telemetrySample;
        private SendingData _sendingData;
        private PlayerHealth carHealth;

        [SerializeField] private Transform proxyTransform; // <-- прокси-точка, которая повторяет наклоны


        [SerializeField] private Transform vehicleTransform;
        [SerializeField] private Rigidbody rb;

        [Tooltip("Отправлять на 2DOF без роли водителя — для проверки платформы без второго игрока")]
        [SerializeField] private bool sendWithoutRole = false;

        [Tooltip("Множитель продольного ускорения. Старый расчёт по кадрам завышал ускорение примерно вдвое при 72–90 FPS, " +
                 "значение 2 сохраняет прежнюю силу наклона")]
        [SerializeField] private float accelerationGain = 2f;

        [Header("HUD")]
        [SerializeField] private Key hudToggleKey = Key.F2;
        [SerializeField] private bool showHud = true;

        private const float maxPlatformAngle = 15f; // Максимальные Angles платформы 2DOF (влияет на статичные наклоны, зависящие от поверхности)
        private const float maxPlatformVelocity = 100f; // Максимальная Velocity платформы 2DOF (влияет на наклоны в зависимости от линейного ускорения/угловой скорости)
        private float currentPitch = 0f; // текущий наклон платформы 2DOF по x (учет наклона поверхности)
        private float currentRoll = 0f; // текущий наклон платформы 2DOF по z (учет наклона поверхности)
        private float currentLinearAcceleration = 0f; // текущий наклон платформы 2DOF по x (учет линейного ускорения)
        private float lastLinearVelocity = 0f;
        private float currentAngularVelocity = 0f; // текущий наклон платформы 2DOF по z (учет угловой скорости)

        private bool sending;
        private HudPanel hudPanel;

        private bool ShouldSendToPlatform => LocalPlayerRole.SimulatesPhysics
            && (sendWithoutRole || LocalPlayerRole.Current == PlayerRole.Driver)
            && (carHealth == null || !carHealth.IsDead)
            && !(LocalPlayerRole.IsSolo && PauseMenu.IsOpen);

        private void Awake()
        {
            _sendingData = new SendingData();
            carHealth = GetComponent<PlayerHealth>();
            hudPanel = new HudPanel("2DOF TELEMETRY", hudToggleKey, HudCorner.TopRight, 1, 420f, showHud);
        }

        private void OnEnable()
        {
            hudPanel.Show();
        }

        public void OnDisable()
        {
            StopSending();
            hudPanel.Hide();
        }

        private void Update()
        {
            // FixedUpdate не вызывается на локальной паузе, но фоновый поток должен остановиться.
            if (sending && !ShouldSendToPlatform) StopSending();
            hudPanel.HandleInput();
        }

        // Панель 2DOF: что считается и что уходит в платформу. У стрелка в платформу ничего не уходит,
        // а наклоны и ускорения приходят от водителя по сети
        private void OnGUI()
        {
            if (!HudPanel.DebugVisible) return;
            string body =
                $"Sending: {sending}\n" +
                $"Скорость: {(rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f):F0} км/ч\n" +
                $"Pitch поверхности: {currentPitch:F2}°   Roll: {currentRoll:F2}°  (±{maxPlatformAngle:F0}°)\n" +
                $"Ускорение: {currentLinearAcceleration:F2}   рыскание: {currentAngularVelocity:F3}  (±{maxPlatformVelocity:F0})\n" +
                $"Angles → {telemetrySample.Angles.x:F2}, {telemetrySample.Angles.y:F2}\n" +
                $"Velocity → {telemetrySample.Velocity.x:F1}, {telemetrySample.Velocity.y:F1}";
            hudPanel.Draw(body);
        }

        private void FixedUpdate()
        {
            // У стрелка значения приходят по сети, локальный пересчёт сбивал бы прокси-точку
            if (LocalPlayerRole.SimulatesPhysics)
            {
                UpdatePlatformVelocity();
                UpdatePlatformAngles();
                UpdateProxy();

                // Углы и ускорения относятся к одному физическому такту.
                telemetrySample = new ObjectTelemetryData(
                    new Vector3(currentPitch, currentRoll, 0f),
                    new Vector3(currentLinearAcceleration * 70f, currentAngularVelocity * 300f, 0f));
            }

            if (ShouldSendToPlatform)
            {
                _sendingData.Publish(telemetrySample);
                StartSending();
            }
            else
                StopSending();
        }

        // Поток плагина пишет данные в memory-mapped file, который читает ПО платформы
        private void StartSending()
        {
            if (sending) return;
            _sendingData.SendingStart();
            sending = true;
        }

        private void StopSending()
        {
            if (!sending) return;
            if (!_sendingData.SendingStop())
                Debug.LogWarning("2DOF: поток не подтвердил остановку; повторный запуск ждёт завершения предыдущего.");
            sending = false;
        }

        private float NormalizeAngle(float angle) // нормализуем угол в диапазон -180 до 180
        {
            angle = angle > 180 ? angle - 360 : angle;
            return angle;
        }

        private void UpdatePlatformVelocity() // отправка данных о скорости на платформу
        {
            Vector3 globalLinearVelocity = rb.linearVelocity;
            Vector3 localLinearVelocity = transform.InverseTransformVector(globalLinearVelocity); // считаем линейную скорость относительно локальных координат

            // считаем линейное ускорение
            float linearAcceleration = (localLinearVelocity.z - lastLinearVelocity) / Time.fixedDeltaTime * accelerationGain;
            lastLinearVelocity = localLinearVelocity.z;

            linearAcceleration = Mathf.Clamp(linearAcceleration, -maxPlatformVelocity, maxPlatformVelocity);

            currentLinearAcceleration = Mathf.Lerp(currentLinearAcceleration, linearAcceleration, 0.02f);

            Vector3 globalAngularVelocity = rb.angularVelocity;
            Vector3 localAngularVelocity = transform.InverseTransformVector(globalAngularVelocity); // считаем угловую скорость относительно локальных координат

            currentAngularVelocity = Mathf.Lerp(currentAngularVelocity, Mathf.Clamp(localAngularVelocity.y, -maxPlatformVelocity, maxPlatformVelocity), 0.03f);

        }

        private void UpdateProxy()
        {
            if (proxyTransform != null)
                proxyTransform.localRotation = Quaternion.Euler(currentPitch * 0.5f - currentLinearAcceleration, 0f, currentRoll);
        }

        private void UpdatePlatformAngles()
        {
            float targetPitch = NormalizeAngle(vehicleTransform.eulerAngles.x); // учет наклона поверхности
            targetPitch = Mathf.Clamp(targetPitch, -maxPlatformAngle, maxPlatformAngle);
            currentPitch = Mathf.Lerp(currentPitch, targetPitch, 0.04f);

            //---------------------------------------------------------------------------
            float targetRoll = NormalizeAngle(vehicleTransform.eulerAngles.z);
            targetRoll = Mathf.Clamp(targetRoll, -maxPlatformAngle, maxPlatformAngle);
            currentRoll = Mathf.Lerp(currentRoll, targetRoll, 0.04f);
        }

        // Водитель отправляет данные, стрелок получает и применяет
        public override void Serialize(SyncStream stream)
        {
            stream.Serialize(ref currentPitch);
            stream.Serialize(ref currentRoll);
            stream.Serialize(ref currentLinearAcceleration);
            stream.Serialize(ref currentAngularVelocity);

            if (!stream.IsWriting)
                UpdateProxy();
        }

    }
}
