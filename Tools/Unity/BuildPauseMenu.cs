// Меню паузы (PauseMenu в корне сцены) в стиле терминала бункера: экранный холст поверх игры с кнопками
// «Продолжить», «В меню», «Выйти из игры» и окно подтверждения (ConfirmDialog) для двух последних.
// Не компилируется Unity (лежит вне Assets): текст выполняется в редакторе через execute_code (MCP for Unity, C# 6).
// Повторный запуск пересобирает меню паузы с нуля
var log = new System.Text.StringBuilder();
var room = UnityEngine.Object.FindObjectOfType<RacingProject.Network.RoomController>();
var lobby = room.GetComponent<RacingProject.Network.LanLobby>();

var bg = new Color32(0x12, 0x1E, 0x22, 0xFF);
var phosphor = new Color32(0xC5, 0xE0, 0xBA, 0xFF);
var dim = new Color32(0xB1, 0xC5, 0xBB, 0xFF);
var bodyFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
var titleFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/Content/BlackOpsOne-Regular.asset");
var scanTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Content/UI/Terminal/Scanlines.png");

var pausePlate = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Content/UI/Terminal/PauseFieldPlate.png");
var confirmPlate = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Content/UI/Terminal/PauseConfirmPlate.png");
var actionKey = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Content/UI/Terminal/PauseActionKey.png");

var oldRoot = GameObject.Find("PauseMenu");
if (oldRoot != null) UnityEngine.Object.DestroyImmediate(oldRoot);
var root = new GameObject("PauseMenu");
UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, room.gameObject.scene);
int uiLayer = LayerMask.NameToLayer("UI");

// --- Помощники разметки: координаты от центра родителя, в пикселях эталонного экрана 1920×1080 ---
System.Func<string, Transform, RectTransform> node = (name, parent) => {
    var g = new GameObject(name, typeof(RectTransform)); g.layer = uiLayer;
    var r = (RectTransform)g.transform; r.SetParent(parent, false); return r;
};
System.Func<RectTransform, RectTransform> stretch = r => {
    r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero; return r;
};
System.Action<RectTransform, float, float, float, float> place = (r, x, y, w, h) => {
    r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
    r.anchoredPosition = new Vector2(x, y); r.sizeDelta = new Vector2(w, h);
};
System.Func<string, Transform, Color, UnityEngine.UI.Image> image = (name, parent, color) => {
    var im = node(name, parent).gameObject.AddComponent<UnityEngine.UI.Image>(); im.color = color; im.raycastTarget = false; return im;
};
System.Func<string, Transform, string, float, Color, TMPro.TextMeshProUGUI> text = (name, parent, s, size, color) => {
    var t = node(name, parent).gameObject.AddComponent<TMPro.TextMeshProUGUI>();
    t.font = bodyFont; t.text = s; t.fontSize = size; t.color = color; t.alignment = TMPro.TextAlignmentOptions.Center;
    t.raycastTarget = false; t.fontStyle = TMPro.FontStyles.UpperCase | TMPro.FontStyles.Bold; t.enableWordWrapping = false;
    return t;
};
System.Action<Transform, float, float> frame = (parent, w, h) => {
    foreach (var e in new[] { new Vector4(0f, h / 2f, w, 3f), new Vector4(0f, -h / 2f, w, 3f), new Vector4(-w / 2f, 0f, 3f, h), new Vector4(w / 2f, 0f, 3f, h) }) {
        var l = image("Frame", parent, dim); l.enabled = (w == 560f ? pausePlate : confirmPlate) == null; place(l.rectTransform, e.x, e.y, e.z, e.w);
    }
};
// Кнопка: подсвечивается при наведении, слева знак «>»
System.Func<string, Transform, string, float, float, float, UnityEngine.UI.Button> button = (name, parent, label, y, w, x) => {
    var r = node(name, parent); place(r, x, y, w, 64f);
    var bar = r.gameObject.AddComponent<UnityEngine.UI.Image>(); bar.color = Color.white;
    if (actionKey != null) { bar.sprite = actionKey; bar.type = UnityEngine.UI.Image.Type.Sliced; }
    var b = r.gameObject.AddComponent<UnityEngine.UI.Button>(); b.targetGraphic = bar;
    bool primary = name == "Resume" || name == "No";
    bool warning = name == "Quit" || name == "Yes";
    var cb = b.colors;
    cb.normalColor = primary ? new Color32(0x2F, 0x4A, 0x3E, 0xFF) : warning ? new Color32(0x3A, 0x30, 0x2A, 0xFF) : new Color32(0x27, 0x37, 0x3C, 0xFF);
    cb.highlightedColor = primary ? new Color32(0x4B, 0x68, 0x59, 0xFF) : warning ? new Color32(0x5C, 0x47, 0x3B, 0xFF) : new Color32(0x39, 0x4F, 0x56, 0xFF);
    cb.pressedColor = primary ? new Color32(0x30, 0x4D, 0x40, 0xFF) : warning ? new Color32(0x4A, 0x38, 0x2E, 0xFF) : new Color32(0x2C, 0x3F, 0x45, 0xFF);
    cb.selectedColor = primary ? new Color32(0x39, 0x59, 0x48, 0xFF) : warning ? new Color32(0x42, 0x34, 0x2A, 0xFF) : new Color32(0x32, 0x48, 0x4F, 0xFF);
    cb.fadeDuration = 0.05f; b.colors = cb;
    Color ink = primary ? new Color32(0xED, 0xF7, 0xE9, 0xFF) : warning ? new Color32(0xF5, 0xD0, 0xA8, 0xFF) : new Color32(0xD5, 0xE3, 0xDE, 0xFF);
    var nav = b.navigation; nav.mode = UnityEngine.UI.Navigation.Mode.None; b.navigation = nav;
    var lb = text("Text (TMP)", r, label, 30f, ink); stretch(lb.rectTransform);
    return b;
};

// --- Холст ---
var screenGo = node("PauseScreen", root.transform).gameObject;
var canvas = screenGo.AddComponent<Canvas>();
canvas.renderMode = RenderMode.ScreenSpaceOverlay;
canvas.sortingOrder = 100;
var scaler = screenGo.AddComponent<UnityEngine.UI.CanvasScaler>();
scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
scaler.referenceResolution = new Vector2(1920f, 1080f);
scaler.matchWidthOrHeight = 0.5f;
screenGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

// Затемнение игры: ловит клики, чтобы они не уходили в мир
var shade = image("Shade", screenGo.transform, new Color32(0x08, 0x11, 0x12, 0xA0)); stretch(shade.rectTransform); shade.raycastTarget = true;

float pw = 560f, ph = 470f;
var panel = node("Panel", screenGo.transform); place(panel, 0f, 0f, pw, ph);
var panelBack = panel.gameObject.AddComponent<UnityEngine.UI.Image>(); panelBack.color = pausePlate != null ? Color.white : bg; panelBack.sprite = pausePlate;
frame(panel, pw, ph);
var title = text("Title", panel, "Пауза", 64f, phosphor); place(title.rectTransform, 0f, 165f, pw - 40f, 80f);
title.font = titleFont; title.fontStyle = TMPro.FontStyles.UpperCase;
var subtitle = text("Subtitle", panel, "Игра остановлена", 20f, dim); place(subtitle.rectTransform, 0f, 112f, pw - 40f, 30f);
var bResume = button("Resume", panel, "Продолжить", 30f, 440f, 0f);
var bMenu = button("ToMenu", panel, "В меню", -50f, 440f, 0f);
var bQuit = button("Quit", panel, "Выйти из игры", -130f, 440f, 0f);
var hint = text("Hint", panel, "Esc — продолжить", 18f, dim); place(hint.rectTransform, 0f, -200f, pw - 40f, 26f);
var scan = node("Scanlines", panel).gameObject.AddComponent<UnityEngine.UI.RawImage>();
stretch(scan.rectTransform); scan.texture = scanTex; scan.color = new Color32(255, 255, 255, 76); scan.raycastTarget = false; scan.uvRect = new Rect(0f, 0f, 1f, ph / 4f);

// Окно подтверждения поверх панели
var confirmRoot = node("Confirm", screenGo.transform); stretch(confirmRoot);
var confirmShade = confirmRoot.gameObject.AddComponent<UnityEngine.UI.Image>(); confirmShade.color = new Color32(0x04, 0x07, 0x08, 0x86);
float cw = 700f, ch = 260f;
var box = node("Box", confirmRoot); place(box, 0f, 0f, cw, ch);
var boxBack = box.gameObject.AddComponent<UnityEngine.UI.Image>(); boxBack.color = confirmPlate != null ? Color.white : bg; boxBack.sprite = confirmPlate;
frame(box, cw, ch);
var question = text("Question", box, "Выйти?", 28f, new Color32(0xD5, 0xE3, 0xDE, 0xFF)); place(question.rectTransform, 0f, 55f, cw - 60f, 100f);
question.enableWordWrapping = true;
var bYes = button("Yes", box, "Да", -70f, 280f, -160f);
var bNo = button("No", box, "Нет", -70f, 280f, 160f);
var dialog = confirmRoot.gameObject.AddComponent<RacingProject.Management.ConfirmDialog>();
{
    var so = new SerializedObject(dialog);
    so.FindProperty("question").objectReferenceValue = question;
    so.FindProperty("yesButton").objectReferenceValue = bYes;
    so.FindProperty("noButton").objectReferenceValue = bNo;
    so.ApplyModifiedPropertiesWithoutUndo();
}
confirmRoot.gameObject.SetActive(false);

var pause = root.AddComponent<RacingProject.Management.PauseMenu>();
{
    var so = new SerializedObject(pause);
    so.FindProperty("screen").objectReferenceValue = screenGo;
    so.FindProperty("subtitle").objectReferenceValue = subtitle;
    so.FindProperty("confirm").objectReferenceValue = dialog;
    so.FindProperty("lobby").objectReferenceValue = lobby;
    so.ApplyModifiedPropertiesWithoutUndo();
}
UnityEditor.Events.UnityEventTools.AddPersistentListener(bResume.onClick, pause.Resume);
UnityEditor.Events.UnityEventTools.AddPersistentListener(bMenu.onClick, pause.ToMenu);
UnityEditor.Events.UnityEventTools.AddPersistentListener(bQuit.onClick, pause.Quit);
screenGo.SetActive(false);

UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
log.AppendLine("PauseMenu ok");
return log.ToString();
