using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        const BindingFlags FleetScorePrivate = BindingFlags.Instance | BindingFlags.NonPublic;

        internal IEnumerator CheckFleetScoreFeed()
        {
            using var preferences = new NavalSettings.IsolatedPreferences();
            yield return StartFleetScoreRound();
            var ownShip = Ship;
            var ownCrew = Crew;
            yield return KeyTap(Key.F6);
            yield return KeyTap(Key.F8);
            Require(Ship == ownShip && Crew == ownCrew && game.IsFleetBattle && Ship.Flooding.ActiveLeaks == 0 &&
                !game.IsCombatTest && game.TestDummies.Count == 0,
                "F6 and F8 leave the 3v3 fight, crew and undamaged hull in place");

            CheckSimplifiedVoyageHud();
            CheckSimplePauseState(false);

            var allies = game.Ships.Where(ship => ship.IsPirate && ship != Ship).ToArray();
            var opponents = game.Ships.Where(ship => !ship.IsPirate).ToArray();
            yield return CheckFleetScoreAudio(allies, opponents[0]);
            CheckFleetScoreAndKills(allies, opponents);
            yield return new WaitForEndOfFrame();
            CheckFleetScoreHud("the score HUD reflects deaths scored during the running battle");

            SinkFleetScoreShip(allies[0]);
            SinkFleetScoreShip(opponents[2]);
            Require(allies[0].Flooding.IsSunk && opponents[2].Flooding.IsSunk &&
                ShownKills() == 5 && KillFeedPanel.gameObject.activeInHierarchy &&
                KillFeedPanel.GetComponent<RectTransform>().anchorMax == Vector2.one,
                "both fleet sink events coexist with the player ship's kill in the right-hand feed");
            CheckFleetSinkRow(0, opponents[2], "敌方");
            CheckFleetSinkRow(1, allies[0], "己方");
            Require(KillFeedPart(2, "Weapon").text.Contains("误杀") && KillFeedPart(4, "Weapon").text == "砍刀",
                "both friendly fire and enemy kill entries remain beneath the sinking announcements");
            yield return Photograph("fleet-sinking-feed");
            yield return null;

            var hud = game.GetComponent<VoyageHud>();
            SetLastFleetTickets(game.EnemyTickets, friendly: false);
            LivingFleetMate(opponents[0]).TakeDamage(CrewHealth.Maximum);
            Require(!game.IsGameOver && game.EnemyTickets == 0, "enemy's last real death spends its last ticket before frame resolution");
            yield return new WaitForEndOfFrame();
            CheckFleetScoreOutcome(hud.IsVictoryVisible && game.WonVoyage, "海战胜利");
            yield return Photograph("fleet-victory-scoreboard");
            game.ReturnToMenu();
            yield return null;

            yield return StartFleetScoreRound();
            SetLastFleetTickets(game.FriendlyTickets, friendly: true);
            Crew.TakeDamage(CrewHealth.Maximum);
            yield return new WaitForEndOfFrame();
            CheckFleetScoreOutcome(hud.IsDefeatVisible && !game.WonVoyage, "海战失败");
            game.ReturnToMenu();
            yield return null;

            yield return StartFleetScoreRound();
            SetLastFleetTickets(game.FriendlyTickets, friendly: true);
            SetLastFleetTickets(game.EnemyTickets, friendly: false);
            Crew.TakeDamage(CrewHealth.Maximum);
            LivingFleetMate(game.Navy).TakeDamage(CrewHealth.Maximum);
            Require(!game.IsGameOver && game.FriendlyTickets == 0 && game.EnemyTickets == 0,
                "one frame can record both last deaths before the result is decided");
            yield return new WaitForEndOfFrame();
            CheckFleetScoreOutcome(hud.IsDrawVisible && game.IsDraw && !hud.IsVictoryVisible && !hud.IsDefeatVisible, "海战平局");
            yield return Photograph("fleet-score-draw");
            game.ReturnToMenu();
            yield return null;

            yield return StartFleetScoreRound();
            Require(!hud.IsVictoryVisible && !hud.IsDefeatVisible && !hud.IsDrawVisible &&
                ShownKills() == 0 && Time.timeScale == 1f, "starting after a result clears the prior result and battle feed");
            var enemyFleet = game.Ships.Where(ship => !ship.IsPirate).ToArray();
            int crewLost = enemyFleet.Sum(ship => ship.Company.Mates.Count);
            foreach (var ship in enemyFleet) SinkFleetScoreShip(ship);
            yield return new WaitForEndOfFrame();
            Require(!game.IsGameOver && enemyFleet.All(ship => ship.Flooding.IsSunk) &&
                game.EnemyTickets == 150 - crewLost && ShownKills() == 3,
                "losing the whole fleet spends only the lost sailors' tickets and the match continues");
            yield return BattleWait(10.1f);
            Require(!game.IsGameOver && enemyFleet.All(ship => !ship.Flooding.IsSunk) &&
                game.EnemyTickets == 150 - crewLost, "all three ships relaunch without another ticket charge");
            NavalSettings.FriendlyFire = false;
            var ownMate = LivingFleetMate(Ship);
            Vector3 overboard = FleetScoreMidship(Ship) + Ship.transform.right * (Ship.Definition.Beam + 5f);
            overboard.y = -1f;
            ownMate.transform.position = overboard;
            yield return null;
            yield return new WaitForEndOfFrame();
            Require(ownMate.Health == 0 && game.FriendlyTickets == 149 && ShownKills() == 1 &&
                KillFeedPart(0, "Attacker").text.Contains(ownMate.name) && KillFeedPart(0, "Weapon").text == "自杀",
                "a home-ship AI going overboard generates one named suicide entry and costs one ticket");
            for (int i = 0; i < 41; i++) Crew.Tick(new CrewCommand { SuicideHeld = true }, .05f);
            Require(Crew.IsDead && game.FriendlyTickets == 148 && ShownKills() == 2 &&
                KillFeedPart(0, "Attacker").text == "玩家（船长）" && KillFeedPart(0, "Weapon").text == "自杀" &&
                Ship.EnemyCrewKills == 0, "holding R produces one player suicide with no enemy kill credit");
            yield return Photograph("home-ship-suicides");
            yield return KeyTap(Key.Escape);
            CheckSimplePauseState(true);
            Click(hud.PauseMenuButton);
            yield return null;
            Require(game.IsInMenu && !game.IsFleetBattle && !Crew && Time.timeScale == 1f,
                "Return to Fleet in the 3v3 pause menu resets the live battle and restores the menu");
        }

        IEnumerator StartFleetScoreRound(bool captain = true)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Require(game.IsInMenu && !game.IsFleetBattle, "3v3 scoring fixture begins in the main menu");
            Click(game.Menu.FleetButton);
            yield return null;
            Require(!game.Menu.CombatButton.gameObject.activeInHierarchy &&
                !game.Menu.StartButton.gameObject.activeInHierarchy && game.Ships.Count == 0,
                "3v3 displays its own confirmation and hides the 1v1 start and combat test");
            Click(game.Menu.GetFleetShipButton(0));
            Click(game.Menu.GetFleetRoleButton(captain));
            Click(game.Menu.FleetStartButton);
            type = ShipType.Brigantine;
            Crew.ReadDeviceInput = false;
            // Isolate the scoring and sound cases from unrelated autonomous crew actions.
            foreach (var ship in game.Ships) ship.Company.enabled = false;
            Require(game.IsFleetBattle && !game.IsGameOver && game.Ships.Count == 6 &&
                game.FriendlyTickets == 150 && game.EnemyTickets == 150 && ShownKills() == 0 &&
                game.Ships.All(ship => ship.EnemyCrewKills == 0),
                "a new 3v3 fight starts at 150–150 with an empty feed");
            CheckFleetScoreHud("both starting scores are visible in the HUD");
        }

        void CheckFleetScoreHud(string evidence)
        {
            var score = KillFeedGameplay.Find("FleetScore");
            Require(score.gameObject.activeInHierarchy &&
                score.Find("FriendlyScore").GetComponent<TMP_Text>().text == $"己方  {game.FriendlyTickets}" &&
                score.Find("EnemyScore").GetComponent<TMP_Text>().text == $"敌方  {game.EnemyTickets}", evidence);
        }

        void CheckFleetScoreAndKills(NavalShip[] allies, NavalShip[] opponents)
        {
            const int lethal = CrewHealth.Maximum;
            var sailor = LivingFleetMate(opponents[0]);
            sailor.TakeDamage(lethal);
            sailor.TakeDamage(lethal);
            Require(sailor.Health == 0 && game.EnemyTickets == 149 && game.FriendlyTickets == 150 && ShownKills() == 0,
                "environmental death costs one defending ticket, with no duplicate or crew kill row");

            int friendly = 150;
            int enemy = 149;
            foreach (var ally in allies)
            {
                var alliedGunner = LivingFleetMate(ally);
                var enemyCrew = LivingFleetMate(opponents[0]);
                enemyCrew.TakeWeaponDamage(lethal, alliedGunner, CrewKillWeapon.Cannon);
                enemyCrew.TakeWeaponDamage(lethal, alliedGunner, CrewKillWeapon.Cannon);
                Require(enemyCrew.Health == 0 && game.EnemyTickets == --enemy && game.FriendlyTickets == friendly && ShownKills() == 0,
                    $"{ally.name} killing enemy crew spends one enemy ticket and stays out of the feed");
                alliedGunner.TakeWeaponDamage(lethal, LivingFleetMate(opponents[1]), CrewKillWeapon.Pistol);
                Require(alliedGunner.Health == 0 && game.FriendlyTickets == --friendly && game.EnemyTickets == enemy && ShownKills() == 0,
                    $"{ally.name} taking a crew casualty spends one friendly ticket and stays out of the feed");
            }

            var victim = LivingFleetMate(opponents[1]);
            victim.TakeWeaponDamage(lethal, Crew, CrewKillWeapon.Cutlass);
            victim.TakeWeaponDamage(lethal, Crew, CrewKillWeapon.Cutlass);
            Require(victim.Health == 0 && game.EnemyTickets == enemy - 1 && game.FriendlyTickets == friendly &&
                ShownKills() == 1 && KillFeedPart(0, "Attacker").text == "玩家（船长）" &&
                KillFeedPart(0, "Weapon").text == "砍刀" && KillFeedPart(0, "Victim").text.Contains(victim.name),
                "a kill from the player's own ship costs one enemy ticket and produces exactly one named feed row");

            var alliedVictim = LivingFleetMate(allies[0]);
            alliedVictim.TakeWeaponDamage(lethal, Crew, CrewKillWeapon.Cannon);
            alliedVictim.TakeWeaponDamage(lethal, Crew, CrewKillWeapon.Cannon);
            Require(game.FriendlyTickets == --friendly && ShownKills() == 2 && KillFeedPart(0, "Attacker").text == "玩家（船长）" &&
                KillFeedPart(0, "Victim").text.Contains(allies[0].FleetNumber + "号·" + alliedVictim.name) &&
                KillFeedPart(0, "Weapon").text == "舷炮误杀",
                "player killing another friendly ship's sailor is named once as friendly fire");
            var alliedAttacker = LivingFleetMate(allies[1]);
            var mate = LivingFleetMate(allies[0]);
            mate.TakeWeaponDamage(lethal, alliedAttacker, CrewKillWeapon.Pistol);
            Require(game.FriendlyTickets == --friendly && ShownKills() == 3 && KillFeedPart(0, "Weapon").text == "手枪误杀" &&
                KillFeedPart(0, "Attacker").text.Contains(alliedAttacker.name) && KillFeedPart(0, "Victim").text.Contains(mate.name),
                "friendly fire between the other allied ships is visible");
            Require(Ship.EnemyCrewKills == 1 && allies.All(ally => ally.EnemyCrewKills == 1) &&
                opponents[1].EnemyCrewKills == 2 && opponents[0].EnemyCrewKills == 0 && opponents[2].EnemyCrewKills == 0,
                "all ships receive their enemy kill credits, including hidden feed events, excluding team kills and environment");
        }

        IEnumerator CheckFleetScoreAudio(NavalShip[] allies, NavalShip opponent)
        {
            const string cannon = "03-cannon-fire";
            const string collision = "05-ship-collision";
            const string repair = "09-hull-repair";
            var audio = game.GetComponent<NavalAudio>();
            int voiceSeed = NavalAudioCheck.PlayVoiceSeed;
            bool Playing(string clip) => audio.GetComponentsInChildren<AudioSource>(true)
                .Any(source => source.isPlaying && source.clip && source.clip.name == clip);
            string Attack(CrewDamageTarget actor) => $"attack-{actor.VoiceIndex + 1}";

            Vector3 shipBerth = FleetScoreMidship(Ship);
            foreach (var ally in allies)
            {
                var actor = LivingFleetMate(ally);
                audio.SetVoiceSeed(voiceSeed);
                FireFleetScoreGun(ally, actor);
                NavalAudio.SetAction(actor, NavalSound.Repair, true);
                Require(!Playing(cannon) && !Playing(Attack(actor)) && !Playing(repair),
                    $"{ally.name} fires a real gun with no muzzle, attack voice or repair sound");
                NavalAudio.SetAction(actor, NavalSound.Repair, false);

                Vector3 berth = FleetScoreMidship(ally);
                ally.PlaceAtSea(shipBerth, Ship.Course);
                yield return null;
                Require(FleetScoreHullSeparation(ally, Ship) > .1f && !Playing(collision),
                    $"{ally.name} separates from the player's hull through real contact without collision sound");
                ally.PlaceAtSea(berth, Ship.Course);
                Ship.PlaceAtSea(shipBerth, 0f);
            }

            var friendly = LivingFleetMate(Ship);
            audio.SetVoiceSeed(voiceSeed);
            FireFleetScoreGun(Ship, friendly);
            NavalAudio.SetAction(friendly, NavalSound.Repair, true);
            Require(Playing(cannon) && Playing(Attack(friendly)) && Playing(repair),
                "the player's own ship plays the same muzzle, attack voice and repair sound");
            NavalAudio.SetAction(friendly, NavalSound.Repair, false);

            Vector3 enemyBerth = FleetScoreMidship(opponent);
            opponent.PlaceAtSea(shipBerth, Ship.Course);
            yield return null;
            Require(FleetScoreHullSeparation(opponent, Ship) > .1f && Playing(collision),
                "real enemy contact separates the hulls and plays the player's collision sound");
            opponent.PlaceAtSea(enemyBerth, 180f);
            Ship.PlaceAtSea(shipBerth, 0f);
        }

        static Vector3 FleetScoreMidship(NavalShip ship) =>
            ship.transform.TransformPoint(0f, 0f, ship.Definition.PivotZ);

        static float FleetScoreHullSeparation(NavalShip a, NavalShip b)
        {
            Vector3 difference = FleetScoreMidship(a) - FleetScoreMidship(b);
            return new Vector2(difference.x, difference.z).magnitude;
        }

        static CrewMate LivingFleetMate(NavalShip ship) => ship.Company.Mates.First(mate => mate.Health > 0);

        void FireFleetScoreGun(NavalShip ship, CrewDamageTarget actor)
        {
            int index = Enumerable.Range(0, ship.Rig.Guns.Length).First(gun => !ship.IsGunSubmerged(gun));
            ship.Load(index);
            Require(ship.Fire(index, 0f, 0f, actor), $"{ship.name} launched a round from a loaded cannon");
            // Keep the sound dispatch case independent of the subsequent controlled hull contacts.
            foreach (var round in FindObjectsByType<RoundShot>(FindObjectsSortMode.None))
            {
                round.gameObject.SetActive(false);
                Destroy(round.gameObject);
            }
        }

        static void SinkFleetScoreShip(NavalShip ship)
        {
            var flooding = ship.Flooding;
            typeof(HullFlooding).GetMethod("SetWater", FleetScorePrivate)
                .Invoke(flooding, new object[] { flooding.SinkingHeight });
        }

        void CheckFleetSinkRow(int index, NavalShip ship, string side)
        {
            Require(KillFeedPart(index, "Attacker").text == side && KillFeedPart(index, "Victim").text == ship.name &&
                KillFeedPart(index, "Weapon").text == "沉没", $"{side} sunk entry identifies {ship.name}");
        }

        void SetLastFleetTickets(int before, bool friendly)
        {
            Require(before > 1, "terminal score fixture has more than one ticket before preparing the last casualty");
            string property = friendly ? nameof(FleetBattle.FriendlyTickets) : nameof(FleetBattle.EnemyTickets);
            typeof(FleetBattle).GetProperty(property, FleetScorePrivate).SetValue(game.GetComponent<FleetBattle>(), 1);
        }

        void CheckFleetScoreOutcome(bool matches, string title)
        {
            var outcome = KillFeedGameplay.parent.Find("沉没结果");
            var reason = outcome.Find("原因").GetComponent<TMP_Text>().text;
            Require(matches && game.IsGameOver && outcome.gameObject.activeInHierarchy && Time.timeScale == 0f &&
                outcome.Find("标题").GetComponent<TMP_Text>().text == title &&
                reason == $"最终积分     己方 {game.FriendlyTickets}     敌方 {game.EnemyTickets}" &&
                !outcome.Find("重新开局").gameObject.activeInHierarchy,
                $"{title} result shows the correct final tickets and no restart command");
            CheckScoreboardRows();
        }

    }
}
