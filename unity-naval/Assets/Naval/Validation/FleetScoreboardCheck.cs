using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        Transform ScoreboardPanel => KillFeedGameplay.parent.Find("沉没结果");
        static readonly string[] ScoreCellKeys = { "Name", "Ship", "Kills", "Deaths", "Points" };

        public static void BeginScoreboardUi(NavalGame session, string directory)
        {
            var check = session.gameObject.AddComponent<FleetCheck>();
            check.StartCheck(session, directory, "scoreboard-ui-check", "Personal scoreboard", check.CheckScoreboardUi());
        }

        IEnumerator CheckScoreboardUi()
        {
            using var settings = new NavalSettings.IsolatedPreferences();
            yield return StartFleetScoreRound();
            NavalSettings.FriendlyFire = true;
            var enemy = game.Ships.First(ship => !ship.IsPirate);
            var ally = game.Ships.First(ship => ship != Ship && ship.IsPirate);
            yield return CheckScoreboardHold();
            yield return HoldKeys(2, Key.Tab);

            // A held board must refresh in place after the score changes.
            LivingFleetMate(ally).TakeWeaponDamage(CrewHealth.Maximum, Crew, CrewKillWeapon.Cutlass);
            LivingFleetMate(enemy).TakeWeaponDamage(CrewHealth.Maximum, LivingFleetMate(Ship), CrewKillWeapon.Pistol);
            yield return new WaitForEndOfFrame();
            Require(game.Scoreboard.Any(score => score.Points < 0) && game.Scoreboard.Any(score => score.Kills > 0),
                "friendly and hostile casualties provide a negative and a positive sample on the held board");
            CheckScoreboardRows();
            yield return Photograph("3v3-scoreboard-live");

            SetLastFleetTickets(game.EnemyTickets, friendly: false);
            LivingFleetMate(enemy).TakeDamage(CrewHealth.Maximum);
            yield return new WaitForEndOfFrame();
            CheckFleetScoreOutcome(game.WonVoyage, "海战胜利");
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            CheckScoreboardRows();
            yield return Photograph("3v3-scoreboard-result");
            Click(game.GetComponent<VoyageHud>().DefeatMenuButton);
            yield return null;
            Require(game.IsInMenu && !game.Crew, "return-to-fleet leaves the final personal scoreboard");

            yield return StartFleetScoreRound(captain: false);
            yield return HoldKeys(2, Key.Tab);
            yield return new WaitForEndOfFrame();
            CheckScoreboardRows();
            yield return HoldKeys(2);
            var enemyCaptain = game.Navy.Company.Captain;
            enemyCaptain.TakeWeaponDamage(CrewHealth.Maximum, Crew, CrewKillWeapon.Pistol);
            var enemyGunner = game.Navy.Company.Mates.First(mate => mate.Duty == CrewDuty.Gunner);
            Crew.TakeWeaponDamage(CrewHealth.Maximum, enemyGunner, CrewKillWeapon.Cutlass);
            yield return new WaitForEndOfFrame();
            CheckVisibleFeedNames(0, "海军" + enemyGunner.name, "玩家");
            CheckVisibleFeedNames(1, "玩家", "海军" + enemyCaptain.name + "（船长）");
            yield return PhotographGameCamera("3v3-crew-kill-names", withHud: true);
            game.ReturnToMenu();
            yield return null;

            game.SelectShip(ShipType.Brigantine);
            game.StartVoyage();
            using (new AcceptanceCompanyFixture(Ship, game.Navy))
            {
                yield return CheckScoreboardHold();
                yield return HoldKeys(2, Key.Tab);
                yield return new WaitForEndOfFrame();
                CheckScoreboardRows();
                yield return Photograph("1v1-scoreboard-live");
                yield return HoldKeys(2);
                SinkBattleFixture(game.Navy);
                yield return new WaitForEndOfFrame();
                CheckScoreboardRows();
                Require(game.IsGameOver && game.WonVoyage && ScoreboardPanel.Find("重新开局").gameObject.activeInHierarchy,
                    "duel results include the F8 restart and winning outcome");
                yield return Photograph("1v1-scoreboard-result");
            }
            var formerCrew = Crew;
            yield return KeyTap(Key.F8);
            Require(Crew && Crew != formerCrew && !game.IsGameOver && !ScoreboardPanel.gameObject.activeInHierarchy,
                "F8 starts a fresh duel with its scoreboard closed");
            game.ReturnToMenu();
            yield return null;

            game.StartCombatTest();
            yield return HoldKeys(2, Key.Tab, Key.Q);
            yield return new WaitForEndOfFrame();
            Require(!ScoreboardPanel.gameObject.activeInHierarchy && NoVisibleShipMarkers() &&
                NoVisibleBaseMarkers() && KillFeedGameplay.gameObject.activeInHierarchy,
                "training keeps its regular HUD with no match roster or navigation labels");
            yield return HoldKeys(2);
            game.ReturnToMenu();
        }

        IEnumerator CheckScoreboardHold()
        {
            Require(!ScoreboardPanel.gameObject.activeInHierarchy, "scoreboard starts closed");
            yield return HoldKeys(2, Key.Q);
            yield return new WaitForEndOfFrame();
            Require(!ScoreboardPanel.gameObject.activeInHierarchy && !NoVisibleShipMarkers() &&
                (game.IsFleetBattle ? !NoVisibleBaseMarkers() : NoVisibleBaseMarkers()),
                "Q shows the voyage's ships and available bases without opening the scoreboard");
            yield return HoldKeys(2, Key.Tab, Key.Q);
            yield return new WaitForEndOfFrame();
            CheckScoreboardRows();
            Require(!KillFeedGameplay.gameObject.activeInHierarchy && NoVisibleShipMarkers() && NoVisibleBaseMarkers() &&
                !game.IsGameOver && !game.IsPaused && Time.timeScale == 1 &&
                !game.GetComponent<VoyageHud>().IsDefeatVisible && !game.GetComponent<VoyageHud>().DefeatMenuButton.isActiveAndEnabled,
                "Tab shows only the scoreboard without interrupting the running match or exposing result actions");
            yield return HoldKeys(2, Key.Tab, Key.Escape);
            yield return HoldKeys(1, Key.Tab);
            Require(game.IsPaused && !ScoreboardPanel.gameObject.activeInHierarchy,
                "pause replaces a held scoreboard");
            yield return HoldKeys(2, Key.Tab, Key.Escape);
            yield return HoldKeys(1, Key.Tab);
            yield return new WaitForEndOfFrame();
            Require(!game.IsPaused && ScoreboardPanel.gameObject.activeInHierarchy,
                "resuming with Tab held restores the scoreboard");
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            Require(!ScoreboardPanel.gameObject.activeInHierarchy && KillFeedGameplay.gameObject.activeInHierarchy &&
                NoVisibleBaseMarkers() && NoVisibleShipMarkers(), "releasing Tab restores the live HUD");
        }

        void CheckScoreboardRows()
        {
            Canvas.ForceUpdateCanvases();
            var panel = (RectTransform)ScoreboardPanel;
            var table = (RectTransform)panel.Find("Scoreboard");
            Require(table && table.gameObject.activeInHierarchy && !KillFeedGameplay.gameObject.activeInHierarchy,
                "the shared personal scoreboard is visible without gameplay UI on top");
            Rect board = MarkerScreenRect(panel);
            Require(board.xMin >= -.5f && board.yMin >= -.5f && board.xMax <= Screen.width + .5f &&
                board.yMax <= Screen.height + .5f, $"the entire scoreboard fits the {Screen.width}x{Screen.height} viewport");
            int count = 0, highlights = 0;
            foreach (bool friendly in new[] { true, false })
            {
                var team = table.Find(friendly ? "Friendly" : "Enemy");
                var roster = game.Scoreboard.Where(score => score.Ship.IsPirate == friendly).ToArray();
                var rows = team.Cast<Transform>().Where(child => child.name.StartsWith("Sailor") && child.gameObject.activeInHierarchy).ToArray();
                var countLabel = team.Find("Team/Count").GetComponent<TMP_Text>();
                countLabel.ForceMeshUpdate();
                string renderedCount = countLabel.GetParsedText();
                Require(roster.Length > 0 && rows.Length == roster.Length && renderedCount == $"{roster.Length} 人",
                    $"{team.name} roster={roster.Length}, visible rows={rows.Length}, rendered count='{renderedCount}'");
                for (int i = 0; i < rows.Length; i++)
                {
                    var entry = roster[i];
                    var row = rows[i];
                    var bg = row.GetComponent<Image>().color;
                    bool highlighted = bg.r > bg.b * 1.2f;
                    if (highlighted) highlights++;
                    string visibleName = entry.Member == Crew ? "玩家" : entry.Member.name;
                    if (entry.Ship.Company.Captain == entry.Member) visibleName += "（船长）";
                    var expected = new[] { visibleName, entry.ShipName, entry.Kills.ToString(), entry.Deaths.ToString(), entry.Points.ToString() };
                    Require(highlighted == (entry.Member == Crew), $"{team.name} row {i + 1} {entry.Name} player highlight={highlighted}");
                    for (int column = 0; column < ScoreCellKeys.Length; column++)
                    {
                        var label = row.Find(ScoreCellKeys[column]).GetComponent<TMP_Text>();
                        label.ForceMeshUpdate();
                        Rect bounds = MarkerScreenRect(label.rectTransform);
                        string rendered = label.GetParsedText();
                        if (!label.isActiveAndEnabled || rendered != expected[column] || label.isTextTruncated ||
                            bounds.xMin < board.xMin || bounds.xMax > board.xMax ||
                            bounds.yMin < board.yMin || bounds.yMax > board.yMax)
                            Require(false, $"{team.name} row {i + 1} {ScoreCellKeys[column]} expected='{expected[column]}' " +
                                $"rendered='{rendered}', active={label.isActiveAndEnabled}, truncated={label.isTextTruncated}, cell={bounds}, board={board}");
                    }
                    Note($"PASS {team.name} row {i + 1} shows {string.Join(" / ", expected)} with all five cells readable");
                    count++;
                }
            }
            Require(count == game.Scoreboard.Count && highlights == 1, "the roster shows all sailors and highlights the player alone");
            var action = game.GetComponent<VoyageHud>().DefeatMenuButton;
            if (action.isActiveAndEnabled)
                Require(!MarkerScreenRect(table).Overlaps(MarkerScreenRect((RectTransform)action.transform)),
                    "the return action sits below both teams");
        }
    }
}
