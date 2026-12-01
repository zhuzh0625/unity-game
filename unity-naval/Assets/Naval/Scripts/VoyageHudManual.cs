using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Galleon
{
    public sealed partial class VoyageHud
    {
        static readonly Vector2 ManualSize = new(924f, 622f);
        static readonly Color MenuInk = new(.023f, .058f, .068f, .97f);
        static readonly Color ManualDivider = new(.54f, .62f, .58f, .35f);
        RectTransform manualPanel;
        TextMeshProUGUI manualMode, modeControls;
        public Button InstructionsButton { get; private set; }
        public Button ManualBackButton { get; private set; }
        internal bool IsManualOpen => manualPanel.gameObject.activeInHierarchy;

        void BuildPauseMenu()
        {
            var top = new Vector2(.5f, 1f);
            pauseMenu = Panel(root, "暂停菜单", Centre, Vector2.zero, new Vector2(332, 272), MenuInk);
            Rule(pauseMenu, top, Vector2.zero, new Vector2(332, 3), Brass);
            Label(pauseMenu, "标题", top, new Vector2(0, -21), new Vector2(276, 40), 30, Brass,
                "暂停", TextAlignmentOptions.Center);
            ResumeButton = MenuButton(pauseMenu, "ResumeVoyage", "继续游戏", 137, () => game.SetPaused(false));
            InstructionsButton = MenuButton(pauseMenu, "OpenManual", "操作说明", 82, OpenManual, secondary: true);
            PauseMenuButton = MenuButton(pauseMenu, "ReturnToFleet", "返回选船", 27, game.ReturnToMenu, secondary: true);
            ResumeButton.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = PauseMenuButton, selectOnDown = InstructionsButton };
            InstructionsButton.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = ResumeButton, selectOnDown = PauseMenuButton };
            PauseMenuButton.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = InstructionsButton, selectOnDown = ResumeButton };
            pauseMenu.gameObject.SetActive(false);

            var topLeft = Vector2.up;
            manualPanel = Panel(root, "航海手册", Centre, Vector2.zero, ManualSize, MenuInk);
            Rule(manualPanel, top, Vector2.zero, new Vector2(ManualSize.x, 3), Brass);
            Label(manualPanel, "标题", topLeft, new Vector2(32, -16), new Vector2(400, 48), 32, Brass, "航海手册");
            manualMode = Label(manualPanel, "模式", Vector2.one, new Vector2(-32, -23), new Vector2(240, 36), 19,
                Paper, "", TextAlignmentOptions.MidlineRight);
            Rule(manualPanel, topLeft, new Vector2(32, -76), new Vector2(860, 1), ManualDivider);
            Rule(manualPanel, topLeft, new Vector2(462, -94), new Vector2(1, 438), ManualDivider);
            Rule(manualPanel, topLeft, new Vector2(32, -548), new Vector2(860, 1), ManualDivider);

            ManualSection(34, 92, "移动与登船",
                "WASD 移动或游泳，Shift 奔跑，空格跳跃。\n" +
                "鼠标环顾，滚轮调整镜头距离。\n" +
                "游到登船梯面，W / S 上下，A / D 左右。\n" +
                "松开方向键停在梯上，移出梯面会下落。\n" +
                "爬过舷缘登船。下梯时面向船内，按 S 后退。\n" +
                "接舷并排后，从船中部朝相邻甲板移动翻舷。");
            ManualSection(34, 322, "手持物品",
                "1 手枪　 2 砍刀　 3 药剂\n" +
                "再按同一数字键收起物品。\n" +
                "手枪　右键举枪或放低，瞄准时可移动。\n" +
                "左键开火，持枪 5 秒完成装填。\n" +
                "砍刀　左键挥砍，按住可连续挥砍。\n" +
                "药剂　左键喝药，1 秒后恢复 50 点生命。");
            ManualSection(486, 92, "船上岗位",
                "E 接手或离岗。舵轮 A/D 转舵，W/S 调帆。\n" +
                "弹药箱按 E，选 1 火药、2 圆弹、3 葡萄弹、4 钩爪。\n" +
                "舷炮先装火药，再取弹装入，每步按 E 用 1 秒。\n" +
                "鼠标瞄准，左键发射，0.5 秒后出膛。钩爪射程 50 米。\n" +
                "旋转炮射程 200 米，自动装填 10 秒。\n" +
                "接舷后在绳端按 E 拆钩，需 10 秒。\n" +
                "在破口或舱底泵按 E 修补或排水。");
            modeControls = ManualSection(486, 322, "本局操作", "");
            ManualBackButton = MenuButton(manualPanel, "BackToPause", "返回", 17, CloseManual);
            ManualBackButton.navigation = new Navigation { mode = Navigation.Mode.None };
            manualPanel.gameObject.SetActive(false);
        }

        TextMeshProUGUI ManualSection(float left, float top, string title, string content)
        {
            Label(manualPanel, title, Vector2.up, new Vector2(left, -top), new Vector2(408, 30), 21, Brass, title);
            return Label(manualPanel, title + "正文", Vector2.up, new Vector2(left, -top - 36f), new Vector2(408, 184),
                17.5f, Paper, content, TextAlignmentOptions.TopLeft);
        }

        void OpenManual()
        {
            if (game.IsFleetBattle)
            {
                manualMode.text = "3v3 海战";
                modeControls.text =
                    "按住 Tab 查看全员计分板，松开关闭。\n" +
                    "按住 Q 查看其他船只和双方基地的名称、距离。\n" +
                    "蓝色为己方，红色为敌方。边缘箭头指向屏外。\n" +
                    "落水后有 20 秒可游向敌船或友船并登船。\n" +
                    "长按 R 满 2 秒自尽，松开取消。\n" +
                    "阵亡后视角跟随尸体，可环顾、缩放。\n" +
                    "母船复活后可登船，船长阵亡时可由船员代舵。";
            }
            else if (game.IsCombatTest)
            {
                manualMode.text = "战斗测试";
                modeControls.text =
                    "甲板上有两个假人，可练习手枪和砍刀。\n" +
                    "F6  在本船触发两处漏点，练习修补与排水。\n" +
                    "F8  重新开始战斗测试。";
            }
            else
            {
                manualMode.text = "1v1 测试";
                modeControls.text =
                    "按住 Tab 查看全员计分板，松开关闭。\n" +
                    "按住 Q 查看其他船只，箭头指向屏外目标。\n" +
                    "船长阵亡时，其他船员可临时掌舵。\n" +
                    "F6  在本船触发两处漏点，练习修补与排水。\n" +
                    "F8  使用当前船型重新开局。";
            }
            FitManualToCanvas();
            pauseMenu.gameObject.SetActive(false);
            manualPanel.gameObject.SetActive(true);
            ManualBackButton.Select();
        }

        void FitManualToCanvas()
        {
            Vector2 available = root.rect.size - new Vector2(32, 32);
            float scale = Mathf.Clamp01(Mathf.Min(available.x / ManualSize.x, available.y / ManualSize.y));
            if (!Mathf.Approximately(manualPanel.localScale.x, scale))
                manualPanel.localScale = new Vector3(scale, scale, 1f);
        }

        internal void CloseManual()
        {
            manualPanel.gameObject.SetActive(false);
            pauseMenu.gameObject.SetActive(true);
            InstructionsButton.Select();
        }
    }
}
