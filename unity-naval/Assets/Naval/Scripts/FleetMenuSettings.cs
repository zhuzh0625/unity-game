using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UI = UnityEngine.UI;

namespace Galleon
{
    public sealed partial class FleetMenu
    {
        RectTransform selectionPanel, settingsPanel;
        TextMeshProUGUI effectsValue, voicesValue, friendlyValue;
        internal UI.Button SettingsButton { get; private set; }
        internal UI.Slider EffectsSlider { get; private set; }
        internal UI.Slider VoicesSlider { get; private set; }
        internal UI.Button FriendlyButton { get; private set; }
        internal UI.Button BackFromSettings { get; private set; }

        void BuildSettings(RectTransform rail)
        {
            selectionPanel = rail;
            SettingsButton = Choice(Rect(rail, "OpenSettings", Vector2.one, Vector2.one,
                new Vector2(-Inset - 86, -118), new Vector2(-Inset, -76)), "设置", 18);
            SettingsButton.onClick.AddListener(() => SetSettingsOpen(true));

            settingsPanel = Rect(transform, "SettingsPanel", Vector2.zero, new Vector2(SidebarFraction, 1), Vector2.zero, Vector2.zero);
            Fill(settingsPanel, Ink);
            Fill(Rect(settingsPanel, "BrassEdge", Vector2.right, Vector2.one, new Vector2(-2, 0), Vector2.zero), Brass);
            Text(Row(settingsPanel, "Title", 59, 76), "设置", 51, Paper).fontStyle = FontStyles.Bold;
            Fill(Row(settingsPanel, "TitleRule", 161, 1), Line);
            EffectsSlider = BuildSlider("Effects", "配乐与音效", 211, out effectsValue);
            VoicesSlider = BuildSlider("Voices", "水手语音", 319, out voicesValue);
            EffectsSlider.onValueChanged.AddListener(value =>
            {
                NavalSettings.EffectsPercent = Mathf.RoundToInt(value);
                effectsValue.text = NavalSettings.EffectsPercent + "%";
            });
            VoicesSlider.onValueChanged.AddListener(value =>
            {
                NavalSettings.VoicesPercent = Mathf.RoundToInt(value);
                voicesValue.text = NavalSettings.VoicesPercent + "%";
            });

            var friendly = Row(settingsPanel, "FriendlyFire", 447, 55);
            FriendlyButton = MakeButton(friendly, Panel);
            Text(Row(friendly, "Caption", 0, 55, 16), "友军伤害", 22, Paper);
            friendlyValue = Text(Row(friendly, "Value", 0, 55, 16), "", 22, Brass, TextAlignmentOptions.MidlineRight);
            FriendlyButton.onClick.AddListener(() =>
            {
                NavalSettings.FriendlyFire = !NavalSettings.FriendlyFire;
                friendlyValue.text = NavalSettings.FriendlyFire ? "开启" : "关闭";
            });
            BackFromSettings = Choice(Rect(settingsPanel, "Back", Vector2.zero, Vector2.right,
                new Vector2(Inset, 52), new Vector2(-Inset, 112)), "返回主菜单", 22, Brass);
            BackFromSettings.onClick.AddListener(() => SetSettingsOpen(false));
            Link(EffectsSlider, BackFromSettings, VoicesSlider, null, null);
            Link(VoicesSlider, EffectsSlider, FriendlyButton, null, null);
            Link(FriendlyButton, VoicesSlider, BackFromSettings, null, null);
            Link(BackFromSettings, FriendlyButton, EffectsSlider, null, null);
            settingsPanel.gameObject.SetActive(false);
        }

        UI.Slider BuildSlider(string name, string caption, float top, out TextMeshProUGUI value)
        {
            var label = Row(settingsPanel, name + "Label", top, 36);
            Text(label, caption, 22, Paper);
            value = Text(Rect(label, "Value", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero),
                "", 22, Brass, TextAlignmentOptions.MidlineRight);
            var row = Row(settingsPanel, name + "Slider", top + 40, 36);
            Fill(row, Panel).raycastTarget = true;
            var inset = Rect(row, "Track", new Vector2(0, .5f), new Vector2(1, .5f),
                new Vector2(12, -3), new Vector2(-12, 3));
            Fill(inset, Line);
            var fill = Rect(inset, "Level", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Fill(fill, Brass);
            var handle = Rect(inset, "Handle", Vector2.zero, Vector2.up, new Vector2(-6, -8), new Vector2(6, 8));
            var knob = Fill(handle, Paper);
            var outline = row.gameObject.AddComponent<UI.Outline>();
            outline.effectColor = Paper;
            outline.effectDistance = new Vector2(1.7f, -1.7f);
            outline.enabled = false;
            row.gameObject.AddComponent<FleetButtonFocus>().Outline = outline;
            var slider = row.gameObject.AddComponent<UI.Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = knob;
            slider.maxValue = 100;
            slider.wholeNumbers = true;
            return slider;
        }

        void SetSettingsOpen(bool open)
        {
            if (!open && settingsPanel.gameObject.activeSelf) PlayerPrefs.Save();
            selectionPanel.gameObject.SetActive(!open);
            settingsPanel.gameObject.SetActive(open);
            if (open)
            {
                EffectsSlider.SetValueWithoutNotify(NavalSettings.EffectsPercent);
                VoicesSlider.SetValueWithoutNotify(NavalSettings.VoicesPercent);
                effectsValue.text = NavalSettings.EffectsPercent + "%";
                voicesValue.text = NavalSettings.VoicesPercent + "%";
                friendlyValue.text = NavalSettings.FriendlyFire ? "开启" : "关闭";
                EffectsSlider.Select();
            }
            else SettingsButton.Select();
        }

        void Update()
        {
            if (settingsPanel && settingsPanel.gameObject.activeSelf && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
                SetSettingsOpen(false);
        }
    }
}
