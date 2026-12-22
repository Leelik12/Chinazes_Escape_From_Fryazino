using UnityEngine;
using UnityEngine.InputSystem;
using RacingProject.Management;
using RacingProject.Network;

namespace RacingProject.Hud
{
    // Подсказка по управлению водителя: клавиатура и руль Logitech G29.
    // Привязки взяты из InputController.inputactions, CarNitro и CarControllerSample.
    // Стрелку панель не показывается. В одиночной игре панель справа вверху
    public class DriverControlsHud : MonoBehaviour
    {
        [SerializeField] private Key toggleKey = Key.F1;
        [SerializeField] private bool expanded = true;

        private HudPanel panel;

        private void Awake()
        {
            panel = new HudPanel("УПРАВЛЕНИЕ ВОДИТЕЛЯ", toggleKey, HudCorner.BottomLeft, 0, 600f, expanded);
        }

        private void OnEnable()
        {
            panel.Show();
        }

        private void OnDisable()
        {
            panel.Hide();
        }

        private void Update()
        {
            bool visible = LocalPlayerRole.Current != PlayerRole.Gunner;
            // В одиночной игре слева внизу экранная приборка, поэтому подсказка уходит направо вверх, под телеметрию
            if (LocalPlayerRole.IsSolo)
                panel.Place(HudCorner.TopRight, 2);
            else
                panel.Place(HudCorner.BottomLeft, 0);
            if (visible) panel.Show();
            else panel.Hide();

            if (visible)
                panel.HandleInput();
        }

        private void OnGUI()
        {
            if (LocalPlayerRole.Current == PlayerRole.Gunner || DeathReplay.Active) return;
            panel.Draw(HudPanel.DebugVisible && panel.Expanded ? BuildText() : null);
        }

        private static string BuildText()
        {
            if (LocalPlayerRole.IsSolo)
                return
                    "<color=#9a9a9a>одиночная игра — клавиатура и мышь</color>\n" +
                    "Газ / тормоз и задний ход — " + GameKeys.Tag(GameAction.Throttle) + " / " + GameKeys.Tag(GameAction.Brake) + "\n" +
                    "Руль — " + GameKeys.Tag(GameAction.SteerLeft) + " / " + GameKeys.Tag(GameAction.SteerRight) + "; коробка передач автоматическая\n" +
                    "Ручник — " + GameKeys.Tag(GameAction.Handbrake) + "; нитро — " + GameKeys.Tag(GameAction.Nitro) + "; мигалка — " + GameKeys.Tag(GameAction.Lights) + "; магнитола — " + GameKeys.Tag(GameAction.Radio) + "\n" +
                    "Обзор и прицел пулемёта — <b>мышь</b>, огонь — <b>ЛКМ</b>\n" +
                    "<b>Esc</b> — пауза; перевернулись или застряли — удерживайте " + GameKeys.Tag(GameAction.Recover) + "\n" +
                    "<color=#9a9a9a>HUD: F1 — управление, F2 — 2DOF, F3 — FutuRift, F4 — система</color>";

            string look = ViewModeService.IsVR
                ? "Обзор — поворот головы"
                : "Обзор — <b>мышь</b>; <b>Esc</b> — меню паузы, <b>ЛКМ</b> — захватить курсор";

            return
                "<color=#9a9a9a>действие — клавиатура · руль G29</color>\n" +
                "Газ / тормоз — " + GameKeys.Tag(GameAction.Throttle) + " / " + GameKeys.Tag(GameAction.Brake) + " · правая / средняя педаль\n" +
                "Руль — " + GameKeys.Tag(GameAction.SteerLeft) + " / " + GameKeys.Tag(GameAction.SteerRight) + " · руль\n" +
                "Ручник — " + GameKeys.Tag(GameAction.Handbrake) + " · рычаг ручника\n" +
                "Сцепление — <b>F</b> · левая педаль\n" +
                "Передачи 1–6 — <b>1</b>–<b>6</b> · коробка 1–6\n" +
                "Задняя передача — <b>7</b> · коробка R\n" +
                "Нитро — " + GameKeys.Tag(GameAction.Nitro) + " · кнопка Right Bumper\n" +
                "Толчок вперёд / назад, если застрял — крестовина вверх / вниз\n" +
                "Перевернулись или застряли — удерживать " + GameKeys.Tag(GameAction.Recover) + " · кнопка Options\n" +
                "Магнитола вместо музыки боя — " + GameKeys.Tag(GameAction.Radio) + "\n" +
                look + "\n" +
                "<color=#ffd27a>Передача включается при выжатом сцеплении: сначала отпустите F, потом цифру</color>\n" +
                "<color=#9a9a9a>HUD: F1 — управление, F2 — 2DOF, F3 — FutuRift, F4 — система</color>";
        }
    }
}
