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
        IEnumerator RunGrappleDamage()
        {
            using var preferences = new NavalSettings.IsolatedPreferences();
            NavalSettings.FriendlyFire = false;
            game.StartFleetBattle(1, true);
            type = Ship.Definition.Type;
            Crew.ReadDeviceInput = false;
            var enemy = game.Ships[4];
            var alliedGuns = game.Ships[0];
            var hostileGuns = game.Ships[3];
            var fixture = new Vector3(920f, 0f, -280f);
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                Ship.PlaceAtSea(fixture, 0f);
                enemy.PlaceAtSea(fixture + Vector3.right * 24f, 0f);
                alliedGuns.PlaceAtSea(fixture + Vector3.right * 115f, 0f);
                hostileGuns.PlaceAtSea(fixture + Vector3.left * 95f, 0f);
                Physics.SyncTransforms();
                Require(PlanGrappleCheckGuns(alliedGuns, enemy) && PlanGrappleCheckGuns(hostileGuns, Ship),
                    "both outside companies initially assign guns to their unobstructed opponents");

                foreach (var hull in new[] { Ship.Flooding, enemy.Flooding })
                {
                    hull.StartDrill();
                    Require(hull.ActiveLeaks > 0, "fixture has open repair stations before attaching");
                    hull.SendMessage("SetWater", hull.DryHeight + .25f);
                }
                var anchor = enemy.Rig.LeakOutside[1];
                int hookGun = StarboardGun(Ship);
                Require(LaunchFixtureHook(Ship, hookGun) && Ship.TryAttachGrapple(enemy, hookGun, anchor.position, anchor.forward),
                    "two opposite sloops attach at a reachable hull point");
                Require(!PlanGrappleCheckGuns(alliedGuns, enemy) && !PlanGrappleCheckGuns(hostileGuns, Ship),
                    "outside helms and broadside guns both drop their former boarding targets");
                var defender = enemy.Company.Mates.First(m => m != enemy.Company.Captain);
                foreach (var row in game.Scoreboard)
                    CannonHurtbox(row.Member).enabled = false;
                float ourWater = Ship.Flooding.WaterHeight, theirWater = enemy.Flooding.WaterHeight;
                int ourLeaks = Ship.Flooding.ActiveLeaks, theirLeaks = enemy.Flooding.ActiveLeaks;
                var before = SnapshotCannonPoints();
                double dockingDeadline = Time.timeAsDouble + 16d;
                while (!Ship.BoardingAlongside && Time.timeAsDouble < dockingDeadline) yield return null;
                Require(Ship.BoardingAlongside && enemy.BoardingAlongside, "both hulls are alongside before the outside broadsides");
                yield return GrappleHullShot(alliedGuns, enemy, alliedGuns.Company.Captain);
                yield return GrappleHullShot(hostileGuns, Ship, hostileGuns.Company.Captain);
                Require(Ship.Flooding.ActiveLeaks == ourLeaks && enemy.Flooding.ActiveLeaks == theirLeaks &&
                    Ship.Flooding.WaterHeight == ourWater && enemy.Flooding.WaterHeight == theirWater,
                    "both struck boarding hulls retain their existing breaches and water levels");
                RequireCannonPoints(before, null, 0, null, "outside rounds on both locked hulls");

                // Check both factions and a player casualty through the projectile's normal kill attribution.
                int friendly = game.FriendlyTickets, hostile = game.EnemyTickets;
                int messages = ShownKills();
                var alliedShooter = alliedGuns.Company.Captain;
                var hostileShooter = hostileGuns.Company.Captain;
                defender.transform.position = enemy.Rig.Helm.position + Vector3.up;
                yield return FireAtSailor(alliedGuns, alliedShooter, defender);
                yield return FireAtSailor(hostileGuns, hostileShooter, Crew);
                Require(Crew.RespawnSecondsRemaining > 58f && Crew.RespawnSecondsRemaining <= 60f,
                    "the player's boarding casualty begins a sixty-second wait");
                double respawnAt = Time.timeAsDouble + Crew.RespawnSecondsRemaining;
                Require(Crew.IsDead && defender.Health == 0 && Crew.Score.Deaths == 1 && defender.Score.Deaths == 1 &&
                    game.FriendlyTickets == friendly - 1 && game.EnemyTickets == hostile - 1 &&
                    alliedShooter.Score.Kills == 1 && hostileShooter.Score.Kills == 1 && ShownKills() > messages,
                    "both cannon casualties still generate deaths, kill counts, tickets and the player's kill feed");
                RequireCannonPoints(before, null, 0, null, "outside gunner kills and crew sharing on boarding decks");
                yield return HoldKeys(2, Key.Tab);
                yield return new WaitForEndOfFrame();
                CheckGrappleScoreSkulls(2);
                yield return Photograph("grapple-scoreboard-skulls");

                foreach (var vessel in new[] { Ship, enemy })
                {
                    var hull = vessel.Flooding;
                    float level = hull.WaterHeight;
                    hull.Pump(.5f);
                    int station = Enumerable.Range(0, vessel.Rig.LeakInside.Length).First(hull.IsLeaking);
                    Require(hull.WaterHeight < level && hull.Repair(station), "locked hull permits pumping and repair");
                    // Keep the two live crews afloat during the uninterrupted sixty-second respawn check.
                    for (int i = 0; i < vessel.Rig.LeakInside.Length; i++)
                        if (hull.IsLeaking(i)) hull.Repair(i);
                }
                yield return BattleWait(10.5f);
                yield return new WaitForEndOfFrame();
                Require(Crew.IsDead && defender.Health == 0, "both casualties are still waiting on boarding respawn clocks");
                CheckGrappleScoreSkulls(2);
                Require(Ship.TryDetachGrapple() && !Ship.IsBoarding && !enemy.IsBoarding,
                    "detachment releases both vessels");
                Require(System.Math.Abs(Time.timeAsDouble + Crew.RespawnSecondsRemaining - respawnAt) < .1d,
                    "detachment preserves the existing absolute respawn deadline");
                yield return BattleWait(10.5f);
                yield return new WaitForEndOfFrame();
                Require(Crew.IsDead && defender.Health == 0, "neither boarding casualty uses a ten-second release timer");
                CheckGrappleScoreSkulls(2);
                yield return BattleWait((float)(respawnAt - Time.timeAsDouble) - 1.5f);
                Require(Crew.IsDead && defender.Health == 0, "both original casualties are still down just before sixty seconds");
                yield return BattleWait(2f);
                yield return new WaitForEndOfFrame();
                Require(!Crew.IsDead && defender.Health == CrewHealth.Maximum &&
                    Crew.transform.parent == Ship.transform && defender.transform.parent == enemy.transform,
                    "both casualties respawn aboard their own ships at the original sixty-second deadline");
                Require(OnSloopWeatherDeck(Ship, Crew.transform.localPosition) &&
                    OnSloopWeatherDeck(enemy, defender.transform.localPosition),
                    "the player and the enemy AI both respawn on their own sloop's open deck after boarding");
                CheckGrappleScoreSkulls(0);
                yield return HoldKeys(2);

                // Separate the hulls before reacquiring, so neither can screen the other's firing arc.
                Ship.PlaceAtSea(fixture, 0f);
                enemy.PlaceAtSea(fixture + Vector3.right * 24f, 0f);
                Physics.SyncTransforms();
                Require(PlanGrappleCheckGuns(alliedGuns, enemy) && PlanGrappleCheckGuns(hostileGuns, Ship),
                    "both outside companies can reacquire the released vessels");
                foreach (var row in game.Scoreboard)
                    foreach (var body in row.Member.GetComponentsInChildren<CapsuleCollider>())
                        if (body.isTrigger) body.enabled = false;
                yield return CheckScoredHull(alliedGuns, enemy, alliedShooter, 100, true, true);
                yield return CheckScoredHull(hostileGuns, Ship, hostileShooter, 100, true, true);
                Crew.TakeDamage(CrewHealth.Maximum);
                Require(Crew.IsDead && Crew.RespawnSecondsRemaining > 9f && Crew.RespawnSecondsRemaining <= 10f,
                    "a new casualty after release starts the ordinary ten-second wait");
            }
            game.ReturnToMenu();
            yield return null;
            yield return CheckFleetBoardingLossRespawn();
        }

        IEnumerator CheckFleetBoardingLossRespawn()
        {
            double floodRecovery = 0d;
            foreach (bool boardingLoss in new[] { false, true })
            {
                string cause = boardingLoss ? "boarding defeat" : "flooding";
                game.StartFleetBattle(0, true);
                type = Ship.Definition.Type;
                Crew.ReadDeviceInput = false;
                var home = Ship;
                var enemy = game.Ships[3];
                var ally = game.Ships[1];
                var otherEnemy = game.Ships[4];
                var centre = new Vector3(920f, 0f, -280f);
                using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
                {
                    home.PlaceAtSea(centre, 0f);
                    enemy.PlaceAtSea(centre + Vector3.right * 25f, 180f);
                    ally.PlaceAtSea(centre + Vector3.forward * 170f, 0f);
                    otherEnemy.PlaceAtSea(centre + Vector3.forward * 170f + Vector3.right * 24f, 180f);
                    Physics.SyncTransforms();
                    var distantHook = otherEnemy.Rig.LeakOutside[0];
                    Require(LaunchFixtureHook(ally, 1) && ally.TryAttachGrapple(otherEnemy, 1, distantHook.position, distantHook.forward),
                        $"{cause}: a separate pair remains engaged elsewhere in the six-ship battle");
                    var roster = game.Scoreboard.Where(row => row.Ship == home).ToArray();
                    Require(home.Definition.Type == ShipType.Brigantine && roster.Length == 12 &&
                        roster.Count(row => row.Member == Crew) == 1 && home.Company.LivingCrewCount == 12,
                        $"{cause}: playing aboard the medium brigantine with the player and eleven AI hands alive");
                    int friendly = game.FriendlyTickets, hostile = game.EnemyTickets;
                    if (boardingLoss)
                    {
                        int gun = System.Array.FindIndex(enemy.Rig.Guns, g => enemy.TryAimGrappleAt(System.Array.IndexOf(enemy.Rig.Guns, g), home, out _));
                        Require(gun >= 0 && enemy.TryAimGrappleAt(gun, home, out var angles) &&
                            LoadHook(enemy, gun) && enemy.Fire(gun, angles.x, angles.y),
                            "the navy brigantine fires a loaded regular cannon at the player ship");
                        double contactDeadline = Time.timeAsDouble + 2d;
                        while (enemy.GrappleInFlight && Time.timeAsDouble < contactDeadline) yield return null;
                        Require(home.BoardingOpponent == enemy,
                            "the player ship is the receiving end of the link that will be lost");
                        double dockingDeadline = Time.timeAsDouble + 35d;
                        while (!home.BoardingAlongside && Time.timeAsDouble < dockingDeadline) yield return null;
                        Vector3 landing = default;
                        Require(home.BoardingAlongside && enemy.Company.TryBoardingPassage(out landing),
                            "the two brigantines are alongside with a reachable enemy deck");
                        Fixture(home.transform.InverseTransformPoint(enemy.transform.TransformPoint(landing)));
                        Require(Crew.transform.parent == enemy.transform && Crew.AllegianceShip == home,
                            "the player is standing on the enemy deck before the home crew is wiped out");
                    }
                    var killer = enemy.Company.Mates[0];
                    Crew.TakeWeaponDamage(100, killer, CrewKillWeapon.Cutlass);
                    home.Company.Mates[0].TakeWeaponDamage(100, killer, CrewKillWeapon.Cutlass);
                    yield return BattleWait(1.0f);
                    Require(Crew.IsDead && home.Company.LivingCrewCount == 10 && !home.Flooding.IsSunk &&
                        (boardingLoss ? Crew.RespawnSecondsRemaining > 57f : Crew.RespawnSecondsRemaining <= 9.1f),
                        $"{cause}: player and an AI are already dead before the ship is lost");
                    if (boardingLoss)
                    {
                        foreach (var mate in home.Company.Mates.Where(mate => mate.Health > 0))
                            mate.TakeWeaponDamage(100, killer, CrewKillWeapon.Cutlass);
                        Require(home.Company.LivingCrewCount == 0 && home.IsBoarding && !home.Flooding.IsSunk,
                            "the twelfth loss wipes out the boarding crew before the real tether processes defeat");
                    }
                    else
                    {
                        home.Flooding.StartDrill();
                        Require(home.Flooding.ActiveLeaks > 0, "the flooding control has a real open hull breach");
                        home.Flooding.SendMessage("SetWater", home.Flooding.SinkingHeight - .0001f);
                        Require(!home.Flooding.IsSunk, "the final ingress tick will sink the flooding control");
                    }
                    for (int frame = 0; frame < 5 && !home.Flooding.IsSunk; frame++) yield return null;
                    double sunkAt = Time.timeAsDouble + home.RespawnSecondsRemaining - 10d;
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    var counter = LifeHud.Find("CrewRespawnCountdown/CountdownText").GetComponent<TMP_Text>();
                    counter.ForceMeshUpdate();
                    Require(home.Flooding.IsSunk && !home.IsBoarding && !enemy.IsBoarding && !home.BoardingOpponent &&
                        !enemy.BoardingOpponent && !enemy.Flooding.IsSunk && ally.BoardingOpponent == otherEnemy &&
                        !game.IsGameOver && home.RespawnSecondsRemaining is > 9f and <= 10f &&
                        counter.isActiveAndEnabled && counter.GetParsedText().Contains("母船"),
                        $"{cause}: both ends clear; observer shows '{counter.GetParsedText()}', ship clock {home.RespawnSecondsRemaining:F2}s");
                    Require(Crew.RespawnSecondsRemaining <= home.RespawnSecondsRemaining + .1f &&
                        home.Company.Mates.All(mate => mate.RespawnSecondsRemaining <= home.RespawnSecondsRemaining + .1f) &&
                        roster.All(row => row.Member.Health == 0 && row.Deaths == 1) &&
                        game.FriendlyTickets == friendly - 12 && game.EnemyTickets == hostile,
                        $"{cause}: twelve single deaths; every home sailor can return by the ship's deadline");
                    yield return HoldKeys(2, Key.Tab);
                    yield return new WaitForEndOfFrame();
                    CheckGrappleScoreSkulls(12);
                    if (boardingLoss) yield return Photograph("3v3-player-brigantine-boarding-defeat");
                    yield return BattleWait((float)(sunkAt + 9.55d - Time.timeAsDouble));
                    Require(home.Flooding.IsSunk && roster.All(row => row.Member.Health == 0) && !game.IsGameOver,
                        $"{cause}: the complete roster is still waiting just before the ship deadline");
                    while (Time.timeAsDouble < sunkAt + 11d &&
                        (home.Flooding.IsSunk || roster.Any(row => row.Member.Health == 0))) yield return null;
                    double recovery = Time.timeAsDouble - sunkAt;
                    if (!boardingLoss) floodRecovery = recovery;
                    Require(recovery is >= 9.95d and <= 10.3d && (!boardingLoss || System.Math.Abs(recovery - floodRecovery) <= .15d) &&
                        !home.Flooding.IsSunk && !home.IsBoarding && !home.GrappleInFlight && !Crew.IsDead &&
                        home.Rig.gameObject.activeInHierarchy &&
                        home.Flooding.WaterLevel01 == 0f && Vector2.Distance(HullCentre(home),
                            new Vector2(home.SpawnCentre.x, home.SpawnCentre.z)) < .2f &&
                        home.Company.LivingCrewCount == 12 && roster.All(row => row.Member.isActiveAndEnabled &&
                            row.Member.Health == CrewHealth.Maximum && row.Member.transform.parent == home.transform && row.Deaths == 1) &&
                        ally.BoardingOpponent == otherEnemy && game.FriendlyTickets == friendly - 12 && game.EnemyTickets == hostile,
                        $"{cause}: ship and all twelve sailors return to their berth after {recovery:F2}s (flooding control {floodRecovery:F2}s)");
                    yield return new WaitForEndOfFrame();
                    CheckGrappleScoreSkulls(0);
                    if (boardingLoss) yield return Photograph("3v3-player-brigantine-after-respawn");
                    yield return HoldKeys(2);
                    yield return new WaitForEndOfFrame();
                    Require(!counter.gameObject.activeInHierarchy && Crew.TryStartAtHelm() && Crew.IsAtHelm,
                        $"{cause}: observer countdown disappears and the revived player can retake the helm");
                }
                game.ReturnToMenu();
                yield return null;
            }
        }

        static bool PlanGrappleCheckGuns(NavalShip attacker, NavalShip target)
        {
            var company = attacker.Company;
            company.SendMessage("ChooseFleetTarget");
            company.SendMessage("PrepareGuns", true);
            bool assigned = Enumerable.Range(0, attacker.Rig.Guns.Length).Any(i => company.FleetGunTarget(i) == target);
            // A partially stale helm or gun assignment is a failure, too.
            if (target.IsBoarding) return company.TargetShip == target || assigned;
            return company.TargetShip == target && assigned;
        }

        IEnumerator GrappleHullShot(NavalShip source, NavalShip target, CrewDamageTarget gunner)
        {
            // A manually fired third-party cannon can still hit the exposed outer planking.
            var outside = target.Rig.LeakOutside.OrderBy(p => (source.transform.position - p.position).sqrMagnitude).First();
            int index = Enumerable.Range(0, source.Rig.Guns.Length)
                .Where(i => !source.IsGunSubmerged(i))
                .OrderBy(i => Vector3.Angle(source.Rig.Guns[i].forward, outside.position - source.Rig.Guns[i].position)).First();
            var gun = source.Rig.Guns[index];
            var offset = outside.position - gun.position;
            float travel = (offset.magnitude - NavalShip.ShotSpawnOffset) / NavalShip.ShotSpeed;
            var aim = gun.InverseTransformDirection(offset + Vector3.up * (.5f * NavalShip.ShotDrop * travel * travel));
            float yaw = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Atan2(aim.y, new Vector2(aim.x, aim.z).magnitude) * Mathf.Rad2Deg;
            var feedback = new CannonShotFeedback();
            source.Load(index);
            Require(!source.IsBoarding && gunner.AllegianceShip == source &&
                source.Fire(index, yaw, pitch, gunner, feedback) && !source.IsLoaded(index),
                $"{source.name} fired its own loaded broadside at the locked enemy");
            for (int frame = 0; !feedback.Result.HasValue && frame < 200; frame++) yield return null;
            Require(feedback.Result == CannonShotResult.EnemyShip, "the live cannon round contacts the locked enemy");
        }

        void CheckGrappleScoreSkulls(int expectedCount)
        {
            int count = 0;
            foreach (bool friendly in new[] { true, false })
            {
                var team = ScoreboardPanel.Find(friendly ? "Scoreboard/Friendly" : "Scoreboard/Enemy");
                int index = 0;
                foreach (var entry in game.Scoreboard.Where(s => s.Ship.IsPirate == friendly))
                {
                    var row = team.Find("Sailor" + (++index));
                    var icon = row.Find("RespawnSkull").GetComponent<RawImage>();
                    var label = row.Find("Name").GetComponent<TMP_Text>();
                    bool dead = entry.Member.Health == 0;
                    Require(icon.isActiveAndEnabled == dead && (label.margin.x > 0) == dead && label.text == entry.Name,
                        $"{entry.Name} scoreboard marker reflects current life");
                    if (!dead) continue;
                    count++;
                    label.ForceMeshUpdate();
                    var first = label.textInfo.characterInfo[0];
                    float firstX = label.transform.TransformPoint(first.bottomLeft).x;
                    Vector3[] corners = new Vector3[4];
                    icon.rectTransform.GetWorldCorners(corners);
                    Require(icon.texture && icon.texture.name == "ScoreboardSkull" && corners[2].x <= firstX &&
                        !label.isTextTruncated, $"{entry.Name} skull is a real graphic preceding the readable name");
                }
            }
            Require(count == expectedCount, $"scoreboard displays {expectedCount} current casualty icons");
        }
    }
}
