using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Galleon
{
    public sealed partial class VoyageHud
    {
        const float BoardWidth = 1230f;
        const float TeamWidth = 584f;
        const float TableTop = 68f;
        const float TeamHeaderHeight = 64f;
        const float RowHeight = 24f;

        static readonly string[] CellNames = { "Name", "Ship", "Kills", "Deaths", "Points" };
        static readonly string[] CellHeadings = { "名称", "船只名称", "击杀", "死亡", "分数" };
        static readonly float[] CellWidths = { 154f, 206f, 62f, 62f, 76f };
        static readonly Color HighlightInk = new(.095f, .145f, .145f);
        static readonly Color PlayerBand = new(.96f, .81f, .52f);
        static readonly Color MutedPaper = new(.75f, .82f, .82f);
        static readonly Color EvenBand = new(.095f, .137f, .151f);
        static readonly Color OddBand = new(.067f, .105f, .119f);

        sealed class ScoreRow
        {
            public Image Band;
            public RawImage Skull;
            public TextMeshProUGUI[] Cells;
            public int Kills, Deaths, Points;
        }

        readonly RectTransform[] teamColumns = new RectTransform[2];
        readonly TextMeshProUGUI[] teamCounts = new TextMeshProUGUI[2];
        readonly List<ScoreRow>[] teamRows = { new(), new() };
        readonly List<ScoreRow> boundRows = new();
        RectTransform scoreTable;
        Texture2D scoreboardSkull;
        int longestTeam;
        int boardFriendlyTickets, boardEnemyTickets;

        void BuildScoreboard()
        {
            scoreboardSkull = Resources.Load<Texture2D>("UI/ScoreboardSkull");
            defeat = Panel(root, "沉没结果", Centre, Vector2.zero, new Vector2(BoardWidth, 280), MenuInk);
            Rule(defeat, Vector2.up, Vector2.zero, new Vector2(BoardWidth, 3), Brass);
            outcomeTitle = Label(defeat, "标题", Vector2.up, new Vector2(22, -12), new Vector2(475, 44), 30, Paper);
            outcomeTitle.fontStyle = FontStyles.Bold;
            outcomeReason = Label(defeat, "原因", Vector2.one, new Vector2(-24, -13), new Vector2(632, 42), 19,
                MutedPaper, alignment: TextAlignmentOptions.MidlineRight);
            scoreTable = Box(defeat, "Scoreboard", Vector2.up, new Vector2(22, -TableTop),
                new Vector2(BoardWidth - 44f, 0));

            for (int side = 0; side < teamColumns.Length; side++)
            {
                bool friendly = side == 0;
                Color accent = friendly ? FriendlyName : EnemyName;
                var team = teamColumns[side] = Box(scoreTable, friendly ? "Friendly" : "Enemy", Vector2.up,
                    new Vector2(side * (TeamWidth + 18f), 0), new Vector2(TeamWidth, 0));
                var banner = Panel(team, "Team", Vector2.up, Vector2.zero, new Vector2(TeamWidth, 34),
                    friendly ? new Color(.09f, .21f, .28f) : new Color(.28f, .145f, .13f));
                Rule(banner, Vector2.up, Vector2.zero, new Vector2(4, 34), accent);
                Label(banner, "Faction", Vector2.up, new Vector2(12, 0), new Vector2(280, 34), 20, accent,
                    friendly ? "己方 · 海盗" : "敌方 · 海军").fontStyle = FontStyles.Bold;
                teamCounts[side] = Label(banner, "Count", Vector2.one, new Vector2(-12, 0),
                    new Vector2(112, 34), 16, Paper, alignment: TextAlignmentOptions.MidlineRight);
                var heading = Box(team, "Headings", Vector2.up, new Vector2(0, -35), new Vector2(TeamWidth, 27));
                CreateScoreCells(heading, true);
                Rule(team, Vector2.up, new Vector2(0, -62), new Vector2(TeamWidth, 1), ManualDivider);
            }

            var bottom = new Vector2(.5f, 0);
            outcomeRestart = Label(defeat, "重新开局", bottom, new Vector2(-215, 14), new Vector2(190, 42), 17,
                MutedPaper, "F8  重新开局", TextAlignmentOptions.Center);
            DefeatMenuButton = MenuButton(defeat, "ReturnToFleet", "返回选船", 14, game.ReturnToMenu);
            defeat.gameObject.SetActive(false);
        }

        TextMeshProUGUI[] CreateScoreCells(RectTransform line, bool heading)
        {
            var cells = new TextMeshProUGUI[CellNames.Length];
            float left = 12f;
            for (int i = 0; i < cells.Length; i++)
            {
                var alignment = i < 2 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
                var cell = cells[i] = Label(line, CellNames[i], Vector2.up, new Vector2(left, 0),
                    new Vector2(CellWidths[i] - 6f, line.rect.height), heading ? 15 : 17.5f,
                    heading || i == 1 ? MutedPaper : Paper, heading ? CellHeadings[i] : "", alignment);
                cell.overflowMode = TextOverflowModes.Ellipsis;
                cell.richText = false;
                cell.enableAutoSizing = !heading;
                cell.fontSizeMax = 17.5f;
                cell.fontSizeMin = 14f;
                left += CellWidths[i];
            }
            return cells;
        }

        void BindScoreboard()
        {
            boundRows.Clear();
            int[] counts = { 0, 0 };
            foreach (var entry in game.Scoreboard)
            {
                int side = entry.Ship.IsPirate ? 0 : 1;
                int index = counts[side]++;
                var rows = teamRows[side];
                if (index == rows.Count)
                {
                    var band = Panel(teamColumns[side], "Sailor" + (index + 1), Vector2.up,
                        new Vector2(0, -TeamHeaderHeight - index * RowHeight), new Vector2(TeamWidth, RowHeight - 1f), OddBand);
                    var skull = Box(band, "RespawnSkull", LeftMiddle, new Vector2(12, 0), new Vector2(17, 17))
                        .gameObject.AddComponent<RawImage>();
                    skull.texture = scoreboardSkull;
                    skull.raycastTarget = false;
                    skull.enabled = false;
                    rows.Add(new ScoreRow { Band = band.GetComponent<Image>(), Cells = CreateScoreCells(band, false), Skull = skull });
                }
                var row = rows[index];
                boundRows.Add(row);
                row.Band.gameObject.SetActive(true);
                bool player = entry.Member == game.Crew;
                row.Band.color = player ? PlayerBand : index % 2 == 0 ? EvenBand : OddBand;
                for (int i = 0; i < row.Cells.Length; i++)
                {
                    row.Cells[i].color = player ? HighlightInk : i == 1 ? MutedPaper : Paper;
                    row.Cells[i].fontStyle = player || i == 4 ? FontStyles.Bold : FontStyles.Normal;
                }
                row.Cells[0].text = entry.Name;
                row.Skull.color = row.Cells[0].color;
                row.Cells[1].text = entry.ShipName;
                row.Kills = row.Deaths = row.Points = int.MinValue;
            }
            longestTeam = Mathf.Max(counts[0], counts[1]);
            for (int side = 0; side < teamRows.Length; side++)
            {
                var rows = teamRows[side];
                for (int index = counts[side]; index < rows.Count; index++) rows[index].Band.gameObject.SetActive(false);
                teamCounts[side].text = $"{counts[side]} 人";
                teamColumns[side].SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, TeamHeaderHeight + RowHeight * counts[side]);
            }
            scoreTable.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, TeamHeaderHeight + RowHeight * longestTeam);
            scoreTable.gameObject.SetActive(longestTeam > 0);
            boardFriendlyTickets = boardEnemyTickets = -1;
        }

        bool RefreshHeldScoreboard()
        {
            bool held = boundRows.Count > 0 && Keyboard.current != null && Keyboard.current.tabKey.isPressed;
            if (held != defeat.gameObject.activeSelf)
            {
                gameplay.gameObject.SetActive(!held);
                if (held)
                {
                    HideShipMarkers();
                    ShowScoreboard(false);
                }
                defeat.gameObject.SetActive(held);
            }
            if (!held) return false;
            if (game.IsFleetBattle && (boardFriendlyTickets != game.FriendlyTickets || boardEnemyTickets != game.EnemyTickets))
            {
                boardFriendlyTickets = game.FriendlyTickets;
                boardEnemyTickets = game.EnemyTickets;
                outcomeReason.text = $"3v3 海战     己方 {boardFriendlyTickets}     敌方 {boardEnemyTickets}";
            }
            RefreshScoreValues();
            FitScoreboard();
            return true;
        }

        void ShowScoreboard(bool final)
        {
            if (!final)
            {
                outcomeTitle.text = "全员计分板";
                if (!game.IsFleetBattle) outcomeReason.text = "1v1 测试";
            }
            outcomeRestart.gameObject.SetActive(final && !game.IsFleetBattle);
            DefeatMenuButton.gameObject.SetActive(final);
            float height = TableTop + (longestTeam > 0 ? scoreTable.rect.height : 0f) + (final ? 70f : 18f);
            defeat.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            // Keep the upper view clear for the duel's sinking animation.
            var anchor = final && !game.IsFleetBattle ? new Vector2(.5f, 0) : Centre;
            defeat.anchorMin = defeat.anchorMax = defeat.pivot = anchor;
            defeat.anchoredPosition = anchor.y == 0 ? new Vector2(0, 14) : Vector2.zero;
            RefreshScoreValues();
            FitScoreboard();
        }

        void RefreshScoreValues()
        {
            for (int i = 0; i < boundRows.Count; i++)
            {
                var entry = game.Scoreboard[i];
                var row = boundRows[i];
                bool dead = entry.Member && entry.Member.Health == 0;
                if (row.Skull.enabled != dead)
                {
                    row.Skull.enabled = dead;
                    row.Cells[0].margin = new Vector4(dead ? 21f : 0f, 0f, 0f, 0f);
                }
                UpdateScoreCell(row.Cells[2], ref row.Kills, entry.Kills);
                UpdateScoreCell(row.Cells[3], ref row.Deaths, entry.Deaths);
                UpdateScoreCell(row.Cells[4], ref row.Points, entry.Points);
            }
        }

        static void UpdateScoreCell(TMP_Text label, ref int last, int value)
        {
            if (last == value) return;
            last = value;
            label.text = value.ToString();
        }

        void FitScoreboard()
        {
            Vector2 space = root.rect.size - new Vector2(28, 28);
            float scale = Mathf.Clamp01(Mathf.Min(space.x / BoardWidth, space.y / defeat.rect.height));
            if (!Mathf.Approximately(scale, defeat.localScale.x)) defeat.localScale = new Vector3(scale, scale, 1);
        }
    }
}
