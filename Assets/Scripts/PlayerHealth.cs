using RacingProject.Audio;
using RacingProject.Network;
using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;

namespace RacingProject
{
    public class PlayerHealth : NetworkBehaviour
    {
        [Header("Health Settings")]
        [SerializeField] private int maxHealth = 1000;
        [SerializeField] private int currentHealth = 1000;

        [Header("UI")]
        [SerializeField] private Slider healthSlider;
        public BarGradient HPBAR;

        public event System.Action<int> OnDamageTaken;
        public event System.Action OnDeath;
        // Откуда пришёл урон (точка в мире), у обоих игроков: для индикатора стороны попадания
        public event System.Action<Vector3> DamageFrom;
        // Только на сервере: урон и откуда он пришёл (для поломок машины, CarDamageState)
        public event System.Action<int, Vector3> ServerHit;
        // Local server presentation data. DamageFrom/ServerHit still describe the attacker, not the impact.
        internal event System.Action<int, Vector3, Vector3?> ServerHitWithContact;

        // Урон одного запроса с клиента больше этого не бывает (граната босса с ростом по волнам — около 400):
        // защита от подменённого клиента, который прислал бы огромный или отрицательный урон
        private const int MaxRequestDamage = 600;

        public int CurrentHealth => currentHealth;
        public int MaxHealth => maxHealth;
        public bool IsDead => isDead;

        // Пишет только сервер, оба игрока получают изменения через OnValueChanged
        private readonly NetworkVariable<int> networkHealth = new NetworkVariable<int>();

        private bool isDead;

        void Start()
        {
            currentHealth = maxHealth;

            if (healthSlider != null)
            {
                healthSlider.maxValue = maxHealth;
                healthSlider.value = currentHealth;
            }
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
                networkHealth.Value = maxHealth;
            networkHealth.OnValueChanged += OnHealthChanged;
        }

        public override void OnNetworkDespawn()
        {
            networkHealth.OnValueChanged -= OnHealthChanged;
        }

        // Урон запрашивается кем угодно, но считается только на сервере
        public void RequestDamage(int damage)
        {
            if (isDead || !IsSpawned) return;

            if (IsServer)
            {
                ApplyDamage(damage);
            }
            else
            {
                // просим сервер обработать урон
                RequestDamageRpc(damage);
            }
        }

        // Урон с известным источником: игроки увидят, с какой стороны попали
        public void RequestDamage(int damage, Vector3 source)
        {
            if (isDead || !IsSpawned) return;

            if (IsServer)
                ApplyDamage(damage, source);
            else
                RequestDamageFromRpc(damage, source);
        }

        // Получено с клиента: урон проверяется, клиенту нельзя доверять
        [Rpc(SendTo.Server)]
        private void RequestDamageRpc(int damage)
        {
            ApplyDamage(Mathf.Clamp(damage, 0, MaxRequestDamage));
        }

        [Rpc(SendTo.Server)]
        private void RequestDamageFromRpc(int damage, Vector3 source)
        {
            ApplyDamage(Mathf.Clamp(damage, 0, MaxRequestDamage), source);
        }

        internal void ApplyServerDamageWithContact(int damage, Vector3 source, Vector3 contact)
        {
            if (!IsServer || !IsSpawned) return;
            ApplyDamage(damage, source, contact);
        }

        private void ApplyDamage(int damage, Vector3 source, Vector3? contact = null)
        {
            if (isDead || damage <= 0) return;
            ApplyDamage(damage);
            ServerHit?.Invoke(damage, source);
            ServerHitWithContact?.Invoke(damage, source, contact);
            DamageFromRpc(source);
        }

        [Rpc(SendTo.Everyone)]
        private void DamageFromRpc(Vector3 source)
        {
            DamageFrom?.Invoke(source);
        }

        // Здоровье меняет только сервер, остальным его рассылает NetworkVariable
        private void ApplyDamage(int damage)
        {
            if (isDead) return;

            networkHealth.Value = Mathf.Clamp(networkHealth.Value - damage, 0, maxHealth);
        }

        // Улучшение «бронелисты»: вызывается у обоих игроков, прибавка к прочности чинится сразу (на сервере)
        public void IncreaseMaxHealth(int amount)
        {
            if (amount <= 0) return;
            maxHealth += amount;
            if (healthSlider != null)
                healthSlider.maxValue = maxHealth;
            if (IsServer && !isDead)
                networkHealth.Value = Mathf.Min(networkHealth.Value + amount, maxHealth);
            else if (HPBAR != null)
                HPBAR.SetHealth(currentHealth, maxHealth);
        }

        // Ремонт: вызывает только сервер (ремкомплект). Возвращает false, если чинить нечего
        public bool Heal(int amount)
        {
            if (!IsServer || isDead || networkHealth.Value >= maxHealth) return false;

            networkHealth.Value = Mathf.Min(networkHealth.Value + amount, maxHealth);
            return true;
        }

        // Продолжение сохранённого забега (RunSave): только сервер, без события урона
        public void RestoreHealth(int value)
        {
            if (!IsServer || isDead) return;
            value = Mathf.Clamp(value, 1, maxHealth);
            currentHealth = value;
            networkHealth.Value = value;
            if (HPBAR != null)
                HPBAR.SetHealth(currentHealth, maxHealth);
            else if (healthSlider != null)
                healthSlider.value = currentHealth;
        }

        // Обновлённое здоровье; события урона и смерти срабатывают у обоих игроков
        private void OnHealthChanged(int previous, int newHealth)
        {
            if (isDead) return;

            int damage = currentHealth - newHealth;
            currentHealth = newHealth;

            if (HPBAR != null)
                HPBAR.SetHealth(currentHealth, maxHealth);
            else if (healthSlider != null)
                healthSlider.value = currentHealth;

            if (damage > 0)
            {
                if (newHealth > 0 && (long)newHealth * 4 <= maxHealth && (long)previous * 4 > maxHealth &&
                    LocalPlayerRole.Current != PlayerRole.None)
                    SoundLibrary.Play2D(SoundLibrary.Sfx.CrewCritical, 0.88f);
                OnDamageTaken?.Invoke(damage);
            }

            if (currentHealth <= 0)
                Die();
        }

        // Перезапуск раунда выполняет RoomController по событию OnDeath
        private void Die()
        {
            isDead = true;
            Debug.Log($"{gameObject.name} уничтожен");
            if (LocalPlayerRole.Current != PlayerRole.None) SoundLibrary.Play2D(SoundLibrary.Sfx.CrewDown, 0.9f);
            OnDeath?.Invoke();
        }
    }
}
