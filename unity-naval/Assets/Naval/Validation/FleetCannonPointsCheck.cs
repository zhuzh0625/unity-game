using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckCannonPoints()
        {
            using var preferences = new NavalSettings.IsolatedPreferences();
            game.StartFleetBattle(1, true);
            Crew.ReadDeviceInput = false;
            foreach (var vessel in game.Ships)
            {
                vessel.enabled = vessel.Company.enabled = vessel.Flooding.enabled = false;
                // Isolate hull results from additional splash kills in these six-ship fixtures.
                foreach (var sailor in vessel.ScoringCrew) CannonHurtbox(sailor.Member).enabled = false;
            }
            Physics.SyncTransforms();
            var ally = game.Ships.First(vessel => vessel.IsPirate && vessel != Ship);
            var enemy = game.Ships.First(vessel => !vessel.IsPirate && vessel.Definition.Type == ShipType.Sloop);
            var gunner = Ship.Company.Mates[0];
            yield return CheckScoredHull(Ship, enemy, gunner, 100, true, true);
            yield return CheckScoredHull(Ship, enemy, Crew, 100, true, true);
            yield return CheckScoredHull(Ship, enemy, null, 0, false, true);
            NavalSettings.FriendlyFire = false;
            yield return CheckScoredHull(Ship, ally, gunner, -100, false, false);
            NavalSettings.FriendlyFire = true;
            yield return CheckScoredHull(Ship, ally, gunner, -100, false, true);
            yield return CheckScoredHull(game.Navy, enemy, Crew, 100, false, true);

            var before = SnapshotCannonPoints();
            var openSea = new Vector3(3000f, 1f, 3000f);
            yield return CannonShot(Ship, openSea, Vector3.down, gunner);
            RequireCannonPoints(before, gunner, -20, null, "water miss");

            var bank = game.GetComponent<NavalWorld>().Islands[0].Surface;
            var approach = new Vector3(bank.transform.position.x, 2f, bank.bounds.min.z - 6f);
            Require(bank.Raycast(new Ray(approach, Vector3.forward), out var stone, bank.bounds.size.z + 10f),
                "found the island's cannon-height bank for miss scoring");
            before = SnapshotCannonPoints();
            var round = new GameObject("Scored round at island muzzle").AddComponent<RoundShot>();
            var muzzle = stone.point - Vector3.forward * .55f;
            round.transform.position = muzzle + Vector3.forward * NavalShip.ShotSpawnOffset;
            round.Launch(Ship, Vector3.forward * NavalShip.ShotSpeed, gunner, muzzle);
            // Launch can finish synchronously. A scheduled Update before deferred destruction cannot score it twice.
            round.SendMessage("Update");
            yield return null;
            Require(!round, "island consumed the round at launch");
            RequireCannonPoints(before, gunner, -20, null, "island muzzle miss exactly once");

            Ship.transform.position = openSea + Vector3.up * 100f;
            Physics.SyncTransforms();
            before = SnapshotCannonPoints();
            Require(Ship.TryLoad(0, CannonAmmo.Powder, Crew) && !Ship.TryLoad(0, CannonAmmo.Powder, Crew) &&
                Ship.TryLoad(0, CannonAmmo.Round, Crew) && !Ship.TryLoad(0, CannonAmmo.Round, Crew),
                "powder and round each complete once on the actual gun");
            RequireCannonPoints(before, Crew, 40, null, "two completed insertions before the range miss");
            before = SnapshotCannonPoints();
            Require(Ship.Fire(0, 0f, 6f, Crew), "player fired the loaded ship gun above clear water");
            var fired = FindFirstObjectByType<RoundShot>();
            Require(fired, "the loaded gun launched a live projectile");
            for (int i = 0; fired && i < 100; i++) yield return null;
            Require(!fired, "projectile retired at horizontal range");
            RequireCannonPoints(before, Crew, -20, null, "range miss from actual Fire");

            yield return CheckDirectCrewCannonPoints(enemy);
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator CheckScoredHull(NavalShip source, NavalShip target, CrewDamageTarget gunner, int points,
            bool share, bool damagesHull)
        {
            var before = SnapshotCannonPoints();
            int hits = source.HitsLanded;
            var anchor = target.Rig.LeakOutside[0];
            yield return CannonShot(source, anchor.position + anchor.forward * .9f, -anchor.forward, gunner);
            Require(source.HitsLanded == hits + (damagesHull ? 1 : 0),
                $"{source.name} hull contact on {target.name} registers damage={damagesHull}");
            RequireCannonPoints(before, gunner, points, share ? source : null,
                $"{source.name} fired by {gunner?.name} at {target.name}; friendly fire {NavalSettings.FriendlyFire}");
        }

        IEnumerator CheckDirectCrewCannonPoints(NavalShip enemy)
        {
            var defender = enemy.Company.Mates.First(mate => mate != enemy.Company.Captain);
            defender.transform.position = enemy.Rig.Helm.position + Vector3.up;
            var before = SnapshotCannonPoints();
            yield return FireAtSailor(Ship, Crew, defender);
            Require(defender.Health == 0, "a direct deck hit killed the defending sailor");
            RequireCannonPoints(before, Crew, 200, Ship, "deck hit plus enemy kill by the captain");

            Crew.SendMessage("EnterSea");
            Require(Crew.IsSwimming && !Crew.GetComponentInParent<NavalShip>(), "live player detached into open water");
            before = SnapshotCannonPoints();
            yield return FireAtSailor(enemy, enemy.Company.Captain, Crew);
            Require(Crew.IsDead, "the direct swimmer hit killed the player");
            RequireCannonPoints(before, enemy.Company.Captain, 100, null, "swimmer kill without hull or miss points");
        }

        IEnumerator FireAtSailor(NavalShip source, CrewDamageTarget gunner, CrewDamageTarget target)
        {
            var body = target.GetComponentsInChildren<CapsuleCollider>().First(candidate => candidate.isTrigger);
            body.enabled = true;
            Physics.SyncTransforms();
            var origin = body.bounds.center + Vector3.up * (body.bounds.extents.y + .2f);
            yield return CannonShot(source, origin, Vector3.down, gunner);
        }

        Dictionary<SailorScore, int> SnapshotCannonPoints() =>
            game.Ships.SelectMany(vessel => vessel.ScoringCrew).ToDictionary(entry => entry, entry => entry.Points);

        void RequireCannonPoints(Dictionary<SailorScore, int> before, CrewDamageTarget gunner, int gunnerDelta,
            NavalShip sharingShip, string label)
        {
            foreach (var pair in before)
            {
                var sailor = pair.Key;
                int expected = 0;
                if (sailor.Member == gunner) expected = gunnerDelta;
                else if (sailor.Ship == sharingShip)
                    expected = sailor.Member == sharingShip.Company.Captain ? 20 : 10;
                int actual = sailor.Points - pair.Value;
                if (actual != expected)
                    throw new InvalidOperationException($"{label}: {sailor.Ship.name}/{sailor.Member.name} delta {actual}, expected {expected}");
            }
            Require(true, $"{label}: verified individual deltas for {before.Count} sailors");
        }
    }
}
