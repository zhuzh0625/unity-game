using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        public static void BeginFleetEngagement(NavalGame session, string directory)
        {
            var check = session.gameObject.AddComponent<FleetCheck>();
            check.StartCheck(session, directory, "fleet-engagement-check", "Fleet broadside engagement",
                check.RunFleetEngagement());
        }

        IEnumerator RunFleetEngagement()
        {
            yield return null;
            Time.captureDeltaTime = .1f;
            var rejectedOpenings = new List<string>();
            foreach (var choice in new[] { ShipType.Brigantine, ShipType.Sloop })
            {
                type = choice;
                yield return CheckFleetEngagement(590f, longRange: true, rejectedOpenings);
                yield return CheckFleetEngagement(145f, longRange: false, rejectedOpenings);
            }
            Require(rejectedOpenings.Count == 0, rejectedOpenings.Count == 0
                ? "both ship types opened a broadside at the long engagement band"
                : string.Join(" | ", rejectedOpenings));
            yield return CheckFleetEngagementBoundary();
            yield return CheckSplitFleetFire(false);
            yield return CheckSplitFleetFire(true);
        }

        IEnumerator CheckSplitFleetFire(bool oppositeSides)
        {
            game.StartFleetBattle(0, true);
            Crew.ReadDeviceInput = false;
            var attacker = Ship;
            var company = attacker.Company;
            var first = game.Ships[3];
            var second = game.Ships[4];
            var origin = new Vector3(920f, 0f, -280f);
            string layout = oppositeSides ? "both broadsides" : "same broadside";
            using (new AcceptanceCompanyFixture(game.Ships.Where(v => v != attacker).ToArray()))
            {
                attacker.PlaceAtSea(origin, 0f);
                // Put the sloop's repairable middle planking opposite several guns. Bow and stern
                // planking can register a physical hit without a damage-control site nearby.
                first.PlaceAtSea(origin + new Vector3(95f, 0f, -21f), 180f);
                second.PlaceAtSea(origin + new Vector3(oppositeSides ? -110f : 110f, 0f, 3f), 180f);
                Physics.SyncTransforms();

                if (oppositeSides)
                {
                    // The player's helm keeps the hull fixed. Only one AI hand can leave its berth.
                    var hand = company.Mates.First(m => m.Duty == CrewDuty.Gunner);
                    var relief = company.Mates.Where(m => m != hand).ToArray();
                    int ready = CompanySideGuns(attacker, -1).First();
                    foreach (var mate in relief) mate.enabled = false;
                    attacker.Load(ready);
                    try
                    {
                        for (int f = 0; f < 180 && company.ShotsFired == 0; f++) yield return null;
                        Require(company.ShotsFired == 1 && company.ShotsFiredByGun(ready) == 1 &&
                            company.TargetShip == first && company.FleetGunTarget(ready) == second,
                            "a lone gunner fired the already loaded port gun at the secondary opponent before loading any empty gun");
                    }
                    finally { foreach (var mate in relief) mate.enabled = true; }
                }

                CrewMate gunnerA = null, gunnerB = null;
                for (int f = 0; f < 250 && (!gunnerA || !gunnerB); f++)
                {
                    yield return null;
                    gunnerA = StaffedFleetGun(company, attacker, first);
                    gunnerB = StaffedFleetGun(company, attacker, second);
                }
                Require(gunnerA && gunnerB, $"{layout}: two AI hands reached separate guns assigned to different opponents");
                int a = gunnerA.JobIndex, b = gunnerB.JobIndex;
                int[] firstBattery = CompanySideGuns(attacker, 1);
                int[] secondBattery = CompanySideGuns(attacker, oppositeSides ? -1 : 1);
                Require(firstBattery.Contains(a) && secondBattery.Contains(b) && a != b,
                    $"{layout}: correct battery assignments at guns {a} and {b}");
                int shotsA = company.ShotsFiredByGun(a), shotsB = company.ShotsFiredByGun(b);
                attacker.Load(a);
                attacker.Load(b);
                yield return null;
                Require(company.ShotsFiredByGun(a) == shotsA + 1 && company.ShotsFiredByGun(b) == shotsB + 1,
                    $"{layout}: both occupied guns independently launched in the same frame");
                for (int f = 0; f < 80 && (first.Flooding.ActiveLeaks == 0 || second.Flooding.ActiveLeaks == 0); f++)
                    yield return null;
                Require(first.Flooding.ActiveLeaks > 0 && second.Flooding.ActiveLeaks > 0 && attacker.HitsLanded >= 2,
                    $"{layout}: real rounds from the only active company breached both hulls, leaks={first.Flooding.ActiveLeaks}/{second.Flooding.ActiveLeaks}, physical hits={attacker.HitsLanded}, launches={company.ShotsFired}");

                if (!oppositeSides)
                {
                    var guns = Enumerable.Range(0, attacker.Rig.Guns.Length).ToArray();
                    second.PlaceAtSea(origin + new Vector3(600f, 0f, 23f), 180f);
                    for (int f = 0; f < 6; f++) yield return null;
                    Require(company.FleetGunTarget(b) == first && !guns.Any(g => company.FleetGunTarget(g) == second),
                        "a gun whose opponent left the 500m range reacquired the other target in its own arc");

                    // Freeze the hands between volleys while the same company's target planner keeps running.
                    foreach (var mate in company.Mates) mate.enabled = false;
                    try
                    {
                        second.PlaceAtSea(origin + new Vector3(110f, 0f, 3f), 180f);
                        for (int f = 0; f < 6; f++) yield return null;
                        var pair = firstBattery.Where(g => company.FleetGunTarget(g) == first).Take(2).ToArray();
                        Require(pair.Length == 2 && !guns.Any(attacker.IsLoaded),
                            "two empty guns on the same broadside currently share one opponent while every gun is unloaded");
                        foreach (int gun in pair) attacker.Load(gun);
                        for (int f = 0; f < 6; f++) yield return null;
                        Require(pair.All(attacker.IsLoaded) && pair.Any(g => company.FleetGunTarget(g) == first) &&
                            pair.Any(g => company.FleetGunTarget(g) == second) && pair.All(g => company.TryAim(g, out _)),
                            $"the only two loaded guns {pair[0]}/{pair[1]} now cover both hittable opponents before empty guns take targets");
                    }
                    finally { foreach (var mate in company.Mates) mate.enabled = true; }
                }
            }
            game.ReturnToMenu();
            yield return null;
        }

        static CrewMate StaffedFleetGun(ShipCompany company, NavalShip attacker, NavalShip target) =>
            company.Mates.FirstOrDefault(m => m.Job == CrewPlayer.Role.Gun && m.AtPost &&
                !attacker.IsLoaded(m.JobIndex) && company.FleetGunTarget(m.JobIndex) == target &&
                company.TryAim(m.JobIndex, out _));

        IEnumerator CheckFleetEngagement(float startingRange, bool longRange, List<string> rejectedOpenings)
        {
            Require(game.IsInMenu, "fleet engagement starts in the main menu");
            game.StartFleetBattle(0, true);
            NavalShip target = Ship;
            NavalShip attacker = game.Ships[type == ShipType.Brigantine ? 3 : 4];
            var company = attacker.Company;
            Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(game.Ships.Where(vessel => vessel != attacker).ToArray()))
            {
                // Keep only the encounter pair in the lane. Neither ship starts aimed across its beam.
                var origin = new Vector3(920f, 0f, -280f);
                foreach (var other in game.Ships.Where(vessel => vessel != attacker && vessel != target))
                    other.PlaceAtSea(other.SpawnCentre + Vector3.left * 900f, other.IsPirate ? 0f : 180f);
                attacker.PlaceAtSea(origin, 0f);
                target.PlaceAtSea(origin + Vector3.forward * startingRange, 180f);
                target.SetSailStep(1);
                Physics.SyncTransforms();

                Require(attacker.Definition.Type == type && attacker.Anchored && company.enabled &&
                    company.Captain is CrewMate && company.ShotsFired == 0 &&
                    Mathf.Abs(EngagementAngle(attacker, target)) < .01f &&
                    Vector2.Distance(HullCentre(attacker), HullCentre(target)) > startingRange - .05f,
                    $"engagement begins head-on at {startingRange:F0}m with a real AI captain and a moving unarmed opponent");
                yield return WatchFleetEngagement(attacker, target, startingRange, longRange, rejectedOpenings);
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator WatchFleetEngagement(NavalShip attacker, NavalShip target, float startingRange, bool longRange,
            List<string> rejectedOpenings)
        {
            var company = attacker.Company;
            var captain = (CrewMate)company.Captain;
            var sideGuns = Enumerable.Range(0, attacker.Rig.Guns.Length)
                .Where(i => Mathf.Abs(attacker.Definition.Data.guns[i].forward.x) > .75f).ToArray();
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var projectileSource = typeof(RoundShot).GetField("source", privateInstance);
            var projectileGunner = typeof(RoundShot).GetField("gunner", privateInstance);
            float firstRudder = float.NaN, firstTraverse = float.NaN;
            float range = startingRange, maxOutsideAngle = 0f, angleBy460 = 0f;
            float broadsideRange = float.NaN, broadsideAngle = 0f, muzzleRange = 0f;
            int firedIndex = -1, firedSide = 0;
            bool underwayOutside = false, helmManned = false, validRound = false;
            int shotsOutside = 0;
            double began = Time.timeAsDouble;
            while (Time.timeAsDouble - began < 85d && firedIndex < 0)
            {
                yield return null;
                range = Vector2.Distance(HullCentre(attacker), HullCentre(target));
                float angle = EngagementAngle(attacker, target);
                bool steering = captain.Job == CrewPlayer.Role.Helm && captain.AtPost;
                helmManned |= steering;
                if (range > 520f)
                {
                    underwayOutside |= range > 540f && steering && attacker.Speed > .6f &&
                        target.Speed > .2f && range < startingRange - 15f;
                    maxOutsideAngle = Mathf.Max(maxOutsideAngle, Mathf.Abs(angle));
                    shotsOutside = Mathf.Max(shotsOutside, company.ShotsFired);
                }
                if (steering && Mathf.Abs(attacker.Rudder) >= .28f && float.IsNaN(firstRudder))
                    firstRudder = range;
                if (range >= 459f && range <= 500f)
                    angleBy460 = Mathf.Max(angleBy460, Mathf.Abs(angle));
                if (float.IsNaN(firstTraverse) && range <= 515f &&
                    sideGuns.Any(gun => company.TryAim(gun, out _)))
                    firstTraverse = range;

                if (company.TargetShip != target || company.ShotsFired == 0) continue;
                int firedInBattery = Array.FindIndex(sideGuns, gun => company.ShotsFiredByGun(gun) > 0);
                if (firedInBattery < 0) continue;
                firedIndex = sideGuns[firedInBattery];
                var gunPosition = attacker.Rig.Guns[firedIndex].position;
                muzzleRange = Vector2.Distance(new Vector2(gunPosition.x, gunPosition.z), HullCentre(target));
                broadsideRange = range;
                broadsideAngle = Mathf.Abs(angle);
                firedSide = company.LastShotSide;
                validRound = FindObjectsByType<RoundShot>(FindObjectsSortMode.None).Any(round =>
                    projectileSource.GetValue(round) is NavalShip source && source == attacker &&
                    projectileGunner.GetValue(round) is CrewMate gunner &&
                    company.Mates.Contains(gunner) && gunner.Job == CrewPlayer.Role.Gun &&
                    sideGuns.Contains(gunner.JobIndex));
            }

            string launch = firedIndex >= 0 ? attacker.Rig.Guns[firedIndex].name : "none";
            string evidence = $"start={startingRange:F0}m rudder={firstRudder:F1}m " +
                $"heading offset by 460m={angleBy460:F1}° first traverse={firstTraverse:F1}m " +
                $"gun={launch} side={firedSide} broadside={broadsideRange:F1}m " +
                $"muzzle-to-target centre={muzzleRange:F1}m heading offset={broadsideAngle:F1}° " +
                $"AI projectile={validRound} last range={range:F1}m";
            Note("MEASURE " + type + " " + evidence);
            if (longRange)
            {
                Require(underwayOutside && maxOutsideAngle < 6f && shotsOutside == 0,
                    $"AI sailed bow-first beyond 540m and did not shoot above 520m, heading offset at most {maxOutsideAngle:F1}°");
                bool turnedAtRange = firstRudder >= 485f && firstRudder <= 505f && angleBy460 >= 45f;
                bool shotAtRange = firstTraverse >= 375f && broadsideRange >= 375f &&
                    firstTraverse <= 505f && broadsideRange <= 505f;
                if (turnedAtRange && shotAtRange)
                    Require(true, "AI turned at the range boundary and brought a conventional side gun to bear: " + evidence);
                else
                    rejectedOpenings.Add(type + " missed the early broadside band: " + evidence);
            }
            else Require(broadsideRange > 55f && broadsideRange < startingRange,
                $"AI still brought a broadside to bear in the separate close-range approach: {evidence}");

            Require(helmManned && company.TargetShip == target && firedIndex >= 0 && validRound &&
                firedSide != 0 && broadsideAngle > 48f && !target.Flooding.IsSunk,
                $"actual captain manoeuvre and AI gunner fired from the ship's beam: {evidence}");
            if (longRange)
            {
                int previousHits = attacker.HitsLanded;
                double firedAt = Time.timeAsDouble;
                while (attacker.HitsLanded == previousHits && Time.timeAsDouble - firedAt < 8.5d)
                    yield return null;
                Note($"MEASURE {type} scored {attacker.HitsLanded - previousHits} physical hull impacts after opening, " +
                    $"within {Time.timeAsDouble - firedAt:F1}s");
            }
        }

        static float EngagementAngle(NavalShip attacker, NavalShip target)
        {
            Vector2 delta = HullCentre(target) - HullCentre(attacker);
            float bearing = Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg;
            return Mathf.DeltaAngle(attacker.Course, bearing);
        }

        IEnumerator CheckFleetEngagementBoundary()
        {
            type = ShipType.Brigantine;
            game.StartFleetBattle(0, true);
            var target = Ship;
            var attacker = game.Ships[3];
            var company = attacker.Company;
            var captain = (CrewMate)company.Captain;
            Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(game.Ships.Where(vessel => vessel != attacker).ToArray()))
            {
                foreach (var other in game.Ships.Where(vessel => vessel != attacker && vessel != target))
                    other.PlaceAtSea(other.SpawnCentre + Vector3.left * 900f, other.IsPirate ? 0f : 180f);
                attacker.PlaceAtSea(new Vector3(920f, 0f, -280f), 0f);
                // Put the actual target off the port bow from the first frame and let the captain find its own firing angle.
                PlaceEngagementBoundaryTarget(attacker, target, new Vector2(-.08f, 1f).normalized, 490f);
                var portGuns = Enumerable.Range(0, attacker.Rig.Guns.Length)
                    .Where(gun => attacker.Definition.Data.guns[gun].forward.x < -.75f).ToArray();
                int fired = -1;
                for (int frame = 0; frame < 350 && fired < 0; frame++)
                {
                    yield return null;
                    fired = Array.FindIndex(portGuns, gun => company.ShotsFiredByGun(gun) > 0);
                }
                Require(fired >= 0 && company.TargetShip == target && company.LastShotSide < 0 &&
                    captain.Job == CrewPlayer.Role.Helm && captain.AtPost && EngagementAngle(attacker, target) < -48f,
                    $"the captain opened the port battery at {Vector2.Distance(HullCentre(attacker), HullCentre(target)):F1}m" +
                    (fired < 0 ? "" : $" with {attacker.Rig.Guns[portGuns[fired]].name}"));

                Vector2 bearing = (HullCentre(target) - HullCentre(attacker)).normalized;
                yield return HoldEngagementBoundaryRange(attacker, target, bearing, 520f, 48);
                float leaving = EngagementAngle(attacker, target);
                Require(leaving < -27f && leaving > -49f,
                    $"the same target at 520m retained a reduced port-side offset ({leaving:F1}°) after opening fire");

                yield return HoldEngagementBoundaryRange(attacker, target, bearing, 565f, 55);
                float pursuit = EngagementAngle(attacker, target);
                Require(Mathf.Abs(pursuit) < 7f && attacker.Speed > .6f,
                    $"beyond 540m the captain resumed forward pursuit (offset {pursuit:F1}°, speed {attacker.Speed:F1}m/s)");

                yield return HoldEngagementBoundaryRange(attacker, target, bearing, 520f, 40);
                float approaching = EngagementAngle(attacker, target);
                Require(Mathf.Abs(approaching) < 7f && attacker.Speed > .6f,
                    $"returning from outside to 520m held pursuit (offset {approaching:F1}°) until entering 500m");
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator HoldEngagementBoundaryRange(NavalShip attacker, NavalShip target, Vector2 bearing, float range, int frames)
        {
            float min = float.PositiveInfinity, max = 0f;
            bool tracking = true;
            // Only move the unarmed target. The live company, helm, hull motion and gun crews keep updating.
            for (int frame = 0; frame < frames; frame++)
            {
                PlaceEngagementBoundaryTarget(attacker, target, bearing, range);
                yield return null;
                float actual = Vector2.Distance(HullCentre(attacker), HullCentre(target));
                min = Mathf.Min(min, actual);
                max = Mathf.Max(max, actual);
                tracking &= attacker.Company.TargetShip == target;
            }
            Require(tracking && min >= range - 1f && max <= range + 1f,
                $"kept the same target at {min:F1}–{max:F1}m while observing normal steering");
        }

        static void PlaceEngagementBoundaryTarget(NavalShip attacker, NavalShip target, Vector2 bearing, float range)
        {
            Vector2 centre = HullCentre(attacker) + bearing * range;
            target.PlaceAtSea(new Vector3(centre.x, 0f, centre.y), 180f);
        }
    }
}
