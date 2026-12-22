using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RacingProject.Management
{
    // Экран гибели: при уничтожении машины перед камерой игрока затемняется экран с итогом раунда
    // и рекордом. Табличка крепится к активной камере, поэтому видна и в VR, и на мониторе.
    // RoomController уже сохранил результат раунда. Здесь только показ: сначала повтор и облёт машины,
    // потом табличка. При перезагрузке сцены она исчезает вместе с камерой.
    public class DeathScreen : MonoBehaviour
    {
        [SerializeField] private PlayerHealth carHealth;
        [Tooltip("Шрифт с кириллицей")]
        [SerializeField] private TMP_FontAsset font;

        [Header("Вид")]
        [Tooltip("Расстояние от камеры, м")]
        [SerializeField] private float distance = 0.6f;
        [SerializeField] private float fadeDuration = 0.8f;
        [Tooltip("Задержка таблички на мониторе (облёт машины камерой), с")]
        [SerializeField] private float monitorDelay = 3f;
        [SerializeField] private Color backgroundColor = new Color(0f, 0f, 0f, 0.85f);
        [SerializeField] private Color recordColor = new Color(1f, 0.8f, 0.2f);

        // Размер холста в условных пикселях и их размер в метрах на расстоянии distance
        private const float CanvasHeight = 1000f;
        private const float PixelsPerMeter = 1000f;
        // ZTest Always: табличку не перекрывают ни салон, ни руль
        private const int ZTestAlways = 8;
        private const int OverlayQueue = 4000;

        private bool shown;
        private readonly System.Collections.Generic.List<Material> overlayMaterials = new System.Collections.Generic.List<Material>();

        private void OnDestroy()
        {
            foreach (Material material in overlayMaterials)
                if (material != null) Destroy(material);
        }

        public float MinimumDisplayTime(bool monitor) =>
            (monitor ? Mathf.Max(0f, monitorDelay) : 0f) + Mathf.Max(0f, fadeDuration) + 1f;

        public void PresentRoundResult(int wave, int kills, int score, bool newRecord, int coins)
        {
            if (shown || !isActiveAndEnabled) return;
            shown = true;
            StartCoroutine(ShowAfterDelay(wave, kills, score, newRecord, coins));
        }

        private IEnumerator ShowAfterDelay(int wave, int kills, int score, bool newRecord, int coins)
        {
            // RPC результата и здоровье приходят с разных сетевых объектов. Дождаться локальной гибели
            // и дать обработчику повтора кадр на запуск. Сохранение не зависит от этого ожидания.
            while (carHealth != null && !carHealth.IsDead)
                yield return null;
            yield return null;
            while (DeathReplay.Instance != null && DeathReplay.Instance.Playing)
                yield return null;
            if (!ViewModeService.IsVR && monitorDelay > 0f)
                yield return new WaitForSeconds(monitorDelay);

            Camera cam = Camera.main;
            if (cam == null) yield break;

            CanvasGroup group = BuildOverlay(cam, wave, kills, score, newRecord, coins);
            yield return FadeIn(group);
        }

        private CanvasGroup BuildOverlay(Camera cam, int wave, int kills, int score, bool newRecord, int coins)
        {
            var root = new GameObject("DeathScreen", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            root.transform.SetParent(cam.transform, false);
            root.transform.localPosition = new Vector3(0f, 0f, distance);
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one / PixelsPerMeter;

            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = short.MaxValue;

            // Фон с запасом шире поля зрения: в VR оно больше, чем на мониторе
            float viewHeight = 2f * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * PixelsPerMeter;
            float size = Mathf.Max(viewHeight, CanvasHeight) * 4f;
            ((RectTransform)root.transform).sizeDelta = new Vector2(size, size);

            var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
            background.transform.SetParent(root.transform, false);
            Stretch((RectTransform)background.transform);
            var image = background.GetComponent<Image>();
            image.color = backgroundColor;
            image.material = MakeOverlayMaterial(Canvas.GetDefaultCanvasMaterial());

            string record = newRecord
                ? $"<color=#{ColorUtility.ToHtmlStringRGB(recordColor)}>Новый рекорд!</color>"
                : $"Рекорд: {GameRecords.BestScore}";
            AddText(root.transform, "Машина уничтожена", 90f, new Vector2(0f, 160f));
            AddText(root.transform, $"Очки: {score}\nВолна {wave}    Убито: {kills}\n{record}", 56f, new Vector2(0f, -60f));
            AddText(root.transform, $"Талоны в гараж: +{coins}  (всего {Garage.Coins})", 44f, new Vector2(0f, -250f));

            var group = root.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            return group;
        }

        private void AddText(Transform parent, string content, float fontSize, Vector2 position)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(1400f, 300f);
            rect.anchoredPosition = position;

            var text = go.GetComponent<TextMeshProUGUI>();
            if (font != null)
                text.font = font;
            text.fontSharedMaterial = MakeOverlayMaterial(text.fontSharedMaterial);
            text.text = content;
            text.fontSize = fontSize;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
        }

        private Material MakeOverlayMaterial(Material source)
        {
            var material = new Material(source);
            material.SetInt("unity_GUIZTestMode", ZTestAlways);
            material.renderQueue = OverlayQueue;
            overlayMaterials.Add(material);
            return material;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private IEnumerator FadeIn(CanvasGroup group)
        {
            for (float t = 0f; t < fadeDuration; t += Time.unscaledDeltaTime)
            {
                group.alpha = t / fadeDuration;
                yield return null;
            }
            group.alpha = 1f;
        }
    }
}
