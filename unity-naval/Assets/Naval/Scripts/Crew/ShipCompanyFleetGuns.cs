using UnityEngine;

namespace Galleon
{
    public sealed partial class ShipCompany
    {
        NavalShip[] fleetGunTargets;
        int[] fleetGunCounts;
        bool[] fleetTargetStaffed;
        NavalWorld fleetWorld;
        readonly RaycastHit[] shotObstructions = new RaycastHit[24];

        internal NavalShip FleetGunTarget(int index) => fleetGunTargets[index];

        void InitializeFleetGuns(int gunCount)
        {
            fleetGunTargets = new NavalShip[gunCount];
            fleetGunCounts = new int[ship.FleetShips.Count];
            fleetTargetStaffed = new bool[ship.FleetShips.Count];
            fleetWorld = ship.GetComponentInParent<NavalWorld>();
        }

        bool SelectFleetGunTarget(int gun)
        {
            var fleet = ship.FleetShips;
            NavalShip previous = fleetGunTargets[gun];
            int best = -1;
            float bestDistance = float.PositiveInfinity;
            var ammo = ship.GetGunLoad(gun);
            Vector3 origin = ammo is CannonAmmo.Grape or CannonAmmo.Grapple
                ? ship.Rig.GunMuzzles[gun].position : ship.Rig.Guns[gun].position;
            for (int i = 0; i < fleet.Count; i++)
            {
                NavalShip candidate = fleet[i];
                if (!IsLiveEnemy(candidate) || (gun == hookGun && candidate != hookTarget)) continue;
                float distance = (Centre(candidate) - origin).sqrMagnitude;
                float reach = NavalShip.MaxShotRange + candidate.Definition.Length;
                if (distance > reach * reach) continue;
                // Give the next hittable opponent a gun. Keep an existing assignment when equally covered.
                if (best >= 0 && (fleetGunCounts[i] > fleetGunCounts[best] ||
                    (fleetGunCounts[i] == fleetGunCounts[best] &&
                     (fleet[best] == previous || (candidate != previous && distance >= bestDistance))))) continue;
                if (!TryAimAmmunition(gun, candidate, out _)) continue;
                best = i;
                bestDistance = distance;
            }
            fleetGunTargets[gun] = best >= 0 ? fleet[best] : null;
            if (best < 0) return false;
            fleetGunCounts[best]++;
            return true;
        }

        void CoverFleetTargets(GunWork work)
        {
            var fleet = ship.FleetShips;
            int availableTargets = 0;
            foreach (int count in fleetGunCounts)
                if (count > 0) availableTargets++;
            if (availableTargets < 2) return;

            // Keep one operator at each covered target before assigning extra hands to any one target.
            // The caller runs this for loaded guns before considering any loading jobs.
            for (int i = 0; i < fleet.Count; i++)
            {
                if (fleetGunCounts[i] == 0 || fleetTargetStaffed[i]) continue;
                foreach (var mate in mates)
                {
                    if (!CanAssign(mate) || mate.Job != CrewPlayer.Role.Gun) continue;
                    int gun = mate.JobIndex;
                    if (reservedGuns[gun] || gunWork[gun] != work || fleetGunTargets[gun] != fleet[i]) continue;
                    fleetTargetStaffed[i] = reservedGuns[gun] = true;
                    assignments |= 1 << mate.Slot;
                    break;
                }
            }

            for (int i = 0; i < fleet.Count; i++)
            {
                if (fleetGunCounts[i] == 0 || fleetTargetStaffed[i]) continue;
                CollectGunCandidates(work, fleet[i]);
                foreach (var candidate in gunCandidates)
                {
                    if (!candidate.mate.Assign(CrewPlayer.Role.Gun, candidate.gun)) continue;
                    fleetTargetStaffed[i] = reservedGuns[candidate.gun] = true;
                    assignments |= 1 << candidate.mate.Slot;
                    break;
                }
            }
        }

        bool ClearFleetShot(NavalShip target, Vector3 origin, Vector3 direction, float travel)
        {
            ship.GetShotLaunch(origin, direction, out var start, out var velocity);
            Vector3 end = start + NavalShip.ShotDisplacement(velocity, travel);
            var a = new Vector2(origin.x, origin.z);
            var b = new Vector2(end.x, end.z);
            var segment = b - a;
            float length = segment.magnitude;
            if (length <= 0f) return true;
            Vector2 heading = segment / length;
            bool nearObstacle = false;
            if (fleetWorld)
            {
                Vector2 middle = (a + b) * .5f;
                foreach (var island in fleetWorld.Islands)
                    if (island.Near(middle, length * .5f))
                    {
                        nearObstacle = true;
                        break;
                    }
            }
            if (!nearObstacle)
            {
                foreach (var other in ship.FleetShips)
                {
                    if (other == ship || other == target || !other || !other.gameObject.activeInHierarchy ||
                        other.Flooding.IsSunk) continue;
                    Vector3 centre = Centre(other);
                    Vector2 delta = new Vector2(centre.x, centre.z) - a;
                    float along = Mathf.Clamp(Vector2.Dot(delta, heading), 0f, length);
                    float reach = other.Definition.Length * .65f + 1f;
                    if ((delta - heading * along).sqrMagnitude > reach * reach) continue;
                    nearObstacle = true;
                    break;
                }
            }
            if (!nearObstacle) return true;

            // Only query the physical arc when an island or another hull overlaps its horizontal bounds.
            Vector3 previous = origin;
            int steps = Mathf.Max(1, Mathf.CeilToInt(travel / .25f));
            for (int step = 1; step <= steps; step++)
            {
                Vector3 point = start + NavalShip.ShotDisplacement(velocity, travel * step / steps);
                Vector3 displacement = point - previous;
                float distance = displacement.magnitude;
                if (distance <= 0f) continue;
                Ray ray = new(previous, displacement / distance);
                var hits = shotObstructions;
                int count = Physics.RaycastNonAlloc(ray, hits, distance, GalleonRig.ProjectileMask, QueryTriggerInteraction.Ignore);
                if (count == hits.Length)
                {
                    hits = Physics.RaycastAll(ray, distance, GalleonRig.ProjectileMask, QueryTriggerInteraction.Ignore);
                    count = hits.Length;
                }
                for (int i = 0; i < count; i++)
                {
                    Collider obstacle = hits[i].collider;
                    if (obstacle.TryGetComponent<NavalIsland>(out _)) return false;
                    var hull = obstacle.GetComponentInParent<NavalShip>();
                    if (hull && hull != ship && hull != target && !obstacle.GetComponentInParent<CrewDamageTarget>())
                        return false;
                }
                previous = point;
            }
            return true;
        }
    }
}
