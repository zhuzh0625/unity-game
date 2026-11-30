using System.Collections;
using System.Linq;
using UnityEngine;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator RunGrappleCrew()
        {
            type = ShipType.Sloop;
            game.StartFleetBattle(1, false);
            Crew.ReadDeviceInput = false;
            var defender = game.Ships[4];
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                var sea = new Vector3(920f, 0f, -280f);
                Ship.PlaceAtSea(sea, 0f);
                defender.PlaceAtSea(sea + Vector3.right * 15f, 0f);
                int swivel = System.Array.FindIndex(Ship.Rig.SwivelGuns,
                    gun => Ship.transform.InverseTransformPoint(gun.Pivot.position).x > 0f);
                var hook = defender.Rig.LeakOutside[1];
                var attacker = Ship.Company.Mates[0];
                var victim = defender.Company.Mates[0];
                var predead = Ship.Company.Mates[1];
                var fresh = defender.Company.Mates[1];
                predead.TakeDamage(predead.Health);
                Require(predead.RespawnSecondsRemaining > 9f && predead.RespawnSecondsRemaining <= 10f,
                    "a sailor down before boarding starts on the normal ten-second timer");
                foreach (var mate in Ship.Company.Mates) mate.enabled = mate == attacker || mate == predead;
                foreach (var mate in defender.Company.Mates) mate.enabled = mate == victim || mate == fresh;
                foreach (var mate in Ship.Company.Mates.Concat(defender.Company.Mates))
                    if (!mate.enabled) CannonHurtbox(mate).enabled = false;
                Physics.SyncTransforms();
                Require(swivel >= 0 && Ship.TryAttachGrapple(defender, swivel, hook.position, hook.forward),
                    "crew exercise attaches the actual two sloop companies");
                fresh.TakeDamage(fresh.Health);
                Require(predead.RespawnSecondsRemaining > 59.9f && fresh.RespawnSecondsRemaining > 59.9f &&
                    Ship.Company.LivingCrewCount == Ship.Company.Capacity - 1 &&
                    defender.Company.LivingCrewCount == defender.Company.Capacity - 1,
                    "boarding resets the old timer, starts a fresh sixty-second timer and counts the original crews");
                for (int i = 0; i < 600 && !Ship.BoardingAlongside; i++) yield return null;
                Vector3 launch = default, landing = default;
                Require(Ship.Company.TryBoardingPassage(out launch) && defender.Company.TryBoardingPassage(out landing),
                    "both ends of the crossing resolve to the walkable weather deck");
                // One active attacker, one stationary target. All other live sailors stay registered to their berths.
                attacker.transform.localPosition = launch;
                victim.transform.localPosition = defender.Company.DeckPaths.ClosestFoot(landing + Vector3.forward * 1.5f);
                Physics.SyncTransforms();
                Ship.Company.enabled = true;
                bool shot = false, crossed = false, bladeHit = false;
                double stop = Time.timeAsDouble + 26f;
                while (Time.timeAsDouble < stop && !bladeHit)
                {
                    yield return null;
                    crossed |= attacker.CurrentDeck == defender;
                    shot |= !attacker.BoardingPistolLoaded && victim.Health <= CrewHealth.Maximum - CrewPlayer.PistolDamage;
                    bladeHit |= shot && victim.Health <= CrewHealth.Maximum - CrewPlayer.PistolDamage - CrewPlayer.CutlassDamage;
                }
                Require(shot && crossed && bladeHit && attacker.AllegianceShip == Ship && attacker.Score.Ship == Ship,
                    $"AI boarded, fired its pistol and landed a cutlass strike while retaining its original score row " +
                    $"(shot={shot}, crossed={crossed}, blade={bladeHit}, HP={victim.Health}, foot={attacker.transform.localPosition:F2})");
                Ship.Company.enabled = false;
                Fixture(launch);
                yield return null;
                Crew.ReadDeviceInput = true;
                var key = TowardKey(defender.transform.TransformPoint(landing) - Crew.transform.position);
                for (int i = 0; i < 150 && Crew.transform.parent != defender.transform; i++) yield return HoldKeys(1, key);
                yield return HoldKeys(1);
                Crew.ReadDeviceInput = false;
                Require(Crew.transform.parent == defender.transform && Crew.AllegianceShip == Ship && !Crew.IsSwimming,
                    "normal movement takes the player across the gap onto the opposing deck and retains allegiance");
                var hookFoot = defender.Company.HookWork.position - defender.transform.up;
                Fixture(Ship.transform.InverseTransformPoint(hookFoot));
                var beforeUnhook = SnapshotCannonPoints();
                Enter("钩爪");
                Crew.Tick(default, 4f);
                Require(Crew.HoldProgress > .39f && Ship.IsBoarding, "first unhook attempt is still in progress at four seconds");
                Leave();
                Require(Crew.HoldProgress == 0f && Ship.IsBoarding, "interrupting unhooking clears the work clock");
                RequireCannonPoints(beforeUnhook, null, 0, null, "interrupted player unhook gives no points");
                Enter("钩爪");
                Crew.Tick(default, 9.7f);
                for (int i = 0; i < 3; i++) Tick();
                var animation = Crew.GetComponentInChildren<Animation>();
                Require(Ship.IsBoarding && Crew.HoldProgress > .96f && IsPose(animation, "Repair"),
                    "the hammer repair animation is visible before the ten-second unhook completes");
                Crew.Tick(default, .30f);
                Require(!Ship.IsBoarding && !defender.IsBoarding && Crew.StationName.Length == 0 &&
                    attacker.CurrentDeck == Ship && Crew.transform.parent == defender.transform,
                    "completed unhook releases both ships, returns AI to stations and preserves the player's occupied deck");
                Require(!defender.TryDetachGrapple(Crew), "repeating a completed player unhook cannot detach again");
                RequireCannonPoints(beforeUnhook, Crew, 100, null, "only the actual player earns the unhook award once");
                Require(predead.RespawnSecondsRemaining > 10f && fresh.RespawnSecondsRemaining > 10f,
                    "detaching preserves the remaining boarding timers for both casualties");

                Crew.TakeDamage(Crew.Health);
                Require(Crew.IsDead && Crew.RespawnSecondsRemaining <= 10f &&
                    Ship.TryAttachGrapple(defender, swivel, hook.position, hook.forward) && Crew.RespawnSecondsRemaining > 59.9f,
                    "a player who died on another deck also restarts at sixty seconds when their mother ship is hooked");
                yield return BattleWait(59f);
                Require(Crew.IsDead && Crew.RespawnSecondsRemaining > 0f, "the player remains down through the 59th second");
                yield return BattleWait(1.5f);
                Require(!Crew.IsDead && Crew.transform.parent == Ship.transform && Crew.Health == CrewHealth.Maximum,
                    "the sixty-second boarding respawn returns the player to their mother ship");
                var beforeRelease = SnapshotCannonPoints();
                Require(Ship.TryDetachGrapple(), "the controller can release an attached pair without a sailor");
                RequireCannonPoints(beforeRelease, null, 0, null, "controller-initiated release gives no unhook points");
            }
            game.ReturnToMenu();
            yield return null;
            yield return CheckMixedBoardingCrew();
            yield return CheckOutnumberedAIUnhooks();
        }

        IEnumerator CheckOutnumberedAIUnhooks()
        {
            type = ShipType.Sloop;
            game.StartFleetBattle(1, false);
            Crew.ReadDeviceInput = false;
            var defender = game.Ships[4];
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                var sea = new Vector3(920f, 0f, -280f);
                Ship.PlaceAtSea(sea, 0f);
                defender.PlaceAtSea(sea + Vector3.right * 15f, 0f);
                int swivel = System.Array.FindIndex(Ship.Rig.SwivelGuns,
                    gun => Ship.transform.InverseTransformPoint(gun.Pivot.position).x > 0f);
                var hit = defender.Rig.LeakOutside[1];
                Physics.SyncTransforms();
                Require(swivel >= 0 && Ship.TryAttachGrapple(defender, swivel, hit.position, hit.forward),
                    "the outnumbered defender exercise starts with both ships attached");
                var survivor = defender.Company.Mates.First(mate => mate.Duty == CrewDuty.DamageControl);
                foreach (var mate in defender.Company.Mates)
                    if (mate != survivor) mate.TakeDamage(mate.Health);
                Vector3 berth = survivor.transform.localPosition;
                defender.Company.enabled = true;
                double deadline = Time.timeAsDouble + 25f;
                while (Time.timeAsDouble < deadline && !(survivor.Job == CrewPlayer.Role.Unhook && survivor.AtPost))
                    yield return null;
                Require(defender.Company.LivingCrewCount == 1 && survivor.CurrentDeck == defender &&
                    survivor.Job == CrewPlayer.Role.Unhook && survivor.AtPost &&
                    Vector3.Distance(berth, survivor.transform.localPosition) > .8f &&
                    Vector3.Distance(survivor.CombatFoot + defender.transform.up, defender.Company.HookWork.position) < .05f,
                    "the surviving AI chose to unhook and walked from its berth to the hook on its own ship");
                double arrived = Time.timeAsDouble;
                var beforeUnhook = SnapshotCannonPoints();
                bool bothLocked = true, hammering = false;
                var anim = survivor.GetComponentInChildren<Animation>();
                while (Ship.IsBoarding && Time.timeAsDouble - arrived < ShipCompany.UnhookSeconds + .3f)
                {
                    yield return null;
                    double elapsed = Time.timeAsDouble - arrived;
                    if (elapsed < ShipCompany.UnhookSeconds - .001f)
                        bothLocked &= Ship.IsBoarding && defender.IsBoarding;
                    hammering |= IsPose(anim, "Repair");
                }
                double duration = Time.timeAsDouble - arrived;
                Require(bothLocked && hammering && !Ship.IsBoarding && !defender.IsBoarding &&
                    duration >= ShipCompany.UnhookSeconds - .001f && duration <= ShipCompany.UnhookSeconds + Step + .001f,
                    $"AI performed the repair animation for {duration:F2}s before both ships unlocked");
                Require(!defender.TryDetachGrapple(survivor), "repeating the AI unhook cannot detach again");
                RequireCannonPoints(beforeUnhook, survivor, 100, null, "only the working AI earns the unhook award once");
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator CheckMixedBoardingCrew()
        {
            type = ShipType.Brigantine;
            game.StartFleetBattle(0, true);
            Crew.ReadDeviceInput = false;
            var defender = game.Ships[4];
            var sea = new Vector3(920f, 0f, -280f);
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                Ship.PlaceAtSea(sea, 0f);
                defender.PlaceAtSea(sea + Vector3.right * 16f, 180f);
                var attacker = Ship.Company.Mates.First(mate => mate.Duty == CrewDuty.Gunner &&
                    mate.transform.localPosition.y < Ship.Definition.Data.mainDeck - .7f);
                Vector3 berth = attacker.transform.localPosition;
                foreach (var mate in Ship.Company.Mates)
                    mate.enabled = mate == attacker || mate.Duty == CrewDuty.DamageControl;

                Physics.SyncTransforms();
                var water = Ship.Flooding;
                water.StartDrill();
                water.SendMessage("SetWater", water.DryHeight + .22f);
                float level = water.WaterHeight;
                int leaks = water.ActiveLeaks;
                int swivel = System.Array.FindIndex(Ship.Rig.SwivelGuns,
                    gun => Ship.transform.InverseTransformPoint(gun.Pivot.position).x > 0f);
                var hit = defender.Rig.LeakOutside[0];
                Require(leaks > 0 && swivel >= 0 && Ship.TryAttachGrapple(defender, swivel, hit.position, hit.forward),
                    "opposite-heading mixed hulls attach with real damage aboard the brigantine");
                Ship.Company.enabled = true;
                bool boarded = false, pumped = false, repaired = false, armed = false;
                double deadline = Time.timeAsDouble + 45f;
                while (Time.timeAsDouble < deadline && !(boarded && pumped && repaired && armed))
                {
                    yield return null;
                    pumped |= water.WaterHeight < level - .01f;
                    repaired |= water.ActiveLeaks < leaks;
                    if (attacker.CurrentDeck != defender) continue;
                    if (!boarded)
                    {
                        boarded = true;
                        Vector3 focus = attacker.CombatFoot + Vector3.up * 1.1f;
                        yield return WreckPhoto("mixed-boarding-action", focus + Ship.transform.right * 3.5f +
                            Vector3.up * 6.2f - Ship.transform.forward * 8.5f, focus);
                    }
                    armed |= !attacker.BoardingPistolLoaded;
                }
                Require(boarded && armed && attacker.AllegianceShip == Ship,
                    $"brigantine gunner climbed from its original lower berth {berth:F2} and fought aboard the sloop " +
                    $"(boarded={boarded}, fired={armed}, deck={attacker.CurrentDeck.name}, foot={attacker.transform.localPosition:F2})");
                Require(pumped && repaired && Ship.IsBoarding, "AI kept pumping and repairing existing damage throughout the boarding fight");
                Ship.TryDetachGrapple();
            }
            game.ReturnToMenu();
            yield return null;
        }
    }
}
