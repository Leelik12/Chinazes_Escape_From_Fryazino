using RacingProject.Audio;
using LogitechG29.Sample.Input;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using RacingProject.Tutorial;
using RacingProject.Management;
using RacingProject.Network;
using RacingProject.Props;

namespace RacingProject.Car
{
    // Машина игроков перевернулась или застряла (газ нажат, а она стоит, например уткнулась носом в овраг):
    // через несколько секунд водитель может поставить её на колёса — удерживать R (на руле G29 — Options).
    // Машина ставится на ближайшую дорогу (или другое проходимое место NavMesh) носом туда же, куда смотрела.
    // Считает тот, у кого физика машины и управление (водитель-хост или одиночная игра); подсказку показывают экраны
    public class CarRecovery : MonoBehaviour
    {
        [SerializeField] private InputControllerReader input;
        [Tooltip("Через сколько секунд на боку или крыше можно перевернуть машину")]
        [SerializeField] private float flippedDelay = 2f;
        [Tooltip("Через сколько секунд с нажатым газом и без движения машина считается застрявшей")]
        [SerializeField] private float stuckDelay = 4f;
        [Tooltip("Медленнее этого (км/ч) с нажатым газом — машина не едет")]
        [SerializeField] private float stuckSpeedKmh = 4f;
        [Tooltip("Сколько секунд удерживать кнопку")]
        [SerializeField] private float holdTime = 1.2f;
        [Tooltip("Где искать дорогу и проходимое место, м")]
        [SerializeField] private float searchRadius = 60f;
        [Tooltip("Где искать берег, если машина утонула, м")]
        [SerializeField] private float waterSearchRadius = 450f;
        [Tooltip("Насколько выше точки NavMesh ставится начало машины, м")]
        [SerializeField] private float dropHeight = 2f;

        private const string RoadArea = "Road";
        private const string CarAgentName = "Car";

        private Rigidbody body;
        private float flippedTime;
        private float stuckTime;
        private float hold;
        private ParticleSystem recoveryDust;
        private float landingCheckUntil;
        private Vector3 expectedLanding;
        private readonly WheelHit[] groundContacts = new WheelHit[4];
        private RoomController room;
        private PlayerHealth health;
        private CarControllerSample controls;
        private WheelCollider[] wheels;
        private bool waitForRelease;
        private float nextAnchorSample;
        private int dryGroundedSamples;
        private int nextAnchor;
        private readonly SafePose[] anchors = new SafePose[4];
        private readonly RaycastHit[] groundHits = new RaycastHit[24];
        private readonly Collider[] bodyHits = new Collider[40];
        private struct SafePose
        {
            public bool valid, freeDrive, tutorial;
            public Scene scene;
            public Vector3 position;
            public Quaternion rotation;
        }

        // Можно ставить машину на колёса; доля удержания кнопки 0..1 — для подсказки на экранах
        public bool Available { get; private set; }
        public bool RecoveryBlocked { get; private set; }
        public float HoldProgress => holdTime > 0f ? Mathf.Clamp01(hold / holdTime) : 0f;
        public bool Flipped => transform.up.y < 0.5f;
        public bool InWater => body != null && WaterVolume.UnderwaterTime(body) > 0f;
        // Машину поставили на колёса (для обучения)
        public event System.Action Recovered;
        public event System.Action SupportedAfterRecovery;

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            health = GetComponent<PlayerHealth>();
            controls = GetComponent<CarControllerSample>();
            wheels = GetComponentsInChildren<WheelCollider>(true);
        }

        private void OnDisable()
        {
            landingCheckUntil = 0f;
            if (recoveryDust != null)
                recoveryDust.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void FixedUpdate()
        {
            if (landingCheckUntil <= 0f || body == null) return;
            if (Time.time > landingCheckUntil || !LocalPlayerRole.Controls(PlayerRole.Driver) ||
                !LocalPlayerRole.SimulatesPhysics || transform.up.y < .65f ||
                (body.position - expectedLanding).sqrMagnitude > 6f * 6f)
            {
                landingCheckUntil = 0f;
                return;
            }

            int count = 0;
            foreach (WheelCollider wheel in wheels)
            {
                if (count == groundContacts.Length) break;
                if (wheel == null || !wheel.enabled || !wheel.GetGroundHit(out WheelHit ground) ||
                    ground.collider == null || ground.collider.attachedRigidbody == body || ground.normal.y < .6f ||
                    (ground.point - expectedLanding).sqrMagnitude > 5f * 5f ||
                    WaterVolume.Contains(ground.point + Vector3.up * .05f)) continue;
                groundContacts[count++] = ground;
            }
            if (count < 2) return;
            landingCheckUntil = 0f;
            SupportedAfterRecovery?.Invoke();

            float dry = 1f - Mathf.InverseLerp(.10f, .42f, WheelEffects.Wetness);
            if (dry <= 0f || WakeBrush.Volume == null) return;
            for (int i = 0; i < count; ++i)
            {
                WheelHit touch = groundContacts[i];
                WheelEffects.Surface surface = WheelEffects.SurfaceOf(touch.collider);
                if (surface != WheelEffects.Surface.Gravel && surface != WheelEffects.Surface.Grass) continue;
                Vector3 point = touch.point + touch.normal * .075f;
                Vector3 side = Vector3.ProjectOnPlane(transform.right, touch.normal).normalized;
                side *= Vector3.Dot(point - transform.position, side) < 0f ? -1f : 1f;
                bool gravel = surface == WheelEffects.Surface.Gravel;
                PlayRecoveryDust(point, touch.normal, side, gravel, dry);
                // Only the crew authority confirms wheel contact. The other seat receives just this visual.
                GetComponent<CarDeformation>()?.ShareRecoveryDust(point, touch.normal, side, gravel, dry);
            }
        }

        internal void PlayRecoveryDust(Vector3 point, Vector3 normal, Vector3 side, bool gravel, float dry)
        {
            if (!isActiveAndEnabled || dry <= 0f || WakeBrush.Volume == null) return;
            if (recoveryDust == null)
                recoveryDust = WakeBrush.NewManual(transform, "Recovery / dry tyre settling", WakeBrush.Volume, 1, 24, .04f, false);
            Vector3 rear = Vector3.Cross(normal, side);
            var color = gravel
                ? new Color(.65f, .57f, .46f, .42f * dry) : new Color(.50f, .46f, .34f, .36f * dry);
            for (int p = 0; p < 4; ++p)
            {
                float spread = (p - 1.5f) * .23f;
                Vector3 drift = side * (.59f + .11f * p) + normal * (.29f + .06f * p) + rear * spread;
                WakeBrush.Emit(recoveryDust, point + rear * (.13f * spread), drift, .33f + p * .045f,
                    .42f + .08f * p, color, 31f * p + side.x * 47f);
            }
        }

        private Scene RecoveryScene(bool tutorial)
        {
            if (tutorial)
                return SceneManager.GetSceneByName(TutorialCourse.SceneName);
            return room != null ? room.gameObject.scene : gameObject.scene;
        }

        private void Update()
        {
            if (!LocalPlayerRole.Controls(PlayerRole.Driver) || !LocalPlayerRole.SimulatesPhysics || body == null ||
                (health != null && health.IsDead))
            {
                Available = false;
                RecoveryBlocked = false;
                hold = 0f;
                dryGroundedSamples = 0;
                return;
            }

            bool holding = GameKeys.IsPressed(GameAction.Recover) || (input != null && input.Options);
            if (!holding)
            {
                waitForRelease = false;
                RecoveryBlocked = false;
            }
            if (PauseMenu.BlocksInput)
            {
                hold = 0f;
                dryGroundedSamples = 0;
                if (holding) waitForRelease = true;
                return;
            }

            if (room == null) room = FindFirstObjectByType<RoomController>();
            float dt = Time.deltaTime;
            flippedTime = Flipped ? flippedTime + dt : 0f;
            bool reverse = LocalPlayerRole.IsSolo && controls != null && controls.CurrentGear == 7;
            bool pushing = input != null && (reverse ? input.Brake > 0.3f : input.Throttle > 0.3f);
            // Once armed, release the pedal and press R. Ordinary braking does not arm recovery.
            if (body.linearVelocity.magnitude * 3.6f >= stuckSpeedKmh) stuckTime = 0f;
            else if (pushing) stuckTime += dt;
            else if (stuckTime <= stuckDelay) stuckTime = 0f;
            bool wasAvailable = Available;
            Available = flippedTime > flippedDelay || stuckTime > stuckDelay || WaterVolume.UnderwaterTime(body) > 1f;
            if (Available && !wasAvailable) SoundLibrary.Play2D(SoundLibrary.Sfx.RecoveryReady, 0.75f);

            RecordAnchor();
            hold = Available && holding && !waitForRelease ? hold + dt : 0f;
            if (hold >= holdTime)
                Recover();
        }

        private void RecordAnchor()
        {
            if (Time.time < nextAnchorSample) return;
            nextAnchorSample = Time.time + 0.25f;
            bool tutorial = room != null && room.Tutorial;
            bool freeDrive = room != null && room.FreeDrive && !tutorial;
            Scene expectedScene = RecoveryScene(tutorial);
            if (!expectedScene.IsValid() || !expectedScene.isLoaded || Available || InWater ||
                transform.up.y < 0.9f || Mathf.Abs(body.linearVelocity.y) > 1.25f ||
                body.angularVelocity.sqrMagnitude > 1.2f || wheels.Length < 4)
            {
                dryGroundedSamples = 0;
                return;
            }

            foreach (var wheel in wheels)
            {
                if (!wheel || !wheel.enabled || !wheel.GetGroundHit(out var hit) ||
                    !hit.collider || hit.collider.attachedRigidbody || hit.collider.gameObject.scene != expectedScene ||
                    WaterVolume.Contains(hit.point + Vector3.up * 0.15f))
                {
                    dryGroundedSamples = 0;
                    return;
                }
            }

            if (++dryGroundedSamples < 3) return;
            var rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(transform.forward, Vector3.up), Vector3.up);
            var prior = anchors[(nextAnchor + anchors.Length - 1) % anchors.Length];
            if (prior.valid && prior.scene == expectedScene && prior.freeDrive == freeDrive && prior.tutorial == tutorial &&
                (prior.position - body.position).sqrMagnitude < 9f) return;
            anchors[nextAnchor] = new SafePose
            {
                valid = true, scene = expectedScene, tutorial = tutorial, freeDrive = freeDrive,
                position = body.position, rotation = rotation
            };
            nextAnchor = (nextAnchor + 1) % anchors.Length;
        }

        private void Recover()
        {
            hold = 0f;
            waitForRelease = true;
            if (room == null) room = FindFirstObjectByType<RoomController>();

            if (!TryRecoveryPose(out Vector3 position, out Quaternion rotation))
            {
                // Keep the car and progress exactly where they are. In particular, never
                // fire Recovered (which advances the tutorial) for a failed attempt.
                RecoveryBlocked = true;
                return;
            }

            RecoveryBlocked = false;
            flippedTime = 0f;
            stuckTime = 0f;
            Available = false;
            dryGroundedSamples = 0;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = position;
            body.rotation = rotation;
            transform.SetPositionAndRotation(position, rotation);
            expectedLanding = position;
            landingCheckUntil = Time.time + 1.55f;
            SoundLibrary.Play2D(SoundLibrary.Sfx.RecoveryDone, 0.85f);
            Recovered?.Invoke();
        }

        private bool TryRecoveryPose(out Vector3 position, out Quaternion rotation)
        {
            Vector3 origin = transform.position;
            position = origin;
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.ProjectOnPlane(transform.up, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            rotation = Quaternion.LookRotation(forward, Vector3.up);
            bool tutorial = room != null && room.Tutorial;
            bool freeDrive = LocalPlayerRole.IsSolo && room != null && room.FreeDrive && !tutorial;
            Scene expectedScene = RecoveryScene(tutorial);
            if (!expectedScene.IsValid() || !expectedScene.isLoaded) return false;

            bool submerged = InWater;
            Vector3 probe = origin;
            int agent = CarAgentType(), roadArea = NavMesh.GetAreaFromName(RoadArea);
            NavMeshQueryFilter any = new NavMeshQueryFilter { agentTypeID = agent, areaMask = NavMesh.AllAreas };
            if (submerged && NavMesh.SamplePosition(origin, out var shore, waterSearchRadius, any))
                probe = shore.position;

            bool safeRoad = false;
            if (roadArea >= 0)
            {
                var filter = new NavMeshQueryFilter { agentTypeID = agent, areaMask = 1 << roadArea };
                safeRoad = NavMesh.SamplePosition(probe, out var road, searchRadius, filter) &&
                    TryGroundedPose(road.position, rotation, expectedScene, dropHeight, out position);
            }
            Vector3 newPosition = default;
            Quaternion newHeading = default;
            bool safeNew = freeDrive && TryNewRoad(origin, forward, expectedScene, submerged, out newPosition, out newHeading);
            if (safeNew && (!safeRoad || FreeDriveRoadRecovery.DistanceScore(origin, newPosition) <=
                FreeDriveRoadRecovery.DistanceScore(origin, position) + 25f))
            {
                position = newPosition;
                rotation = newHeading;
                return true;
            }
            if (safeRoad) return true;

            if ((submerged || !freeDrive) && NavMesh.SamplePosition(probe, out var other, searchRadius, any) &&
                TryGroundedPose(other.position, rotation, expectedScene, dropHeight, out position))
                return true;

            // Prefer a previous road position to dumping the player onto dry but impassable terrain.
            float limit = submerged ? waterSearchRadius : Mathf.Max(searchRadius, 120f);
            for (int i = 1; i <= anchors.Length; i++)
            {
                SafePose old = anchors[(nextAnchor + anchors.Length - i) % anchors.Length];
                if (!old.valid || old.scene != expectedScene || old.tutorial != tutorial || old.freeDrive != freeDrive ||
                    (old.position - origin).sqrMagnitude > limit * limit) continue;

                // Anchor stores a body pose, not ground height; revalidate the surface underneath.
                if (TryGroundedPose(old.position - Vector3.up * 1.15f, old.rotation, expectedScene, 1.5f, out position))
                {
                    rotation = old.rotation;
                    return true;
                }
            }

            return freeDrive && !submerged && NavMesh.SamplePosition(probe, out var fallback, searchRadius, any) &&
                TryGroundedPose(fallback.position, rotation, expectedScene, dropHeight, out position);
        }

        private bool TryNewRoad(Vector3 origin, Vector3 forward, Scene scene, bool submerged,
            out Vector3 position, out Quaternion rotation)
        {
            position = origin;
            rotation = Quaternion.identity;
            var arrivals = FindFirstObjectByType<FreeDriveRoadRecovery>();
            return arrivals != null && arrivals.gameObject.scene == scene &&
                arrivals.TryGetPose(origin, forward, body, submerged ? waterSearchRadius : searchRadius, out var road, out rotation) &&
                TryGroundedPose(road, rotation, scene, dropHeight, out position);
        }

        private bool TryGroundedPose(Vector3 hint, Quaternion rotation, Scene scene, float lift, out Vector3 position)
        {
            position = hint;
            if (!TryFloor(hint, scene, out var center) || WaterVolume.Contains(center.point + Vector3.up * 0.18f))
                return false;

            Vector3 surface = center.point;
            for (int x = -1; x <= 1; x += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 test = surface + rotation * new Vector3(x * 1.05f, 0f, z * 1.95f);
                if (!TryFloor(test, scene, out var foot) || Mathf.Abs(foot.point.y - surface.y) > 0.38f ||
                    WaterVolume.Contains(foot.point + Vector3.up * 0.18f)) return false;
            }

            float top = Mathf.Max(0.65f, lift) + 1.45f;
            float bottom = 0.38f;
            int count = Physics.OverlapBoxNonAlloc(surface + Vector3.up * ((top + bottom) * 0.5f),
                new Vector3(1.12f, (top - bottom) * 0.5f, 2.45f), bodyHits, rotation, ~0,
                QueryTriggerInteraction.Ignore);
            if (count == bodyHits.Length) return false;

            for (int i = 0; i < count; i++)
            {
                Collider c = bodyHits[i];
                if (!c || c == center.collider || c.attachedRigidbody == body || c.transform.IsChildOf(transform)) continue;
                if (c is TerrainCollider && c.gameObject.scene == scene) continue;
                if (c.gameObject.layer == LayerMask.NameToLayer(RoadArea) && c.gameObject.scene == scene && !c.attachedRigidbody) continue;
                return false;
            }

            position = surface + Vector3.up * lift;
            return true;
        }

        private bool TryFloor(Vector3 hint, Scene scene, out RaycastHit floor)
        {
            floor = default;
            int count = Physics.RaycastNonAlloc(hint + Vector3.up * 1.25f, Vector3.down, groundHits, 2.4f, ~0,
                QueryTriggerInteraction.Ignore);
            if (count == groundHits.Length) return false;

            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = groundHits[i];
                Collider c = hit.collider;
                if (!c || c.attachedRigidbody || hit.normal.y < 0.84f || c.gameObject.scene != scene ||
                    c.transform.IsChildOf(transform) || hit.distance >= nearest) continue;
                floor = hit;
                nearest = hit.distance;
            }

            return !float.IsPositiveInfinity(nearest);
        }

        // NavMesh для машин запечён под тип агента «Car» (по нему ездят враги); без него — тип по умолчанию
        private static int CarAgentType()
        {
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
            {
                int id = NavMesh.GetSettingsByIndex(i).agentTypeID;
                if (NavMesh.GetSettingsNameFromID(id) == CarAgentName)
                    return id;
            }
            return 0;
        }
    }
}
