using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VResQ.Control;
using VResQ.HMI;

public static class VResqControlsBuilder
{
    public static GameObject Configure(Transform parent)
    {
        var root = Rect("Operator_Controls", parent, Vector2.zero, new Vector2(1610, 700));
        var control = root.gameObject.AddComponent<VResqControlPanel>();

        // Left & Right Aether-Titanium chamfered cards (cleanly inside Operations_Data between Y=-400 and Y=+235)
        CardFrame(root, "Card_DriveTuning", new Vector2(-420, -45), new Vector2(740, 540), VResqCyberStyle.BgCard, VResqCyberStyle.AccentIce);
        CardFrame(root, "Card_MappingAndSafety", new Vector2(410, -45), new Vector2(740, 540), VResqCyberStyle.BgCard, VResqCyberStyle.AccentAmber);

        control.speed = Slider(root, "Speed limit", -420, 165, .2f, 1);
        control.deadzone = Slider(root, "Stick deadzone", -420, 75, .05f, .5f);
        control.steering = Slider(root, "Steering gain", -420, -15, .2f, 1.5f);
        control.servo = Slider(root, "Servo pan", -420, -105, 20, 160);
        control.grip = Toggle(root, "Hold left grip to drive", -420, -172);
        control.invertDrive = Toggle(root, "Invert forward / reverse", -420, -224);
        control.invertSteering = Toggle(root, "Invert steering", -420, -276);
        control.mapping = new TMP_Dropdown[4];
        string[] names = { "A", "X", "Y", "Right stick click" };
        for (int i = 0; i < 4; i++)
        {
            Label(root, names[i], new Vector2(410, 200 - i * 86), new Vector2(660, 28));
            control.mapping[i] = Dropdown(root, "Mapping_" + i, new Vector2(410, 160 - i * 86), 660);
        }
        control.backToLive = Button(root, "<< Return to Live", new Vector2(235, -188), 315);
        control.backToLive.image.color = VResqCyberStyle.BtnCyan;
        control.arm = Button(root, "Arm and return Live", new Vector2(585, -188), 315);
        control.arm.image.color = VResqCyberStyle.BtnEmerald;
        control.stop = Button(root, "E-STOP", new Vector2(235, -256), 315);
        control.stop.image.color = VResqCyberStyle.BtnCrimson;
        control.reset = Button(root, "Reset E-stop", new Vector2(585, -256), 315);
        control.reset.image.color = VResqCyberStyle.BtnAmber;
        control.save = Button(root, "Save profile", new Vector2(410, -346), 665);
        control.headsetTest = Button(root, "Headset-only test", new Vector2(-420, -346), 680);
        control.live = Label(root, "DISARMED", new Vector2(0, 265), new Vector2(1580, 56));
        control.live.fontSize = 20;
        return root.gameObject;
    }

    private static void CardFrame(Transform parent, string name, Vector2 pos, Vector2 size, Color bg, Color accent)
    {
        var card = Rect(name, parent, pos, size);
        var img = card.gameObject.AddComponent<Image>();
        VResqCyberStyle.ApplyPanel(img, bg);
        img.raycastTarget = false;
        var topLine = Rect("TopAccent", card, new Vector2(0, size.y * 0.5f - 2f), new Vector2(size.x * 0.88f, 3f));
        var topImg = topLine.gameObject.AddComponent<Image>();
        topImg.color = accent;
        topImg.raycastTarget = false;
    }

    public static TMP_Dropdown Dropdown(Transform parent, string name, Vector2 position, float width)
    {
        var root = TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources());
        root.name = name;
        var rect = root.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(width, 52);
        var dropdown = root.GetComponent<TMP_Dropdown>();
        root.AddComponent<VResQ.Core.VResqDropdownXR>();
        dropdown.captionText.fontSize = 24;
        dropdown.itemText.fontSize = 24;
        dropdown.captionText.richText = false;
        dropdown.itemText.richText = false;
        dropdown.template.sizeDelta = new Vector2(0, 290);
        dropdown.template.Find("Viewport/Content/Item").GetComponent<RectTransform>().sizeDelta = new Vector2(0, 48);
        foreach (var text in root.GetComponentsInChildren<TMP_Text>(true)) text.color = new Color(.03f, .12f, .15f);
        return dropdown;
    }

    public static Button Button(Transform parent, string name, Vector2 position, float width)
    {
        var root = Rect(name, parent, position, new Vector2(width, 54));
        var image = root.gameObject.AddComponent<Image>();
        VResqCyberStyle.ApplyButton(image, VResqCyberStyle.BtnBase);
        var button = root.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var lbl = Label(root, name, Vector2.zero, new Vector2(width - 24, 48));
        lbl.alignment = TextAlignmentOptions.Center;
        lbl.fontStyle = FontStyles.Bold;
        return button;
    }

    private static Toggle Toggle(Transform parent, string name, float x, float y)
    {
        var root = Rect(name, parent, new Vector2(x, y), new Vector2(680, 48));
        var background = Rect("Checkbox", root, new Vector2(-310, 0), new Vector2(32, 32));
        var image = background.gameObject.AddComponent<Image>();
        image.color = new Color(.15f, .3f, .33f);
        var mark = Rect("Mark", background, Vector2.zero, new Vector2(22, 22)).gameObject.AddComponent<Image>();
        mark.color = new Color(.1f, 1f, .7f);
        mark.raycastTarget = false;
        var toggle = root.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = image; toggle.graphic = mark;
        Label(root, name, new Vector2(30, 0), new Vector2(580, 48));
        return toggle;
    }

    private static Slider Slider(Transform parent, string name, float x, float y, float min, float max)
    {
        Label(parent, name, new Vector2(x, y + 40), new Vector2(680, 38));
        var root = Rect(name, parent, new Vector2(x, y), new Vector2(680, 44));
        root.gameObject.AddComponent<Image>().color = new Color(.12f, .25f, .27f);
        var handle = Rect("Handle", root, Vector2.zero, new Vector2(28, 44));
        var image = handle.gameObject.AddComponent<Image>();
        image.color = new Color(.2f, 1, .7f);
        var slider = root.gameObject.AddComponent<Slider>();
        slider.minValue = min; slider.maxValue = max; slider.targetGraphic = image; slider.handleRect = handle;
        return slider;
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var root = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        root.SetParent(parent, false); root.anchoredPosition = position; root.sizeDelta = size;
        return root;
    }

    private static TextMeshProUGUI Label(Transform parent, string text, Vector2 position, Vector2 size)
    {
        var label = Rect("Label", parent, position, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.text = text; label.fontSize = 26; label.color = new Color(.9f, .97f, .97f);
        label.alignment = TextAlignmentOptions.MidlineLeft; label.raycastTarget = false;
        return label;
    }
}
