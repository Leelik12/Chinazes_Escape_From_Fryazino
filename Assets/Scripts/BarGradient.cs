using UnityEngine;
using UnityEngine.UI;

namespace RacingProject
{
    public class BarGradient : MonoBehaviour
    {
        [Header("=== Health Settings ===")]
        [SerializeField] private Slider healthSlider;
        [SerializeField] private Image healthFillImage;
        [SerializeField] private Gradient healthGradient;
        [SerializeField] private float healthUpdateSpeed = 5f;

        [Header("=== Overheat Settings ===")]
        [SerializeField] private Slider overheatSlider;
        [SerializeField] private Image overheatFillImage;
        [SerializeField] private Gradient overheatGradient;
        [SerializeField] private float overheatUpdateSpeed = 5f;

        private float targetHealthValue;
        private float targetOverheatValue;

        private void Start()
        {
            if (healthSlider) targetHealthValue = healthSlider.value;
            if (overheatSlider) targetOverheatValue = overheatSlider.value;
            Update();
        }

        private void Update()
        {
            UpdateBar(healthSlider, healthFillImage, healthGradient, targetHealthValue, healthUpdateSpeed);
            UpdateBar(overheatSlider, overheatFillImage, overheatGradient, targetOverheatValue, overheatUpdateSpeed);
        }

        private static void UpdateBar(Slider slider, Image fill, Gradient gradient, float target, float speed)
        {
            if (!slider || !fill) return;
            slider.value = Mathf.Lerp(slider.value, target, Time.deltaTime * speed);
            if (gradient != null) fill.color = gradient.Evaluate(slider.normalizedValue);
        }

        public void SetHealth(float currentHealth, float maxHealth)
        {
            if (healthSlider == null) return;
            targetHealthValue = maxHealth > 0f ? Mathf.Clamp01(currentHealth / maxHealth) * healthSlider.maxValue : 0f;
        }

        public void SetOverheat(float currentHeat, float maxHeat)
        {
            if (overheatSlider == null) return;
            targetOverheatValue = maxHeat > 0f ? Mathf.Clamp01(currentHeat / maxHeat) * overheatSlider.maxValue : 0f;
        }

    }
}
