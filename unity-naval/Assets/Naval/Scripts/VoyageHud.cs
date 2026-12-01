using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Galleon
{
    [DefaultExecutionOrder(130)]
    public sealed partial class VoyageHud : MonoBehaviour
    {
        static readonly Color Ink = new Color(.033f, .068f, .08f, .85f);
        static readonly Color Brass = new Color(.96f, .79f, .51f);
        static readonly Color Paper = new Color(.98f, .96f, .89f);
        static readonly Color HealthGreen = new Color(.57f, .79f, .65f);
        static readonly Color Danger = new Color(1f, .61f, .51f);
        const int GunRangeStep = 100;
        const int GunRangeMarkCount = (int)NavalShip.MaxShotRange / GunRangeStep;
        const float GunRangeLabelOffset = 33f;
        const float GunRangeLabelGap = 2f;
        const float HealthTrackWidth = 184f;
        const float SwimWarningSeconds = 5f;
        static readonly Vector2 Centre = new Vector2(.5f, .5f);
        static readonly Vector2[] PistolSightAxes = { Vector2.right, Vector2.left, Vector2.up, Vector2.down };
        static readonly Vector2 GunRangeLabelSize = new Vector2(46f, 16f);
        readonly RectTransform[] rangeMarks = new RectTransform[GunRangeMarkCount];
        readonly RectTransform[] rangeLabels = new RectTransform[GunRangeMarkCount];
        RectTransform sightCentre, gunResultPanel;
        CannonShotResult? displayedGunResult;
        TextMeshProUGUI gunResultText;
        NavalGame game;
        TMP_FontAsset font;
        RectTransform root, gameplay, promptPanel, pauseMenu, reticle, defeat;
        RectTransform crewHealth, respawnCountdown, swimCountdown;
        RectTransform pistolSight, targetPanel;
        RectTransform swivelSight, swivelCentre;
        RectTransform companyPanel;
        RectTransform fleetScore;
        TextMeshProUGUI companyCount, helmStatus, outcomeTitle, outcomeReason;
        TextMeshProUGUI friendlyScore, enemyScore, outcomeRestart;
        TextMeshProUGUI leakCount, floodPercent;
        RectTransform floodFill;
        int displayedCrewCount = -1, displayedLeaks = -1, displayedFloodPercent = -1;
        int displayedFriendlyScore = -1, displayedEnemyScore = -1;
        TextMeshProUGUI promptText;
        readonly TextMeshProUGUI[] targetValues = new TextMeshProUGUI[2];
        readonly Image[] targetFills = new Image[2];
        readonly int[] displayedTargets = { -1, -1 };
        const float TargetTrackWidth = 190f;
        TextMeshProUGUI healthValue, respawnCountdownText, swimCountdownText;
        UnityEngine.UI.Image healthFill;
        UnityEngine.UI.Image progress;
        int displayedHealth = -1, displayedRespawnSeconds = -1, displayedSwimSeconds = -1;
        float voyageStart;

        public bool IsGunSightVisible => reticle && reticle.gameObject.activeInHierarchy;
        public bool IsSwivelSightVisible => swivelSight && swivelSight.gameObject.activeInHierarchy;
        public bool IsDefeatVisible => game.IsGameOver && defeat && defeat.gameObject.activeInHierarchy && !game.WonVoyage && !game.IsDraw;
        public bool IsVictoryVisible => game.IsGameOver && defeat && defeat.gameObject.activeInHierarchy && game.WonVoyage;
        public bool IsDrawVisible => game.IsGameOver && defeat && defeat.gameObject.activeInHierarchy && game.IsDraw;
        public Button ResumeButton { get; private set; }
        public Button PauseMenuButton { get; private set; }
        public Button DefeatMenuButton { get; private set; }

        internal void Initialize(NavalGame source)
        {
            game = source;
            font = Resources.Load<TMP_FontAsset>("Typography/SailorText");
            var canvasObject = new GameObject("航海界面", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1440, 810);
            scaler.matchWidthOrHeight = .5f;
            root = canvasObject.GetComponent<RectTransform>();
            gameplay = Box(root, "航行界面", Vector2.zero, Vector2.zero, Vector2.zero);
            gameplay.anchorMax = Vector2.one;
            BuildCrewHealth();
            BuildCombatHud();
            BuildFleetScore();
            var topLeft = new Vector2(0, 1);
            companyPanel = Panel(gameplay, "船员编制", Vector2.one, new Vector2(-24, -23), new Vector2(234, 119), Ink);
            companyCount = Label(companyPanel, "在船人数", topLeft, new Vector2(12, -3), new Vector2(210, 26), 17, Brass);
            Label(companyPanel, "破口标签", topLeft, new Vector2(12, -29), new Vector2(125, 25), 16, Paper, "船体破口");
            leakCount = Label(companyPanel, "破口数", Vector2.one, new Vector2(-12, -29), new Vector2(80, 25), 16,
                Paper, "", TextAlignmentOptions.MidlineRight);
            Label(companyPanel, "进水标签", topLeft, new Vector2(12, -54), new Vector2(125, 25), 16, Paper, "进水进度");
            floodPercent = Label(companyPanel, "进水百分比", Vector2.one, new Vector2(-12, -54), new Vector2(80, 25), 16,
                Paper, "", TextAlignmentOptions.MidlineRight);
            var floodTrack = Panel(companyPanel, "进水条", topLeft, new Vector2(12, -81), new Vector2(210, 6), new Color(.20f, .26f, .27f));
            floodFill = Rule(floodTrack, topLeft, Vector2.zero, new Vector2(0, 6), new Color(.43f, .81f, .89f)).rectTransform;
            helmStatus = Label(companyPanel, "值舵", topLeft, new Vector2(12, -89), new Vector2(210, 25), 16, Paper);
            BuildKillFeed();

            promptPanel = Panel(gameplay,"操作提示",new Vector2(.5f,0),new Vector2(0,30),new Vector2(415,42),Ink);
            promptText = Label(promptPanel,"当前操作",new Vector2(.5f,.5f),Vector2.zero,new Vector2(412,40),19,Paper,"",TextAlignmentOptions.Center);
            progress = Rule(promptPanel,Vector2.zero,Vector2.zero,new Vector2(415,3),Brass);
            BuildGunSight();
            BuildSwivelSight();
            BuildPauseMenu();

            BuildScoreboard();
        }

        void BuildFleetScore()
        {
            var top = new Vector2(.5f, 1f);
            fleetScore = Panel(gameplay, "FleetScore", top, new Vector2(0, -23), new Vector2(272, 56), Ink);
            Rule(fleetScore, top, Vector2.zero, new Vector2(272, 2), Brass);
            Label(fleetScore, "Caption", top, new Vector2(0, -5), new Vector2(80, 18), 14, Brass, "积分", TextAlignmentOptions.Center);
            friendlyScore = Label(fleetScore, "FriendlyScore", top, new Vector2(-61, -21),
                new Vector2(112, 30), 22, FriendlyName, "", TextAlignmentOptions.Center);
            enemyScore = Label(fleetScore, "EnemyScore", top, new Vector2(61, -21),
                new Vector2(112, 30), 22, EnemyName, "", TextAlignmentOptions.Center);
            friendlyScore.fontStyle = enemyScore.fontStyle = FontStyles.Bold;
            fleetScore.gameObject.SetActive(false);
        }

        void RefreshFleetScore()
        {
            if (!game.IsFleetBattle) return;
            if (displayedFriendlyScore != game.FriendlyTickets)
            {
                displayedFriendlyScore = game.FriendlyTickets;
                friendlyScore.SetText("己方  {0}", displayedFriendlyScore);
            }
            if (displayedEnemyScore != game.EnemyTickets)
            {
                displayedEnemyScore = game.EnemyTickets;
                enemyScore.SetText("敌方  {0}", displayedEnemyScore);
            }
        }

        void BuildCrewHealth()
        {
            var topLeft = new Vector2(0, 1);
            var topRight = new Vector2(1, 1);
            crewHealth = Panel(gameplay, "CrewHealth", topLeft, new Vector2(24, -23), new Vector2(208, 50), Ink);
            Rule(crewHealth, topLeft, Vector2.zero, new Vector2(3, 50), Brass);
            Label(crewHealth, "船员生命", topLeft, new Vector2(12, -4), new Vector2(77, 25), 16, Brass, "船员生命");
            healthValue = Label(crewHealth, "CrewHealthValue", topRight, new Vector2(-12, -4), new Vector2(104, 25), 20,
                Paper, "", TextAlignmentOptions.MidlineRight);
            healthValue.fontStyle = FontStyles.Bold;

            var trackSize = new Vector2(HealthTrackWidth, 7);
            var track = Panel(crewHealth, "CrewHealthTrack", topLeft, new Vector2(12, -32), trackSize,
                new Color(.20f, .24f, .24f));
            healthFill = Rule(track, topLeft, Vector2.zero, trackSize, HealthGreen);
            healthFill.gameObject.name = "CrewHealthFill";

            var countdownPosition = new Vector2(0, -57);
            var countdownSize = new Vector2(208, 31);
            respawnCountdown = Panel(crewHealth, "CrewRespawnCountdown", topLeft, countdownPosition, countdownSize, Ink);
            swimCountdown = Panel(crewHealth, "CrewSwimCountdown", topLeft, countdownPosition, countdownSize, Ink);
            respawnCountdownText = Label(respawnCountdown, "CountdownText", Centre, Vector2.zero, new Vector2(184, 31), 16,
                Danger, "", TextAlignmentOptions.Center);
            swimCountdownText = Label(swimCountdown, "CountdownText", Centre, Vector2.zero, new Vector2(184, 31), 16,
                Danger, "", TextAlignmentOptions.Center);
            respawnCountdownText.fontStyle = swimCountdownText.fontStyle = FontStyles.Bold;
        }

        void BuildCombatHud()
        {
            var topLeft = new Vector2(0, 1);
            var topRight = Vector2.one;

            pistolSight = Box(gameplay, "PistolSight", Centre, Vector2.zero, new Vector2(24, 24));
            foreach (var axis in PistolSightAxes)
            {
                var mark = SightStroke(pistolSight, "PistolSightMark",
                    axis.x == 0f ? new Vector2(4, 8) : new Vector2(8, 4), Paper);
                mark.anchoredPosition = axis * 8f;
            }

            targetPanel = Box(gameplay, "TestTargetHealth", topRight, new Vector2(-24, -23), new Vector2(214, 112));
            for (int i = 0; i < targetValues.Length; i++)
            {
                var row = Panel(targetPanel, "TestTarget" + i, topRight, new Vector2(0, -56f * i), new Vector2(214, 48), Ink);
                Label(row, "TargetName", topLeft, new Vector2(12, -4), new Vector2(92, 24), 16, Brass,
                    i == 0 ? "左侧假人" : "右侧假人");
                targetValues[i] = Label(row, "TargetHealthValue", topRight, new Vector2(-12, -4), new Vector2(95, 24), 17,
                    Paper, "", TextAlignmentOptions.MidlineRight);
                var size = new Vector2(TargetTrackWidth, 6);
                var track = Panel(row, "TargetHealthTrack", topLeft, new Vector2(12, -33), size, new Color(.20f, .24f, .24f));
                targetFills[i] = Rule(track, topLeft, Vector2.zero, size, HealthGreen);
                targetFills[i].gameObject.name = "TargetHealthFill";
            }
        }

        void RefreshCombatHud()
        {
            var crew = game.Crew;
            bool showSight = !crew.IsDead && crew.IsPistolAiming && !crew.IsSwivelAiming;
            pistolSight.gameObject.SetActive(showSight);
            bool showTargets = game.TestDummies.Count == targetValues.Length;
            targetPanel.gameObject.SetActive(showTargets);
            if (showTargets)
            {
                for (int i = 0; i < targetValues.Length; i++)
                {
                    int value = game.TestDummies[i].Health;
                    if (value == displayedTargets[i]) continue;
                    displayedTargets[i] = value;
                    targetValues[i].SetText("{0} / {1}", value, CrewHealth.Maximum);
                    targetFills[i].color = value <= CrewHealth.Maximum / 4 ? Danger : HealthGreen;
                    targetFills[i].rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                        TargetTrackWidth * value / CrewHealth.Maximum);
                }
            }
        }

        void RefreshCrewHealth()
        {
            var crew = game.Crew;
            int health = crew.Health;
            if (health != displayedHealth)
            {
                displayedHealth = health;
                float fraction = health / (float)CrewPlayer.MaxHealth;
                healthValue.SetText("{0} / {1}", health, CrewPlayer.MaxHealth);
                healthValue.color = fraction <= .25f ? Danger : Paper;
                healthFill.color = fraction <= .25f ? Danger : HealthGreen;
                healthFill.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, HealthTrackWidth * fraction);
            }

            if (game.IsFleetBattle) RefreshFleetRespawn(crew);
            else
            {
                float respawnSeconds = crew.RespawnSecondsRemaining;
                RefreshCountdown(respawnCountdown, respawnCountdownText, crew.IsDead, respawnSeconds,
                    respawnSeconds > 0f ? "已阵亡 · {0} 秒后复活" : "已阵亡 · 等待复活", ref displayedRespawnSeconds);
            }
            float swimSeconds = crew.SwimSecondsRemaining;
            RefreshCountdown(swimCountdown, swimCountdownText, !crew.IsDead && crew.IsSwimming && swimSeconds <= SwimWarningSeconds,
                swimSeconds, "溺水危险 · 剩余 {0} 秒", ref displayedSwimSeconds);
        }

        void RefreshFleetRespawn(CrewPlayer crew)
        {
            respawnCountdown.gameObject.SetActive(crew.IsDead);
            if (!crew.IsDead) return;

            if (game.Pirate.Flooding.IsSunk)
            {
                int shipSeconds = Mathf.CeilToInt(game.Pirate.RespawnSecondsRemaining);
                if (shipSeconds > 0)
                    respawnCountdownText.SetText("正在观察 · 母船 {0} 秒后复活", shipSeconds);
                else respawnCountdownText.text = "正在观察 · 等待母船复活";
            }
            else
            {
                int sailorSeconds = Mathf.CeilToInt(crew.RespawnSecondsRemaining);
                if (sailorSeconds > 0)
                    respawnCountdownText.SetText("正在观察 · {0} 秒后复活", sailorSeconds);
                else respawnCountdownText.text = "正在观察 · 等待安全登舰";
            }
        }

        static void RefreshCountdown(RectTransform panel, TextMeshProUGUI label, bool visible, float remaining,
            string format, ref int displayedSeconds)
        {
            if (panel.gameObject.activeSelf != visible) panel.gameObject.SetActive(visible);
            if (!visible) return;

            int seconds = Mathf.CeilToInt(remaining);
            if (seconds == displayedSeconds) return;
            displayedSeconds = seconds;
            label.SetText(format, seconds);
        }

        void BuildGunSight()
        {
            reticle = Box(gameplay, "炮位瞄点", Vector2.zero, Vector2.zero, Vector2.zero);
            reticle.anchorMax = Vector2.one;
            sightCentre = SightStroke(reticle, "中心瞄点", new Vector2(4, 4), Paper);
            for (int i = 0; i < rangeMarks.Length; i++)
            {
                int distance = GunRangeStep * (i + 1);
                rangeMarks[i] = SightStroke(reticle, "Range" + distance, new Vector2(14f, 4f), Brass);
                var badge = Panel(reticle, "RangeLabel" + distance, Centre, Vector2.zero, GunRangeLabelSize, Ink);
                Label(badge, "数值", Centre, Vector2.zero, GunRangeLabelSize, 13f, Paper, distance + " m", TextAlignmentOptions.Center);
                rangeLabels[i] = badge;
            }

            gunResultPanel = Panel(reticle, "炮击结果", new Vector2(.5f, 0f), new Vector2(0f, 79f), new Vector2(128f, 24f), Ink);
            gunResultText = Label(gunResultPanel, "结果", Centre, Vector2.zero, new Vector2(124f, 23f), 15f,
                Paper, "", TextAlignmentOptions.Center);
            gunResultPanel.gameObject.SetActive(false);
            reticle.gameObject.SetActive(false);
        }

        static RectTransform SightStroke(Transform parent, string name, Vector2 size, Color color)
        {
            var backing = Panel(parent, name, Centre, Vector2.zero, size, Ink);
            var face = Rule(backing, Vector2.zero, Vector2.zero, Vector2.zero, color).rectTransform;
            face.anchorMax = Vector2.one;
            face.offsetMin = Vector2.one;
            face.offsetMax = -Vector2.one;
            return backing;
        }

        void BuildSwivelSight()
        {
            swivelSight = Box(gameplay, "旋转炮瞄点", Vector2.zero, Vector2.zero, Vector2.zero);
            swivelSight.anchorMax = Vector2.one;
            swivelCentre = Box(swivelSight, "中心瞄点", Centre, Vector2.zero, Vector2.zero);
            SightStroke(swivelCentre, "瞄点", new Vector2(5f, 5f), Paper);
            foreach (Vector2 axis in PistolSightAxes)
            {
                Vector2 size = axis.x != 0f ? new Vector2(10f, 4f) : new Vector2(4f, 10f);
                SightStroke(swivelCentre, "基准线", size, Brass).anchoredPosition = axis * 11f;
            }
            swivelSight.gameObject.SetActive(false);
        }

        void RefreshSwivelSight()
        {
            var crew = game.Crew;
            var ship = game.Pirate;
            var camera = game.MainCamera;
            bool visible = crew && !crew.IsDead && crew.IsSwivelAiming && ship && !ship.IsBoarding && camera &&
                (uint)crew.AimedSwivelIndex < ship.Rig.SwivelGuns.Length;
            if (visible)
            {
                var muzzle = ship.Rig.SwivelGuns[crew.AimedSwivelIndex].Muzzle;
                Vector3 mark = camera.WorldToViewportPoint(muzzle.position + muzzle.forward * NavalShip.SwivelRange);
                visible = mark.z > 0f && mark.x >= 0f && mark.x <= 1f && mark.y >= 0f && mark.y <= 1f;
                if (visible) PlaceSightElement(swivelCentre, true, camera.rect.min + Vector2.Scale(camera.rect.size, mark));
            }
            if (swivelSight.gameObject.activeSelf != visible) swivelSight.gameObject.SetActive(visible);
        }

        void RefreshGunSight()
        {
            var crew = game.Crew;
            var camera = game.MainCamera;
            bool visible = crew && !crew.IsDead && crew.IsAiming && !crew.IsSwivelAiming && camera;
            if (reticle.gameObject.activeSelf != visible) reticle.gameObject.SetActive(visible);
            RefreshGunShotResult(visible ? crew.GunShotResult : null);
            if (!visible) return;

            RefreshGunRangeScale(crew, camera);
        }

        void RefreshGunShotResult(CannonShotResult? result)
        {
            if (result == displayedGunResult) return;
            displayedGunResult = result;
            gunResultPanel.gameObject.SetActive(result.HasValue);
            switch (result)
            {
                case CannonShotResult.EnemyShip:
                    gunResultText.SetText("命中敌船");
                    gunResultText.color = HealthGreen;
                    break;
                case CannonShotResult.FriendlyShip:
                    gunResultText.SetText("命中友船");
                    gunResultText.color = Danger;
                    break;
                case CannonShotResult.EnemyCrew:
                    gunResultText.SetText("命中敌方船员");
                    gunResultText.color = HealthGreen;
                    break;
                case CannonShotResult.FriendlyCrew:
                    gunResultText.SetText("命中友方船员");
                    gunResultText.color = Danger;
                    break;
                case CannonShotResult.Miss:
                    gunResultText.SetText("未命中");
                    gunResultText.color = Paper;
                    break;
            }
        }

        void RefreshGunRangeScale(CrewPlayer crew, Camera camera)
        {
            var viewport = camera.rect;
            Vector2 bore = Centre + .5f * (Vector2)camera.projectionMatrix.MultiplyPoint(Vector3.back);
            PlaceSightElement(sightCentre, true, viewport.min + Vector2.Scale(viewport.size, bore));

            Vector2 canvasSize = reticle.rect.size;
            Vector2 halfLabel = GunRangeLabelSize * .5f;
            Vector2 labelMin = Vector2.Scale(viewport.min, canvasSize) + halfLabel;
            Vector2 labelMax = Vector2.Scale(viewport.max, canvasSize) - halfLabel;
            float labelSpacing = GunRangeLabelSize.y + GunRangeLabelGap;
            float leftCeiling = labelMax.y;
            float rightCeiling = labelMax.y;
            for (int i = 0; i < rangeMarks.Length; i++)
            {
                bool hasPoint = crew.TryGetGunSightPoint(GunRangeStep * (i + 1), out var point);
                Vector3 projected = hasPoint ? camera.WorldToViewportPoint(point) : default;
                bool visible = hasPoint && projected.z > 0f && projected.x >= 0f && projected.x <= 1f &&
                    projected.y >= 0f && projected.y <= 1f;
                var anchor = viewport.min + Vector2.Scale(viewport.size, projected);
                PlaceSightElement(rangeMarks[i], visible, anchor);
                PlaceSightElement(rangeLabels[i], visible, anchor);
                if (!visible) continue;

                // Only the badges may move for readability. The ticks stay on the projectile path.
                bool left = i % 2 == 0;
                Vector2 position = Vector2.Scale(anchor, canvasSize);
                float x = Mathf.Clamp(position.x + (left ? -GunRangeLabelOffset : GunRangeLabelOffset), labelMin.x, labelMax.x);
                int laterLabelsOnSide = (rangeMarks.Length - 1 - i) / 2;
                float minY = labelMin.y + laterLabelsOnSide * labelSpacing;
                float y = Mathf.Clamp(position.y, minY, left ? leftCeiling : rightCeiling);
                if (left) leftCeiling = y - labelSpacing;
                else rightCeiling = y - labelSpacing;
                rangeLabels[i].anchoredPosition = new Vector2(x, y) - position;
            }
        }

        static void PlaceSightElement(RectTransform item, bool visible, Vector2 anchor)
        {
            if (item.gameObject.activeSelf != visible) item.gameObject.SetActive(visible);
            if (visible && item.anchorMin != anchor) item.anchorMin = item.anchorMax = anchor;
        }

        Button MenuButton(Transform parent, string name, string caption, float bottom, UnityEngine.Events.UnityAction action, bool secondary = false)
        {
            var box = Box(parent, name, new Vector2(.5f, 0f), new Vector2(0, bottom), new Vector2(222, 42));
            var button = FleetMenu.MakeButton(box, secondary ? new Color(.15f, .24f, .26f) : Brass);
            button.onClick.AddListener(action);
            Label(box, "Caption", Centre, Vector2.zero, box.sizeDelta, 19, secondary ? Paper : new Color(.07f, .14f, .15f),
                caption, TextAlignmentOptions.Center);
            return button;
        }

        internal void BeginVoyage()
        {
            displayedCrewCount = displayedLeaks = displayedFloodPercent = -1;
            displayedRespawnSeconds = displayedFriendlyScore = displayedEnemyScore = -1;
            bool fleet = game.IsFleetBattle;
            BindScoreboard();
            BuildShipMarkers();
            fleetScore.gameObject.SetActive(fleet);
            RefreshFleetScore();
            respawnCountdown.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, fleet ? 278f : 208f);
            respawnCountdownText.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, fleet ? 254f : 184f);
            voyageStart = Time.time;
            ResetKillFeed();
            root.gameObject.SetActive(true);
            defeat.gameObject.SetActive(false);
            SetPauseMenu(false);
        }

        internal void Hide()
        {
            HideShipMarkers();
            root.gameObject.SetActive(false);
        }

        public void ShowOutcome(bool won)
        {
            if (game.IsFleetBattle)
            {
                outcomeTitle.text = game.IsDraw ? "海战平局" : won ? "海战胜利" : "海战失败";
                outcomeReason.text = $"最终积分     己方 {game.FriendlyTickets}     敌方 {game.EnemyTickets}";
            }
            else
            {
                outcomeTitle.text = won ? "海战胜利" : "船只沉没";
                outcomeReason.text = won ? "敌舰上甲板已被海水完全淹没" : "上甲板已被海水完全淹没";
            }
            HideShipMarkers();
            pauseMenu.gameObject.SetActive(false);
            manualPanel.gameObject.SetActive(false);
            ShowScoreboard(true);
            gameplay.gameObject.SetActive(false);
            defeat.gameObject.SetActive(true);
            DefeatMenuButton.Select();
        }

        internal void SetPauseMenu(bool paused)
        {
            defeat.gameObject.SetActive(false);
            gameplay.gameObject.SetActive(!paused);
            manualPanel.gameObject.SetActive(false);
            pauseMenu.gameObject.SetActive(paused);
            if (paused)
            {
                HideShipMarkers();
                ResumeButton.Select();
            }
        }

        void LateUpdate()
        {
            if (!game || !game.Crew) return;
            if (game.IsGameOver)
            {
                FitScoreboard();
                return;
            }
            if (game.IsPaused)
            {
                if (IsManualOpen) FitManualToCanvas();
                return;
            }
            ExpireKills();
            if (RefreshHeldScoreboard()) return;
            RefreshShipMarkers();
            RefreshFleetScore();
            RefreshCrewHealth();
            RefreshCompany();
            RefreshCombatHud();
            string prompt = game.Crew.Prompt;
            if (string.IsNullOrEmpty(prompt))
            {
                if (game.Crew.Weapon == CrewWeapon.Pistol)
                    prompt = game.Crew.IsPistolAiming ? "WASD  移动     左键  开火     右键  放低" : "右键  举枪瞄准";
                else if (game.Crew.Weapon == CrewWeapon.Cutlass)
                    prompt = "左键  挥砍      按住左键  连砍";
                else if (game.Crew.Weapon == CrewWeapon.None && Time.time - voyageStart < 13f)
                    prompt = game.IsCombatTest ? "1  手枪      2  砍刀      3  药剂" : "WASD  移动      空格  跳跃      E  使用岗位";
            }
            float suicide = game.IsFleetBattle ? game.Crew.SuicideProgress : 0f;
            if (suicide > 0f) prompt = "长按 R  自尽";
            promptPanel.gameObject.SetActive(!game.Crew.IsDead && !string.IsNullOrEmpty(prompt));
            promptText.text=prompt;
            float fill=Mathf.Clamp01(suicide > 0f ? suicide : game.Crew.HoldProgress);
            progress.enabled=fill > .001f;
            progress.rectTransform.sizeDelta=new Vector2(415*fill,3);
            RefreshGunSight();
            RefreshSwivelSight();
        }

        void RefreshCompany()
        {
            var company = game.Pirate ? game.Pirate.Company : null;
            bool visible = company;
            if (companyPanel.gameObject.activeSelf != visible) companyPanel.gameObject.SetActive(visible);
            if (!visible) return;
            int alive = game.Crew.IsDead ? 0 : 1;
            for (int i = 0; i < company.Mates.Count; i++)
                if (company.Mates[i].Health > 0) alive++;
            if (alive != displayedCrewCount)
            {
                displayedCrewCount = alive;
                companyCount.SetText("存活船员   {0} / {1}", alive, company.Capacity);
            }
            var flooding = game.Pirate.Flooding;
            if (flooding.ActiveLeaks != displayedLeaks)
            {
                displayedLeaks = flooding.ActiveLeaks;
                leakCount.SetText("{0} 处", displayedLeaks);
                leakCount.color = displayedLeaks > 0 ? Danger : Paper;
            }
            float level = flooding.WaterLevel01;
            if (floodFill.anchorMax.x != level) floodFill.anchorMax = new Vector2(level, 1f);
            int percent = Mathf.FloorToInt(level * 100f);
            if (percent == 0) floodPercent.text = level > 0f ? "<1%" : "0%";
            else if (percent != displayedFloodPercent) floodPercent.SetText("{0}%", percent);
            displayedFloodPercent = percent;

            if (game.Pirate.IsBoarding)
                helmStatus.text = game.Pirate.BoardingAlongside ? "接舷战 · 两船已并排" : "钩爪命中 · 两船靠拢中";
            else if (game.IsFleetBattle && game.Pirate.Flooding.IsSunk)
                helmStatus.text = game.IsPlayerHelmsman ? "船长 · 母船待复活" : "船员 · 母船待复活";
            else if (game.IsFleetBattle && !game.IsPlayerHelmsman)
                helmStatus.text = "船员 · AI 掌舵";
            else if (!game.Crew.IsDead)
                helmStatus.text = game.Crew.IsAtHelm ? "船长 · 正在掌舵" : "船长 · 可接舵";
            else if (company.ActingCaptain is CrewMate acting)
                helmStatus.text = DeputyHelmStatus(acting, game.Pirate);
            else helmStatus.text = "舵轮暂无接替者";
        }

        static string DeputyHelmStatus(CrewMate acting, NavalShip ship)
        {
            if (acting.Job == CrewPlayer.Role.Gun) return "代理舵手 · 支援炮位";
            if (acting.Job is CrewPlayer.Role.Leak or CrewPlayer.Role.Pump) return "代理舵手 · 支援损管";
            if (acting.Job != CrewPlayer.Role.Helm || !acting.AtPost) return "代理舵手正在就位";
            if (ship.Anchored) return "代理掌舵 · 已下锚";
            if (ship.Rudder < -.05f) return "代理掌舵 · 左舵";
            if (ship.Rudder > .05f) return "代理掌舵 · 右舵";
            return "代理掌舵 · 正舵";
        }

        static RectTransform Box(Transform parent,string name,Vector2 anchor,Vector2 position,Vector2 size)
        {
            var box = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            box.SetParent(parent,false);
            box.anchorMin=box.anchorMax=box.pivot=anchor;
            box.anchoredPosition=position;
            box.sizeDelta=size;
            return box;
        }

        static UnityEngine.UI.Image Rule(Transform parent,Vector2 anchor,Vector2 pos,Vector2 size,Color color)
        {
            var item=Box(parent,"线",anchor,pos,size).gameObject.AddComponent<UnityEngine.UI.Image>();
            item.color=color;
            item.raycastTarget=false;
            return item;
        }

        static RectTransform Panel(Transform parent,string name,Vector2 anchor,Vector2 pos,Vector2 size,Color color)
        {
            var box=Box(parent,name,anchor,pos,size);
            var image=box.gameObject.AddComponent<UnityEngine.UI.Image>();
            image.color=color;
            image.raycastTarget=false;
            return box;
        }

        TextMeshProUGUI Label(Transform parent,string name,Vector2 anchor,Vector2 position,Vector2 size,float point,Color color,string value="",TextAlignmentOptions alignment=TextAlignmentOptions.MidlineLeft)
        {
            var text=Box(parent,name,anchor,position,size).gameObject.AddComponent<TextMeshProUGUI>();
            text.font=font;
            text.fontSize=point;
            text.color=color;
            text.alignment=alignment;
            text.textWrappingMode=TextWrappingModes.NoWrap;
            text.raycastTarget=false;
            text.text=value;
            return text;
        }
    }
}
