using System.Collections;
using System.Linq;
using UnityEngine;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckIslandCollisions()
        {
            var world = game.GetComponent<NavalWorld>();
            Vector3[] duelCentres = null;
            foreach (bool fleet in new[] { false, true })
            {
                type = ShipType.Brigantine;
                if (fleet) game.StartFleetBattle(0, true);
                else
                {
                    game.SelectShip(type);
                    game.StartVoyage();
                }

                using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
                {
                    Crew.ReadDeviceInput = false;
                    Require(Crew.TryStartAtHelm(), "the player can use the normal helm for shoreline contact");
                    var islands = world.Islands;
                    Require(islands.Count == 3 && islands.All(island => island.Surface && island.Surface.enabled &&
                        island.Surface.sharedMesh == island.Surface.GetComponent<MeshFilter>().sharedMesh &&
                        island.Shoreline.Count >= 3), "all three islands have waterlines and colliders built from their visible meshes");
                    Vector3[] centres = islands.Select(island => island.Surface.bounds.center).ToArray();
                    if (fleet)
                    {
                        for (int i = 0; i < islands.Count; i++)
                            Require(Vector2.Distance(Planar(centres[i]), Planar(duelCentres[i]) * 2.6f) < .02f &&
                                Mathf.Abs(centres[i].y - duelCentres[i].y) < .02f,
                                $"fleet island {i + 1} scales its world X/Z geometry by 2.6 and keeps the same height");
                    }
                    else duelCentres = centres;

                    var coast = islands[0];
                    yield return ApproachIsland(coast, fleet, glance: false);
                    yield return ApproachIsland(coast, fleet, glance: true);
                    if (fleet) yield return CheckAIDetourFromIsland(coast);
                    yield return CheckIslandRounds(coast, fleet);
                }
                game.ReturnToMenu();
                yield return null;
            }
        }

        static Vector2 Planar(Vector3 point) => new(point.x, point.z);
        static Vector3 AtSea(Vector2 point) => new(point.x, 0f, point.y);
        static float IslandHeading(Vector2 direction) => Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;

        IEnumerator ApproachIsland(NavalIsland island, bool fleet, bool glance)
        {
            string mode = fleet ? "3v3" : "1v1";
            string scenario = glance ? "oblique shoreline glance" : "bow-on shoreline stop";
            var contour = island.Shoreline;
            // Choose the longest southern face of the visible waterline.
            var face = Enumerable.Range(0, contour.Count).Select(i =>
            {
                Vector2 start = contour[i], end = contour[(i + 1) % contour.Count];
                Vector2 tangent = end - start;
                var outward = new Vector2(tangent.y, -tangent.x).normalized;
                return (middle: (start + end) * .5f, tangent, outward);
            }).Where(edge => edge.outward.y < -.55f).OrderByDescending(edge => edge.tangent.sqrMagnitude).First();
            Vector2 inward = -face.outward;
            Vector2 courseAxis = glance ? (face.tangent.normalized * .866f + inward * .5f).normalized : inward;
            float heading = IslandHeading(courseAxis);
            var model = new ModelHullProbe(Ship, game.Navy);
            Vector2 expectedContact = face.middle + face.outward * model.PlayerReach(heading, inward);
            Vector2 startPosition = expectedContact - courseAxis * 8f;
            var samples = SampleIslandHull(Ship);
            Ship.SetSailStep(0);
            Ship.PlaceAtSea(AtSea(startPosition), heading);
            Require(ProbeIslandHeight(island.Surface, face.middle + inward * .7f) > 0f &&
                ProbeIslandHeight(island.Surface, face.middle + face.outward * .7f) <= 0f,
                $"{mode} {scenario} face matches the mesh collider on both sides of the waterline");
            Tick(new CrewCommand { SailChange = 1 });
            Tick(new CrewCommand { SailChange = 1 });
            yield return WaitForAppliedSail(Ship, 2, $"{mode} {scenario} raises full sail");
            Require(Crew.IsAtHelm, $"{mode} {scenario} starts with the player still at the helm");

            float highestGround = 0f, bestGap = float.PositiveInfinity;
            Vector2? firstContact = null;
            float nearSeconds = 0f, travelAlong = 0f;
            for (int frame = 0; frame < 360; frame++)
            {
                yield return null;
                highestGround = Mathf.Max(highestGround, HighestIslandUnderHull(island.Surface, Ship, samples));
                Vector2 centre = HullCentre(Ship);
                float gap = Vector2.Dot(centre - face.middle, face.outward) - model.PlayerReach(Ship.Course, inward);
                bestGap = Mathf.Min(bestGap, gap);
                if (gap > .95f && !firstContact.HasValue) continue;
                firstContact ??= centre;
                nearSeconds += Time.deltaTime;
                travelAlong = Vector2.Dot(centre - firstContact.Value, face.tangent.normalized);
                if (glance ? travelAlong >= 2f : nearSeconds >= 1.5f) break;
            }
            float travel = Vector2.Distance(startPosition, HullCentre(Ship));
            Require(firstContact.HasValue && travel > 4f && highestGround < .22f && Ship.Flooding.ActiveLeaks == 0,
                $"{mode} {scenario} advanced {travel:F2}m to the coast, gap={bestGap:F2}m and deepest sampled land={highestGround:F3}m");
            if (glance)
                Require(travelAlong >= 2f, $"{mode} oblique contact retained {travelAlong:F2}m of travel along the shoreline");
            else
            {
                float forwardAfterContact = Vector2.Dot(HullCentre(Ship) - firstContact.Value, inward);
                Require(nearSeconds >= 1.5f && forwardAfterContact < 1.15f && !Ship.Anchored,
                    $"{mode} bow-on approach stopped advancing under full sail for {nearSeconds:F2}s (forward creep {forwardAfterContact:F2}m)");
                if (fleet) yield return Photograph("3v3-island-shore-contact");
            }

            Vector2 atContact = HullCentre(Ship);
            float beforeTurn = Ship.Course;
            float turn = Mathf.Sign(Mathf.DeltaAngle(beforeTurn, IslandHeading(face.outward)));
            if (turn == 0f) turn = 1f;
            float away = 0f;
            for (int frame = 0; frame < 440 && away < 2.4f; frame++)
            {
                Tick(new CrewCommand { Move = Vector2.right * turn });
                yield return null;
                away = Vector2.Dot(HullCentre(Ship) - atContact, face.outward);
                highestGround = Mathf.Max(highestGround, HighestIslandUnderHull(island.Surface, Ship, samples));
            }
            Require(away >= 2.4f && Mathf.Abs(Mathf.DeltaAngle(beforeTurn, Ship.Course)) > 10f &&
                highestGround < .22f && Crew.IsAtHelm && Ship.Flooding.ActiveLeaks == 0,
                $"{mode} {scenario} steered off by {away:F2}m without entering land or damaging the hull");
            Ship.SetSailStep(0);
        }

        static Vector3[] SampleIslandHull(NavalShip vessel)
        {
            var toShip = vessel.transform.worldToLocalMatrix;
            var points = vessel.Rig.OuterPlanking.SelectMany(part =>
            {
                var pose = toShip * part.transform.localToWorldMatrix;
                return part.sharedMesh.vertices.Select(pose.MultiplyPoint3x4);
            }).ToArray();
            return Enumerable.Range(0, 48).Select(i =>
            {
                float angle = i * Mathf.PI * 2f / 48f;
                var normal = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var best = points[0];
                float farthest = float.NegativeInfinity;
                foreach (var point in points)
                {
                    float bearing = Vector3.Dot(point, normal);
                    if (bearing <= farthest) continue;
                    farthest = bearing;
                    best = point;
                }
                return best;
            }).Distinct().ToArray();
        }

        static float HighestIslandUnderHull(MeshCollider surface, NavalShip vessel, Vector3[] hull)
        {
            float height = 0f;
            foreach (var vertex in hull)
                height = Mathf.Max(height, ProbeIslandHeight(surface, Planar(vessel.transform.TransformPoint(vertex))));
            return height;
        }

        static float ProbeIslandHeight(MeshCollider surface, Vector2 point)
        {
            var origin = new Vector3(point.x, surface.bounds.max.y + 2f, point.y);
            return surface.Raycast(new Ray(origin, Vector3.down), out var hit, origin.y - surface.bounds.min.y + 1f)
                ? hit.point.y : float.NegativeInfinity;
        }

        IEnumerator CheckAIDetourFromIsland(NavalIsland island)
        {
            var vessel = game.Navy;
            var captain = (CrewMate)vessel.Company.Captain;
            var start = new Vector3(island.transform.position.x, 0f, island.Shoreline.Min(point => point.y) - 48f);
            Vector3 goal = start + Vector3.forward * 405f;
            foreach (var other in game.Ships.Where(other => other != Ship && other != vessel))
                other.PlaceAtSea(other.SpawnCentre + Vector3.left * 1100f, other.IsPirate ? 0f : 180f);
            Ship.PlaceAtSea(goal, 180f);
            vessel.PlaceAtSea(start, 0f);
            Physics.SyncTransforms();
            Require(island.Surface.Raycast(new Ray(start + Vector3.up, Vector3.forward), out var bank, 75f) &&
                bank.distance > 0f, "the AI's initial bow line to its closest opponent runs through the visible bank");

            var samples = SampleIslandHull(vessel);
            float peakGround = 0f, courseChange = 0f, sideTravel = 0f;
            bool usedHelm = false, clear = false;
            vessel.Company.enabled = true;
            try
            {
                for (int frame = 0; frame < 740; frame++)
                {
                    yield return null;
                    Vector2 position = HullCentre(vessel);
                    var ahead = Quaternion.Euler(0f, vessel.Course, 0f) * Vector3.forward;
                    usedHelm |= captain.Job == CrewPlayer.Role.Helm && captain.AtPost;
                    courseChange = Mathf.Max(courseChange, Mathf.Abs(Mathf.DeltaAngle(0f, vessel.Course)));
                    sideTravel = Mathf.Abs(position.x - start.x);
                    peakGround = Mathf.Max(peakGround, HighestIslandUnderHull(island.Surface, vessel, samples));
                    var forwardProbe = new Ray(AtSea(position) + Vector3.up + ahead * vessel.Definition.Length * .3f, ahead);
                    if (usedHelm && courseChange > 18f && sideTravel > 18f && vessel.Speed > .6f &&
                        !island.Surface.Raycast(forwardProbe, out _, 38f))
                    {
                        clear = true;
                        break;
                    }
                }
                Require(clear && peakGround < .22f && vessel.Flooding.ActiveLeaks == 0,
                    $"the AI captain steered {courseChange:F1}° and sailed {sideTravel:F1}m sideways into clear water without cutting through the island");
            }
            finally
            {
                vessel.Company.enabled = false;
            }
        }

        IEnumerator CheckIslandRounds(NavalIsland island, bool fleet)
        {
            var shore = island.Surface.bounds;
            var target = game.Navy;
            target.enabled = false;
            Ship.PlaceAtSea(new Vector3(shore.min.x - 50f, 0f, shore.min.z - 75f), 0f);
            string mode = fleet ? "3v3" : "1v1";
            yield return ShootIslandLane(island, target, shore.center.x, shore.min.z - 23f,
                shore.max.z + 43f, true, mode + " target behind land");
            yield return ShootIslandLane(island, target, shore.max.x + 31f, shore.min.z - 23f,
                shore.max.z + 43f, false, mode + " bypass lane clear of the island");
            yield return ShootIslandLane(island, target, shore.center.x, shore.min.z - 76f,
                shore.min.z - 30f, false, mode + " target before the island");
            if (!fleet) yield break;

            float ridgeX = island.transform.position.x;
            float ridgeZ = island.transform.position.z;
            yield return ShootIslandLane(island, target, ridgeX, ridgeZ - 160f, ridgeZ + 160f, true,
                mode + " low long-range round intercepted by the ridge");
            yield return CheckIslandAtMuzzle(island);
        }

        IEnumerator ShootIslandLane(NavalIsland island, NavalShip target, float x, float startZ, float targetZ,
            bool blocked, string evidence)
        {
            target.Flooding.ResetForLaunch();
            target.PlaceAtSea(new Vector3(x, 0f, targetZ), 90f);
            var anchor = target.Rig.LeakOutside[0];
            if (anchor.forward.z > 0f) target.PlaceAtSea(new Vector3(x, 0f, targetZ), 270f);
            target.PlaceAtSea(new Vector3(x + (x - anchor.position.x), 0f, targetZ), target.Course);
            Physics.SyncTransforms();
            Require(Physics.Raycast(anchor.position + Vector3.back * 1.4f, Vector3.forward, out var hull, 2.8f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                hull.collider.GetComponentInParent<NavalShip>() == target, $"{evidence} aims at real outer planking");

            Vector3 origin = new(hull.point.x, hull.point.y, startZ);
            float range = hull.point.z - startZ;
            float elevation = .5f * Mathf.Asin(NavalShip.ShotDrop * range / (NavalShip.ShotSpeed * NavalShip.ShotSpeed));
            Require(range < NavalShip.MaxShotRange && elevation * Mathf.Rad2Deg <= NavalShip.MaxGunPitch,
                $"{evidence} has a reachable {range:F1}m solution at {elevation * Mathf.Rad2Deg:F1}°");
            Vector3 velocity = NavalShip.ShotSpeed * new Vector3(0f, Mathf.Sin(elevation), Mathf.Cos(elevation));
            float flight = range / velocity.z;
            bool crossesIsland = FindIslandArcHit(island.Surface, origin, velocity, flight, out var terrain);
            Require(crossesIsland == blocked && (!blocked || terrain.point.y > .4f),
                $"{evidence} collider independently {(blocked ? $"intercepts above water at {terrain.point:F2}" : "leaves the arc to the hull clear")}");

            using var witness = new CannonTargets();
            witness.Add("Island trajectory deckhand witness", hull.point + Vector3.right * 1.05f);
            Physics.SyncTransforms();
            int hits = Ship.HitsLanded;
            int health = target.Company.Mates.Sum(member => member.Health);
            var ball = new GameObject("Island acceptance round").AddComponent<RoundShot>();
            ball.transform.position = origin;
            ball.Launch(Ship, velocity);
            Vector3 last = origin;
            for (int frame = 0; ball && frame < 150; frame++)
            {
                last = ball.transform.position;
                yield return null;
            }
            Require(!ball, $"{evidence} consumed the round via its production collision sweep by {last:F2}");
            if (blocked)
                Require(Mathf.Abs(last.z - terrain.point.z) <= NavalShip.ShotSpeed * Step + .2f && last.y > 0f &&
                    Ship.HitsLanded == hits && target.Flooding.ActiveLeaks == 0 && witness[0].Health == 100 &&
                    target.Company.Mates.Sum(member => member.Health) == health,
                    $"{evidence} stopped at the island before water or hull impact; ship and sailors stayed unharmed");
            else
                Require(Ship.HitsLanded == hits + 1 && witness[0].Health < 100,
                    $"{evidence} hit the unobstructed hull and damaged the deckhand witness");
        }

        IEnumerator CheckIslandAtMuzzle(NavalIsland island)
        {
            var bounds = island.Surface.bounds;
            var before = new Vector3(island.transform.position.x, 2f, bounds.min.z - 6f);
            Require(island.Surface.Raycast(new Ray(before, Vector3.forward), out var bank, bounds.size.z + 10f),
                "located solid rising terrain at cannon-port height");
            Vector3 muzzle = bank.point - Vector3.forward * .55f;
            int hits = Ship.HitsLanded;
            var ball = new GameObject("Shore cannon muzzle acceptance round").AddComponent<RoundShot>();
            ball.transform.position = muzzle + Vector3.forward * NavalShip.ShotSpawnOffset;
            Require(island.Surface.Raycast(new Ray(muzzle, Vector3.forward), out var crossing, NavalShip.ShotSpawnOffset) &&
                crossing.distance > 0f && crossing.distance < NavalShip.ShotSpawnOffset,
                "terrain is strictly between the muzzle and the regular 1.4m visual spawn position");
            ball.Launch(Ship, Vector3.forward * NavalShip.ShotSpeed, gunPosition: muzzle);
            Require(Vector3.Distance(ball.transform.position, crossing.point) < .02f,
                "launch puts the round on the terrain rather than beyond the obstruction");
            yield return null;
            Require(!ball && Ship.HitsLanded == hits, "the normal muzzle sweep consumed the ball before its airborne step");
        }

        static bool FindIslandArcHit(MeshCollider surface, Vector3 origin, Vector3 velocity, float duration, out RaycastHit hit)
        {
            Vector3 previous = origin;
            int segments = Mathf.CeilToInt(duration / .02f);
            for (int step = 1; step <= segments; step++)
            {
                float time = duration * step / segments;
                var point = origin + velocity * time - Vector3.up * (.5f * NavalShip.ShotDrop * time * time);
                Vector3 segment = point - previous;
                if (surface.Raycast(new Ray(previous, segment.normalized), out hit, segment.magnitude)) return true;
                previous = point;
            }
            hit = default;
            return false;
        }
    }
}
