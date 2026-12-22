using TMPro;
using UnityEngine.UI;
using RacingProject.Network;
using RacingProject.Pickups;
using UnityEngine;
using RacingProject.Car;
using RacingProject.Enemy;
using RacingProject.Management;
using RacingProject.Turret;

namespace RacingProject.Hud
{
    // Приборы в машине: приборка водителя, тактический экран на консоли и табло стрелка на щите.
    // Один компонент на каждый экран: обновляет только назначенные ему элементы, остальные поля пустые.
    // Все данные берутся из синхронизированных компонентов, поэтому экраны одинаково работают у обоих игроков.
    public class CockpitDisplay : MonoBehaviour
    {
        [Header("Источники")]
        [SerializeField] private PlayerHealth health;
        [SerializeField] private EnemyManager enemies;
        [SerializeField] private CarControllerSample car;
        [SerializeField] private CarNitro nitro;
        [SerializeField] private VRGun gun;
        [SerializeField] private CarRecovery recovery;

        [Header("Шкалы")]
        [SerializeField] private HudArcGauge speedGauge;
        [SerializeField] private float maxSpeedKmh = 200f;
        [SerializeField] private HudArcGauge healthGauge;
        [SerializeField] private HudArcGauge heatGauge;
        [SerializeField] private HudBar healthBar;
        [SerializeField] private HudBar nitroBar;
        [SerializeField] private HudBar heatBar;

        [Header("Тексты")]
        [SerializeField] private TMP_Text gearText;
        [SerializeField] private TMP_Text waveText;
        [SerializeField] private TMP_Text killsText;
        [SerializeField] private TMP_Text scoreText;
        [SerializeField] private TMP_Text comboText;

        [Header("Босс и предупреждения")]
        [SerializeField] private GameObject bossRoot;
        [SerializeField] private HudBar bossBar;
        [Tooltip("Надпись «ПЕРЕГРЕВ», мигает, пока пулемёт перегрет")]
        [SerializeField] private TMP_Text overheatWarning;
        [Tooltip("Подсказка «удерживайте R», когда машина перевернулась или застряла: корень (с подложкой) и текст")]
        [SerializeField] private GameObject recoveryRoot;
        [SerializeField] private TMP_Text recoveryPrompt;
        [Tooltip("Выстрелы РПГ стрелка: строка видна, когда гранатомёт есть")]
        [SerializeField] private RocketLauncher rockets;
        [SerializeField] private TMP_Text rocketsText;
        [Tooltip("Поломки машины: пробитое колесо, радиатор, перегрев мотора (мигает)")]
        [SerializeField] private CarDamageState damage;
        [SerializeField] private TMP_Text damageWarning;

        // Тексты чисел меняются, только когда меняется число: так TMP не перестраивает меш каждый кадр
        private int shownGear = -1;
        private int shownWave = -1;
        private int shownKills = -1;
        private int shownScore = -1;
        private int shownCombo = -1;
        private int shownRockets = -1;
        private int shownDamage = -1;
        private InstrumentText speedText, healthGaugeText, healthBarText, heatText, bossText;

        // Keep the needle/fill updates continuous, but only format a number when its visible text changes.
        private struct InstrumentText
        {
            private int number;
            private string prefix, suffix, text;

            public string Format(int value, string before = null, string after = null)
            {
                if (text == null || value != number || before != prefix || after != suffix)
                {
                    number = value;
                    prefix = before;
                    suffix = after;
                    text = string.Concat(before, value.ToString(), after);
                }
                return text;
            }
        }

        private static readonly Color CrewAmber = new Color(1f, 0.72f, 0.36f);
        private static readonly Color CrewRed = new Color(1f, 0.42f, 0.31f);
        private static readonly Color CrewGreen = new Color(0.58f, 0.95f, 0.72f);
        private static readonly Color CrewCool = new Color(0.62f, 0.85f, 1f);
        private CanvasGroup gaugeFader;
        private float originalGaugeAlpha = 1f;
        private bool healthKnown, criticalLatched;
        private float criticalSince = float.NegativeInfinity;
        private float repairSince = float.NegativeInfinity;
        private float recoverySince = float.NegativeInfinity;
        private bool repairing;
        private CrewBadge driverBadge, gunnerBadge;

        private void OnEnable()
        {
            if (healthGauge != null || healthBar != null)
                RepairKits.PickedUp += OnRepairPickup;
            if (recovery != null)
                recovery.SupportedAfterRecovery += OnSupportedRecovery;
        }

        private void OnDisable()
        {
            RepairKits.PickedUp -= OnRepairPickup;
            if (recovery != null)
                recovery.SupportedAfterRecovery -= OnSupportedRecovery;
            ResetFeedback();
        }

        private void ResetFeedback()
        {
            healthKnown = criticalLatched = repairing = false;
            criticalSince = repairSince = recoverySince = float.NegativeInfinity;
            if (gaugeFader != null) gaugeFader.alpha = originalGaugeAlpha;
            driverBadge?.Show(null, Color.clear, 0f);
            gunnerBadge?.Show(null, Color.clear, 0f);
        }

        private void OnRepairPickup()
        {
            if (LocalPlayerRole.Current != PlayerRole.None && health != null && !health.IsDead)
                repairSince = Time.time; // Fired by the existing pickup RPC on both seats, including parts-only repairs.
        }

        private void OnSupportedRecovery() => recoverySince = Time.time;

        private void Update()
        {
            UpdateCar();
            UpdateHealth();
            UpdateGun();
            UpdateRound();
            UpdateRecovery();
            UpdateRockets();
            UpdateDamage();
            UpdateCrewReadout();
        }

        private void UpdateRockets()
        {
            if (rocketsText == null || rockets == null) return;
            bool show = rockets.HasLauncher;
            if (rocketsText.gameObject.activeSelf != show) rocketsText.gameObject.SetActive(show);
            if (!show) return;
            // Пустой гранатомёт — серым, заряжается — тусклым
            int state = rockets.Ammo * 2 + (rockets.Ready ? 1 : 0);
            if (state == shownRockets) return;
            shownRockets = state;
            string color = rockets.Ammo == 0 ? "#777777" : rockets.Ready ? "#ffd27a" : "#a08a5a";
            rocketsText.text = $"<color={color}>РПГ ×{rockets.Ammo}</color>";
        }

        private void UpdateDamage()
        {
            if (damageWarning == null || damage == null) return;
            int state = (damage.FlatCount > 0 ? 1 : 0) | (damage.RadiatorBroken ? 2 : 0) | (damage.Overheated ? 4 : 0);
            bool show = state != 0;
            if (damageWarning.gameObject.activeSelf != show) damageWarning.gameObject.SetActive(show);
            if (!show) return;
            if (state != shownDamage)
            {
                shownDamage = state;
                string text = damage.Overheated ? "ПЕРЕГРЕВ МОТОРА" : damage.RadiatorBroken ? "РАДИАТОР" : "";
                if (damage.FlatCount > 0) text += (text.Length > 0 ? " · " : "") + "КОЛЕСО";
                damageWarning.text = text;
            }
            Color color = damageWarning.color;
            color.a = damage.Overheated ? 0.35f + 0.65f * Mathf.Abs(Mathf.Sin(Time.time * 6f)) : 1f;
            damageWarning.color = color;
        }

        private void UpdateRecovery()
        {
            if (recoveryPrompt == null || recovery == null) return;

            bool canDrive = LocalPlayerRole.Controls(PlayerRole.Driver) && !DeathReplay.Active;
            float age = Time.time - recoverySince;
            bool settled = canDrive && !recovery.Available && age < 1.15f;
            bool show = canDrive && (recovery.Available || recovery.RecoveryBlocked || settled);
            GameObject root = recoveryRoot != null ? recoveryRoot : recoveryPrompt.gameObject;
            if (root.activeSelf != show)
                root.SetActive(show);
            if (!show) return;

            float progress = recovery.HoldProgress;
            string text;
            if (recovery.RecoveryBlocked)
                text = "Не нашлось безопасного места для возврата";
            else if (settled)
                text = "<color=#9BECC1>МАШИНА НА КОЛЁСАХ</color>";
            else
            {
                text = (recovery.InWater ? "Машина в воде" : recovery.Flipped ? "Машина перевернулась" : "Машина застряла")
                       + "\nУдерживайте " + GameKeys.Tag(GameAction.Recover) + ", чтобы поставить её на дорогу";
                if (progress > 0f)
                    text += "  " + Mathf.RoundToInt(progress * 100f) + "%";
            }
            if (recoveryPrompt.text != text)
                recoveryPrompt.text = text;
        }

        private void UpdateCar()
        {
            if (car == null) return;

            if (speedGauge != null)
            {
                float speed = car.SpeedKmh;
                speedGauge.SetValue(speed / maxSpeedKmh, speedText.Format(Mathf.RoundToInt(speed)));
            }

            if (gearText != null && car.CurrentGear != shownGear)
            {
                shownGear = car.CurrentGear;
                gearText.text = shownGear == 0 ? "N" : shownGear == 7 ? "R" : shownGear.ToString();
            }

            if (nitroBar != null && nitro != null)
                nitroBar.SetValue(nitro.Charge01, null, nitro.Boosting);
        }

        private void UpdateHealth()
        {
            if (health == null || health.MaxHealth <= 0) return;

            float value = (float)health.CurrentHealth / health.MaxHealth;
            bool active = LocalPlayerRole.Current != PlayerRole.None && !health.IsDead && !DeathReplay.Active;
            if (active && value <= 0.25f && healthKnown && !criticalLatched)
                criticalSince = Time.time;
            if (!active || value >= 0.29f) criticalLatched = false;
            else if (value <= 0.25f) criticalLatched = true;
            healthKnown = active;
            repairing = active && Time.time - repairSince < 1.6f;
            float dipTime = (Time.time - criticalSince) / 0.38f;
            float dip = active && dipTime >= 0f && dipTime < 1f
                ? Mathf.Sin(dipTime * Mathf.PI) * (ViewModeService.IsVR ? 0.15f : 0.27f) : 0f;

            // This changes only the durability instrument's optical response. The needle/fill
            // and number still represent the actual synchronized health; no camera/Volume change.
            Behaviour gauge = healthGauge != null ? (Behaviour)healthGauge : healthBar;
            if (gauge != null && dip > 0f && gaugeFader == null)
            {
                if (!gauge.TryGetComponent(out gaugeFader))
                    gaugeFader = gauge.gameObject.AddComponent<CanvasGroup>();
                originalGaugeAlpha = gaugeFader.alpha;
            }
            if (gaugeFader != null) gaugeFader.alpha = originalGaugeAlpha * (1f - dip);
            int percent = Mathf.CeilToInt(value * 100f);
            if (healthGauge != null) healthGauge.SetValue(value, healthGaugeText.Format(percent, after: "%"));
            if (healthBar != null)
            {
                string prefix = repairing ? "<color=#9BECC1>РЕМОНТ  " : criticalLatched && active ? "<color=#FF886E>" : null;
                string valueText = healthBarText.Format(percent, prefix, prefix == null ? "%" : "%</color>");
                // The old warning blink fades the numeric instrument repeatedly; persistent tint is enough.
                healthBar.SetValue(value, valueText, false);
            }
        }

        private void UpdateGun()
        {
            if (gun == null) return;

            float heat = gun.Heat01;
            if (heatGauge != null)
                heatGauge.SetValue(heat, heatText.Format(Mathf.RoundToInt(heat * 100f), after: "%"));
            if (heatBar != null) heatBar.SetValue(heat, null, gun.IsOverheated);

            if (overheatWarning != null)
            {
                bool show = gun.IsOverheated;
                if (overheatWarning.gameObject.activeSelf != show)
                    overheatWarning.gameObject.SetActive(show);
                if (show)
                {
                    Color color = overheatWarning.color;
                    color.a = 0.35f + 0.65f * Mathf.Abs(Mathf.Sin(Time.time * 6f));
                    overheatWarning.color = color;
                }
            }
        }

        private void UpdateCrewReadout()
        {
            bool live = LocalPlayerRole.Current != PlayerRole.None && !DeathReplay.Active;
            if (!live)
            {
                driverBadge?.Show(null, Color.clear, 0f);
                gunnerBadge?.Show(null, Color.clear, 0f);
                return;
            }

            if (healthGauge != null && LocalPlayerRole.Controls(PlayerRole.Driver) && health != null && !health.IsDead)
            {
                string label = null;
                Color ink = CrewAmber;
                float alpha = 1f;
                if (OffscreenEnemyIndicators.TryIncomingCue(out int sector, out float strength))
                {
                    label = sector switch { 0 => "УДАР · СПЕРЕДИ", 1 => "УДАР · СПРАВА", 2 => "УДАР · СЗАДИ", _ => "УДАР · СЛЕВА" };
                    ink = CrewRed;
                    alpha = strength;
                }
                else if (repairing) { label = "РЕМОНТ"; ink = CrewGreen; }
                else if (criticalLatched) { label = "КРИТИЧЕСКИ"; ink = CrewRed; }
                else if (OffscreenEnemyIndicators.CrewChased) label = "ПОГОНЯ";
                else if (OffscreenEnemyIndicators.CrewReleased)
                {
                    label = "ОТОРВАЛИСЬ";
                    ink = CrewCool;
                }
                if (label != null && driverBadge == null)
                    driverBadge = CrewBadge.Create(healthGauge.transform as RectTransform, damageWarning, 63f, 212f, 33f);
                driverBadge?.Show(label, ink, alpha);
            }
            else driverBadge?.Show(null, Color.clear, 0f);

            if (heatGauge != null && LocalPlayerRole.Controls(PlayerRole.Gunner) &&
                HitMarker.TryGetLocalConfirmation(out bool kill, out float confidence))
            {
                if (gunnerBadge == null)
                    gunnerBadge = CrewBadge.Create(heatGauge.transform as RectTransform, overheatWarning, 51f, 191f, 28f);
                gunnerBadge?.Show(kill ? "ЦЕЛЬ СНЯТА" : "ПОПАДАНИЕ", kill ? CrewAmber : CrewCool, confidence);
            }
            else gunnerBadge?.Show(null, Color.clear, 0f);
        }

        private sealed class CrewBadge
        {
            private GameObject root;
            private Image panel, stripe;
            private TextMeshProUGUI label;

            internal static CrewBadge Create(RectTransform parent, TMP_Text template, float y, float width, float height)
            {
                if (parent == null || template == null || template.font == null) return null;
                var go = new GameObject("Crew status", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                go.layer = parent.gameObject.layer;
                var rect = (RectTransform)go.transform;
                rect.SetParent(parent, false);
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
                rect.anchoredPosition = new Vector2(0f, y);
                rect.sizeDelta = new Vector2(width, height);

                var barGo = new GameObject("Rule", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                barGo.layer = go.layer;
                var bar = (RectTransform)barGo.transform;
                bar.SetParent(rect, false);
                bar.anchorMin = new Vector2(0f, .13f);
                bar.anchorMax = new Vector2(0f, .87f);
                bar.offsetMin = new Vector2(0f, 0f);
                bar.offsetMax = new Vector2(4f, 0f);

                var labelGo = new GameObject("Legend", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                labelGo.layer = go.layer;
                var labelRect = (RectTransform)labelGo.transform;
                labelRect.SetParent(rect, false);
                labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = new Vector2(8f, 0f); labelRect.offsetMax = new Vector2(-4f, 0f);
                var result = new CrewBadge { root = go, panel = go.GetComponent<Image>(),
                    stripe = barGo.GetComponent<Image>(), label = labelGo.GetComponent<TextMeshProUGUI>() };
                result.panel.raycastTarget = result.stripe.raycastTarget = result.label.raycastTarget = false;
                result.label.font = template.font;
                result.label.fontSize = height * .71f;
                result.label.alignment = TextAlignmentOptions.Center;
                result.label.textWrappingMode = TextWrappingModes.NoWrap;
                result.label.overflowMode = TextOverflowModes.Ellipsis;
                result.label.characterSpacing = 1.25f;
                go.SetActive(false);
                return result;
            }

            internal void Show(string text, Color color, float alpha)
            {
                bool on = !string.IsNullOrEmpty(text) && alpha > 0.03f;
                if (root.activeSelf != on) root.SetActive(on);
                if (!on) return;
                if (label.text != text) label.text = text;
                alpha = Mathf.Clamp01(alpha);
                float blend = alpha < .45f ? alpha / .45f : 1f;
                color.a = blend;
                panel.color = new Color(.015f, .028f, .037f, .91f * blend);
                stripe.color = label.color = color;
            }
        }

        private void UpdateRound()
        {
            if (enemies == null) return;

            SetNumber(waveText, Mathf.Max(enemies.Wave, 0), ref shownWave);
            SetNumber(killsText, enemies.Kills, ref shownKills);
            SetNumber(scoreText, enemies.Score, ref shownScore);

            if (comboText != null && enemies.Combo != shownCombo)
            {
                shownCombo = enemies.Combo;
                comboText.text = shownCombo > 1 ? "×" + shownCombo : string.Empty;
            }

            float boss = enemies.BossHealth01;
            bool hasBoss = boss >= 0f;
            if (bossRoot != null && bossRoot.activeSelf != hasBoss)
                bossRoot.SetActive(hasBoss);
            if (hasBoss && bossBar != null)
                bossBar.SetValue(boss, bossText.Format(Mathf.CeilToInt(boss * 100f), after: "%"));
        }

        private static void SetNumber(TMP_Text text, int value, ref int shown)
        {
            if (text == null || value == shown) return;
            shown = value;
            text.text = value.ToString();
        }
    }
}
