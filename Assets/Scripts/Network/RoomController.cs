using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using RacingProject.Enemy;
using RacingProject.Management;
using RacingProject.Tutorial;

namespace RacingProject.Network
{
    // Готовность игроков и старт раунда. Хост — водитель, подключившийся клиент — стрелок.
    // Одиночная игра — тот же хост, но без напарника: раунд стартует сразу, игрок и ведёт, и стреляет
    public class RoomController : NetworkBehaviour
    {
        // Игра рассчитана ровно на двоих: водитель и стрелок
        public const int RequiredPlayers = 2;

        [Header("Ссылки на XR Rigs")]
        public GameObject driverRig;       // XR Rig водителя (без рук)
        public GameObject gunnerRig;       // XR Rig пулемётчика (с руками)
        public GameObject car;
        public GameObject Menu;
        public GameObject DriverBody;
        public GameObject GunnerBody;
        public Collider TouchColliderPistol;
        [Tooltip("Риг одиночной игры: камера от третьего лица и экранный HUD")]
        public GameObject soloRig;

        [Header("Перезапуск")]
        [Tooltip("Пауза между гибелью машины и перезапуском: напарник получает последнее здоровье и отдачу гибели, оба видят взрыв и экран гибели")]
        [SerializeField] private float restartDelay = 4f;
        [Tooltip("Вероятность дождя и грозы в раунде (WeatherController)")]
        [SerializeField, Range(0f, 1f)] private float rainChance = 0.3f;
        [SerializeField, Range(0f, 1f)] private float stormChance = 0.15f;

        // Пишет только сервер; клиент просит его через SetReadyRpc
        private readonly NetworkVariable<bool> hostReady = new NetworkVariable<bool>();
        private readonly NetworkVariable<bool> clientReady = new NetworkVariable<bool>();
        private readonly NetworkVariable<bool> gameStarted = new NetworkVariable<bool>();
        // Погода раунда: 0 — ясно, 1 — дождь, 2 — гроза. Выбирает сервер при загрузке сцены, у обоих одна
        private readonly NetworkVariable<byte> weather = new NetworkVariable<byte>();

        private bool isLocalReady = false;
        private bool rigsActivated = false;
        private bool restartPending = false;
        private bool soloPending = false;
        private bool clientUsesMonitor;
        private bool roundResultApplied;
        private PlayerHealth carHealth;
        private EnemyManager roundEnemies;

        // Одиночная игра: хост запущен без напарника, раунд не перезапускается, а возвращает в меню
        public bool Solo { get; private set; }
        public bool FreeDrive { get; private set; }
        // Обучение: одиночная игра на полигоне из сцены Tutorial (TutorialCourse), без волн врагов
        public bool Tutorial { get; private set; }

        // Во время раунда новые подключения не принимаются
        public bool GameStarted => IsSpawned && gameStarted.Value;
        // Для статуса в лобби: нажал ли «Готов» этот игрок и его напарник
        public bool LocalReady => isLocalReady;
        public bool PartnerReady => IsSpawned && (IsServer ? clientReady.Value : hostReady.Value);
        // Готовность водителя (хоста) и стрелка (клиента) для индикаторов меню и пульта
        public bool HostReady => IsSpawned && hostReady.Value;
        public bool ClientReady => IsSpawned && clientReady.Value;
        // В обучении всегда ясно
        public int Weather => IsSpawned && !Tutorial ? weather.Value : 0;

        private void Awake()
        {
            // Статическая роль переживает перезагрузку сцены, а новый раунд начинается в меню
            LocalPlayerRole.Set(PlayerRole.None);
        }

        private void Start()
        {
            if (car != null)
                carHealth = car.GetComponent<PlayerHealth>();
            if (carHealth != null)
                carHealth.OnDeath += OnCarDestroyed;
            ViewModeService.Changed += OnViewModeChanged;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
                float roll = Random.value;
                weather.Value = (byte)(roll < stormChance ? 2 : roll < stormChance + rainChance ? 1 : 0);
            }
            if (soloPending)
                StartSolo();
        }

        public override void OnNetworkDespawn()
        {
            if (NetworkManager != null)
                NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        }

        public override void OnDestroy()
        {
            if (carHealth != null)
                carHealth.OnDeath -= OnCarDestroyed;
            ViewModeService.Changed -= OnViewModeChanged;
            base.OnDestroy();
        }

        // Вызывает LanLobby сразу после запуска хоста одиночной игры; если сцена ещё не заспавнена, старт — в OnNetworkSpawn
        public void StartFreeDrive()
        {
            if (Tutorial || GameStarted) return;
            FreeDrive = true;
            StartSolo();
        }

        public void StartSolo()
        {
            Solo = true;
            if (!IsSpawned)
            {
                soloPending = true;
                return;
            }
            soloPending = false;
            if (!IsServer || gameStarted.Value) return;

            isLocalReady = true;
            hostReady.Value = true;
            gameStarted.Value = true;
            StartGameRpc();
        }

        // Вызывает LanLobby после запуска хоста обучения: полигон подгружается, пока бункер провожает экипаж
        public void StartTutorial()
        {
            if (Tutorial) return;
            Tutorial = true;
            SceneManager.LoadSceneAsync(TutorialCourse.SceneName, LoadSceneMode.Additive);
            StartSolo();
        }

        public void OnReadyButtonPressed()
        {
            // Без соединения кнопка ничего не делает
            if (!IsSpawned) return;

            if (isLocalReady) return;
            Debug.Log("Кнопка готовности нажата");
            isLocalReady = true;
            SetReadyRpc(!ViewModeService.IsVR);
        }

        private void OnViewModeChanged(ViewMode mode)
        {
            // Режим можно поменять в меню после готовности; хосту нужен актуальный режим стрелка.
            if (IsSpawned && !IsServer && isLocalReady)
                SetReadyRpc(mode == ViewMode.Desktop);
        }

        [Rpc(SendTo.Server)]
        private void SetReadyRpc(bool usesMonitor, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (sender == NetworkManager.ServerClientId)
                hostReady.Value = true;
            else
            {
                if (!NetworkManager.ConnectedClients.ContainsKey(sender)) return;
                clientReady.Value = true;
                clientUsesMonitor = usesMonitor;
            }

            TryStartGame();
        }

        // Только на сервере: оба подключены и оба готовы — стартуем у всех
        private void TryStartGame()
        {
            if (gameStarted.Value) return;

            // Без второго игрока не стартуем
            if (NetworkManager.ConnectedClientsIds.Count < RequiredPlayers) return;
            if (!hostReady.Value || !clientReady.Value) return;

            gameStarted.Value = true;
            StartGameRpc();
        }

        // Если в меню есть бункер, сначала открывается гермодверь (MenuExitSequence), и риги включаются в темноте.
        // Длительность одинакова у обоих игроков, поэтому раунд у них стартует одновременно
        [Rpc(SendTo.Everyone)]
        private void StartGameRpc()
        {
            MenuExitSequence exit = Menu != null && Menu.activeInHierarchy ? Menu.GetComponentInChildren<MenuExitSequence>() : null;
            if (exit != null)
                exit.Play(ActivatePlayerRigs);
            else
                ActivatePlayerRigs();
        }

        private void ActivatePlayerRigs()
        {
            if (rigsActivated) return;
            rigsActivated = true;

            LocalPlayerRole.Set(Solo ? PlayerRole.Solo : IsServer ? PlayerRole.Driver : PlayerRole.Gunner);

            if (Solo)
            {
                // Видны оба члена экипажа, камера — снаружи машины
                TouchColliderPistol.enabled = false;
                DriverBody.SetActive(true);
                GunnerBody.SetActive(true);
                if (driverRig != null) driverRig.SetActive(false);
                if (gunnerRig != null) gunnerRig.SetActive(false);
                if (soloRig != null) soloRig.SetActive(true);
                Menu.SetActive(false);
            }
            else if (IsServer)
            {
                // Хост — водитель
                TouchColliderPistol.enabled = false;
                if (driverRig != null)
                {
                    DriverBody.SetActive(true);
                    driverRig.SetActive(true);
                }
                if (gunnerRig != null)
                {
                    gunnerRig.SetActive(false);
                }
                Menu.SetActive(false);
            }
            else
            {
                // Клиент — пулемётчик
                if (driverRig != null)
                {
                    driverRig.SetActive(false);
                }
                if (gunnerRig != null)
                {
                    GunnerBody.SetActive(true);
                    gunnerRig.SetActive(true);
                }
                Menu.SetActive(false);
            }

            // В обучении волн нет: шаги ведёт TutorialCourse
            roundEnemies = Tutorial || FreeDrive ? null : FindFirstObjectByType<EnemyManager>();
            if (roundEnemies != null)
                roundEnemies.StartGame();
        }

        private void OnCarDestroyed()
        {
            if (!IsServer || restartPending) return;
            restartPending = true;
            if (rigsActivated && !Tutorial && roundEnemies != null)
                RoundEndedRpc(roundEnemies.Wave, roundEnemies.Kills, roundEnemies.Score);
            StartCoroutine(RestartAfterDelay());
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void RoundEndedRpc(int wave, int kills, int score)
        {
            if (roundResultApplied) return;
            roundResultApplied = true;

            // Один и тот же снимок с хоста. Рекорды и талоны остаются локальными для каждого игрока.
            // Начислять до камеры, повтора и перезагрузки: визуал больше не управляет профилем.
            GameRecords.SubmitKills(kills);
            bool newRecord = GameRecords.SubmitScore(score);
            int coins = Garage.RunReward(score, wave);
            Garage.AddCoins(coins);

            FindFirstObjectByType<DeathScreen>()?.PresentRoundResult(wave, kills, score, newRecord, coins);
        }

        private IEnumerator RestartAfterDelay()
        {
            bool monitor = !ViewModeService.IsVR || (!Solo && clientUsesMonitor);
            float replay = monitor && DeathReplay.Instance != null ? DeathReplay.Instance.Duration : 0f;
            DeathScreen screen = FindFirstObjectByType<DeathScreen>();
            float display = screen != null ? screen.MinimumDisplayTime(monitor) : 0f;
            yield return new WaitForSeconds(Mathf.Max(restartDelay, display) + replay);
            // Одиночная игра закрывает хост, и LanLobby возвращает в меню с выбором режима
            if (Solo)
                GetComponent<LanLobby>().OnLeavePressed();
            else
                RestartRound();
        }

        // Перезапуск раунда: сервер перезагружает сцену у всех. Соединение остаётся,
        // а готовность и роли сбрасываются вместе с новыми объектами сцены
        private void RestartRound()
        {
            if (!IsServer) return;

            NetworkManager.SceneManager.LoadScene(SceneManager.GetActiveScene().name, LoadSceneMode.Single);
        }

        private void OnClientDisconnected(ulong clientId)
        {
            if (clientId == NetworkManager.ServerClientId || NetworkManager.ShutdownInProgress) return;
            if (restartPending) return; // Перезапуск после гибели уже запланирован.

            // Напарник вышел посреди игры — возвращаем оставшегося в меню
            if (gameStarted.Value)
            {
                RestartRound();
            }
            else
            {
                // Новый напарник должен застать хост неготовым, иначе игра стартовала бы от одного его нажатия
                clientReady.Value = false;
                clientUsesMonitor = false;
                hostReady.Value = false;
                isLocalReady = false;
            }
        }
    }
}
