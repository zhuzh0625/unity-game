using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckIndividualBattleScores()
        {
            using var preferences = new NavalSettings.IsolatedPreferences();
            NavalSettings.FriendlyFire = true;
            game.StartFleetBattle(1, false);
            SailorScore player = Crew.Score;
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                var roster = game.Scoreboard;
                Require(roster.Count == 48 && roster.Count(row => row.Ship.IsPirate) == 24 &&
                    roster.Select(row => row.Name).Distinct().Count() == 48 &&
                    roster.All(row => row.Points == 0 && row.Kills == 0 && row.Deaths == 0),
                    "both fleet rosters contain 24 individually named participants with zero initial statistics");
                var expected = roster.OrderByDescending(row => row.Ship.IsPirate).ThenBy(row => row.Ship.FleetNumber)
                    .ThenBy(row => row.Name, StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"), false));
                Require(roster.SequenceEqual(expected) && roster.Count(row => row.Member == Crew) == 1 &&
                    player.Ship == game.Ships[1] && game.Ships.All(s => s.ScoringCrew.Count == s.Company.Capacity &&
                    s.ScoringCrew.All(row => row.Ship == s && roster.Contains(row))),
                    "fleet-number and name order, original ship affiliation and the single player row agree");

                var ally = game.Ships[0].Company.Mates[1];
                var enemy = game.Navy.Company.Mates[1];
                ally.TakeWeaponDamage(25, Crew, CrewKillWeapon.Cutlass);
                Require(ally.Health == 75 && player.Points == 0 && ally.Score.Deaths == 0,
                    "a nonlethal wound produces no kill or death score");
                ally.TakeWeaponDamage(100, Crew, CrewKillWeapon.Cutlass);
                ally.TakeWeaponDamage(100, Crew, CrewKillWeapon.Cutlass);
                Require(player.Points == -100 && player.Kills == 0 && ally.Score.Deaths == 1 && game.FriendlyTickets == 149,
                    "a team kill costs the actual killer 100 personal points and the victim one team ticket, only once");
                NavalSettings.FriendlyFire = false;
                var otherAlly = game.Ships[2].Company.Mates[0];
                otherAlly.TakeWeaponDamage(100, Crew, CrewKillWeapon.Pistol);
                Require(otherAlly.Health == 100 && player.Points == -100 && otherAlly.Score.Deaths == 0,
                    "protected friendly sailors give neither kill points nor deaths");
                int previousFeed = ShownKills();
                enemy.TakeWeaponDamage(100, otherAlly, CrewKillWeapon.Pistol);
                Require(otherAlly.Score.Points == 100 && otherAlly.Score.Kills == 1 && enemy.Score.Deaths == 1 &&
                    game.EnemyTickets == 149 && ShownKills() == previousFeed,
                    "an allied AI's filtered kill still gives 100 and a kill to its own row");

                for (int i = 0; i < 41; i++) Crew.Tick(new CrewCommand { SuicideHeld = true }, .05f);
                Require(Crew.IsDead && player.Deaths == 1 && player.Kills == 0 && player.Points == -100 && game.FriendlyTickets == 148,
                    "suicide only registers a personal death and one team ticket");
                SinkBattleFixture(player.Ship);
                yield return BattleWait(10.3f);
                Require(!player.Ship.Flooding.IsSunk && !Crew.IsDead && player == Crew.Score && roster.Contains(player) &&
                    player.Deaths == 1 && player.Points == -100 && ally.Score.Deaths == 1 && otherAlly.Score.Kills == 1,
                    "sailor and mother-ship respawns retain the same rows, signed scores and deaths");

                game.FinishVoyage(true);
                int sum = roster.Sum(row => row.Points);
                player.AddPoints(50);
                player.AddPumpingTime(5);
                Require(roster.Sum(row => row.Points) == sum && player.Points == -100,
                    "the scoreboard is frozen from the instant the match ends");
            }
            game.ReturnToMenu();
            player.AddPoints(100);
            Require(game.Scoreboard.Count == 0 && player.Points == -100,
                "retired participants no longer receive points after leaving the match");
            yield return null;
        }
    }
}
