using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Role = Galleon.CrewPlayer.Role;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckAmmoAI()
        {
            yield return CheckPeacefulPreload(ShipType.Sloop);
            yield return CheckPeacefulPreload(ShipType.Brigantine);

            foreach (var choice in new[] { ShipType.Sloop, ShipType.Brigantine })
                yield return CheckCrateCollision(choice);

            type = ShipType.Sloop;
            yield return SelectDuelShip(type);
            Click(game.Menu.StartButton);
            CheckAmmoBerths(Ship);
            using (new AcceptanceCompanyFixture(game.Navy))
            {
                // Outside firing range the same sailor can be observed from the box
                // through both awards without combat points entering the ledger.
                PlaceEngagementBoundaryTarget(Ship, game.Navy, Vector2.right, 620f);
                Physics.SyncTransforms();
                var hand = Ship.Company.Mates.First(m => m.Duty == CrewDuty.Gunner);
                foreach (var mate in Ship.Company.Mates)
                    if (mate != hand) mate.enabled = false;
                yield return WatchAmmoSupply(hand);
                yield return WatchAmmoSwivel(hand);
            }
            game.ReturnToMenu();
            yield return null;
            yield return WatchCloseGrapeBattery();
            game.StartFleetBattle(0, true);
            CheckAmmoBerths(game.Ships.First(v => v.Definition.Type == ShipType.Brigantine));
            using (new AcceptanceCompanyFixture(game.Ships.Where(v => v != Ship).ToArray()))
            {
                var target = game.Ships[3];
                foreach (var other in game.Ships.Where(v => v != target && v != Ship))
                    other.PlaceAtSea(other.SpawnCentre + Vector3.left * 900f, other.IsPirate ? 0f : 180f);
                var origin = new Vector3(920f, 0f, -280f);
                Ship.PlaceAtSea(origin, 0f);
                target.PlaceAtSea(origin + Vector3.right * 17f, 180f);
                Physics.SyncTransforms();
                // Reach boarding distance after the entire engaged battery has
                // already been supplied for the preceding long-range engagement.
                foreach (int index in CompanySideGuns(Ship, 1)) Ship.Load(index);
                target.Flooding.enabled = false;
                bool selectedGrape = false, carriedHook = false, firedHook = false;
                int hookGun = -1;
                double deadline = Time.timeAsDouble + 85d;
                while (Time.timeAsDouble < deadline && !Ship.IsBoarding && !game.IsGameOver)
                {
                    yield return null;
                    foreach (var mate in Ship.Company.Mates)
                    {
                        if (mate.Job != Role.Gun) continue;
                        int index = mate.JobIndex;
                        selectedGrape |= Ship.Company.ChooseShot(index) == CannonAmmo.Grape;
                        if (mate.CarriedAmmo == CannonAmmo.Grapple)
                        {
                            carriedHook = true;
                            hookGun = index;
                        }
                    }
                    firedHook |= Ship.GrappleInFlight;
                }
                Require(selectedGrape, "fleet AI selects grapeshot for enemy personnel in the close broadside sector");
                Require(carriedHook && hookGun >= 0 && Ship.Company.ShotsFiredByGun(hookGun) > 0 &&
                    (firedHook || Ship.IsBoarding) && Ship.BoardingOpponent == target,
                    $"fleet AI fetched a hook, fired ordinary cannon {hookGun} and boarded the target, carry={carriedHook}, flight={firedHook}, boarding={Ship.IsBoarding}");
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator CheckPeacefulPreload(ShipType choice)
        {
            type = choice;
            bool fleet = choice == ShipType.Brigantine;
            if (fleet) game.StartFleetBattle(0, false);
            else
            {
                yield return SelectDuelShip(choice);
                Click(game.Menu.StartButton);
            }
            Crew.ReadDeviceInput = false;
            var ship = Ship;
            var company = ship.Company;
            Require(ship.Definition.Type == choice && (fleet ? company.Captain is CrewMate : Crew.TryStartAtHelm()),
                "the preload scenario uses the selected hull with a captain available at the helm");
            var enemies = game.Ships.Where(v => v.IsPirate != ship.IsPirate).ToArray();
            using (new AcceptanceCompanyFixture(game.Ships.Where(v => v != ship).ToArray()))
            {
                ship.PlaceAtSea(new Vector3(920f, 0f, -280f), 0f);
                for (int i = 0; i < enemies.Length; i++)
                    PlaceEngagementBoundaryTarget(ship, enemies[i], Vector2.right, 1600f + i * 100f);
                Physics.SyncTransforms();

                var guns = Enumerable.Range(0, ship.Rig.Guns.Length)
                    .Where(gun => ship.Rig.Guns[gun] && !ship.IsGunSubmerged(gun)).ToArray();
                var loadedSide = CompanySideGuns(ship, 1).Where(guns.Contains).ToArray();
                var otherSide = CompanySideGuns(ship, -1).Where(guns.Contains).ToArray();
                Require(loadedSide.Length > 0 && otherSide.Length > 1 &&
                    loadedSide.Length + otherSide.Length == guns.Length &&
                    guns.All(gun => ship.GetGunLoad(gun) == CannonAmmo.None),
                    "the two usable batteries start empty before the partial-load setup");
                foreach (int gun in loadedSide) ship.Load(gun);
                Require(ship.TryLoad(otherSide[0], CannonAmmo.Powder),
                    "the far battery starts with one powder-only gun and the other guns empty");
                var water = ship.Flooding;
                water.StartDrill();
                Require(water.ActiveLeaks > 0, "damage control has a leak to repair alongside the preload work");

                var lastLoadingFoot = new Dictionary<CrewMate, Vector3>();
                var damageControl = company.Mates.Where(m => m.Duty == CrewDuty.DamageControl).ToArray();
                int shots = company.ShotsFired;
                bool fired = false, repairDuringPreload = false, clearedPosts = false;
                int rounds = loadedSide.Length;
                float nearestEnemy = float.PositiveInfinity;
                double deadline = Time.timeAsDouble + 75d;
                while (Time.timeAsDouble < deadline)
                {
                    yield return null;
                    foreach (var enemy in enemies)
                        nearestEnemy = Mathf.Min(nearestEnemy, Vector2.Distance(HullCentre(ship), HullCentre(enemy)));
                    fired |= company.ShotsFired > shots || guns.Any(ship.IsIgniting);
                    rounds = guns.Count(gun => ship.GetGunLoad(gun) == CannonAmmo.Round);
                    foreach (var mate in company.Mates)
                    {
                        if (mate.Job == Role.Gun && mate.AtPost && mate.CarriedAmmo == CannonAmmo.Round)
                            lastLoadingFoot[mate] = mate.transform.localPosition;
                    }
                    if (rounds < guns.Length)
                        repairDuringPreload |= damageControl.Any(m => m.Job == Role.Leak && m.AtPost);
                    clearedPosts = rounds == guns.Length &&
                        company.Mates.All(m => m.Job != Role.Gun) &&
                        lastLoadingFoot.Any(entry =>
                            Vector3.Distance(entry.Key.transform.localPosition, entry.Value) > .35f);
                    if (clearedPosts && water.ActiveLeaks == 0 && water.WaterLevel01 == 0f) break;
                }

                Require(nearestEnemy > NavalShip.MaxShotRange + 100f && !fired,
                    $"enemy hulls stayed at least {nearestEnemy:F0} m away without a cannon ignition or shot");
                Require(rounds == guns.Length,
                    $"AI finishes all {guns.Length} usable guns with round shot, loaded {rounds}; " +
                    $"unfinished guns={string.Join(",", guns.Where(gun => ship.GetGunLoad(gun) != CannonAmmo.Round))}");
                Require(clearedPosts, "crew release the completed cannon jobs and walk away from the loading posts");
                Require(repairDuringPreload && water.ActiveLeaks == 0 && water.WaterLevel01 == 0f &&
                    (fleet ? company.Captain is CrewMate captain && captain.Job == Role.Helm && captain.AtPost :
                        Crew.IsAtHelm),
                    "damage control repairs and drains the hull during preload while the captain keeps the helm");
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator CheckCrateCollision(ShipType choice)
        {
            type = choice;
            game.SelectShip(choice);
            game.StartVoyage();
            Crew.ReadDeviceInput = false;
            var ship = Ship;
            var stands = ship.Rig.AmmoBoxStands;
            var crates = new BoxCollider[stands.Length];
            var hand = ship.Company.Mates.First(m => m.Duty == CrewDuty.Gunner);
            using (new AcceptanceCompanyFixture(ship, game.Navy))
            {
                PlaceEngagementBoundaryTarget(ship, game.Navy, Vector2.right, 620f);
                foreach (var mate in ship.Company.Mates)
                    if (mate != hand) mate.enabled = false;
                yield return new WaitForEndOfFrame();

                Require(stands.Length == (choice == ShipType.Sloop ? 4 : 9) &&
                    ship.Rig.AmmoBoxes.Length == stands.Length, "authored ammunition crate and pickup counts");
                for (int i = 0; i < stands.Length; i++)
                {
                    var marker = ship.Rig.AmmoBoxes[i];
                    string name = marker.name.Substring(0, marker.name.Length - "_Center".Length);
                    var model = ship.Rig.transform.Find(name);
                    var crate = model ? model.GetComponent<BoxCollider>() : null;
                    Require(crate && crate.enabled && !crate.isTrigger && stands[i].name == name + "_Stand",
                        name + " has a solid box collider and matching pickup stand");
                    crates[i] = crate;
                }
                for (int i = 0; i < stands.Length; i++)
                {
                    Vector3 stand = ship.transform.InverseTransformPoint(stands[i].position);
                    CheckPlayerCrate(crates[i], stand);
                    CheckCrateRoute(ship, stand, crates, crates[i].name);
                }
                Fixture(ship.transform.InverseTransformPoint(ship.Rig.Spawn.position));
            }

            using (new AcceptanceCompanyFixture(game.Navy))
                yield return WatchCrateDelivery(ship, hand, crates);
            game.ReturnToMenu();
            yield return null;
        }

        void CheckPlayerCrate(BoxCollider crate, Vector3 stand)
        {
            Fixture(stand);
            Vector3 start = Crew.transform.localPosition;
            Vector3 direction = Ship.transform.InverseTransformPoint(crate.transform.TransformPoint(crate.center)) - start;
            direction.y = 0f;
            direction.Normalize();
            var gaze = Ship.transform.InverseTransformDirection(game.MainCamera.transform.forward);
            float yaw = Mathf.Atan2(gaze.x, gaze.z) * Mathf.Rad2Deg;
            Vector3 move = Quaternion.Euler(0f, -yaw, 0f) * direction;
            var command = new CrewCommand { Move = new Vector2(move.x, move.z) };
            Vector3 probe = Ship.transform.TransformPoint(start + Vector3.up * .30f);
            Require(crate.Raycast(new Ray(probe, Ship.transform.TransformDirection(direction)), out var hit, 1.2f),
                crate.name + " lies in the player's approach line");

            float WalkAtCrate()
            {
                float furthest = 0f;
                for (int frame = 0; frame < 10; frame++)
                {
                    Tick(command);
                    furthest = Mathf.Max(furthest, Vector3.Dot(Crew.transform.localPosition - start, direction));
                }
                return furthest;
            }

            float blocked = WalkAtCrate();
            float unblocked;
            crate.enabled = false;
            try
            {
                Fixture(stand);
                unblocked = WalkAtCrate();
            }
            finally
            {
                crate.enabled = true;
                Fixture(stand);
            }
            Require(blocked < hit.distance - .06f && unblocked > hit.distance + .06f,
                $"{crate.name} stops the player at {blocked:F2} m, face {hit.distance:F2} m, test with collider disabled {unblocked:F2} m");
        }

        void CheckCrateRoute(NavalShip ship, Vector3 stand, BoxCollider[] crates, string name)
        {
            var route = new List<Vector3>();
            var guns = Enumerable.Range(0, ship.Rig.Guns.Length).OrderBy(gun =>
                (ship.Rig.Guns[gun].position - ship.transform.TransformPoint(stand)).sqrMagnitude);
            foreach (int gun in guns)
            {
                if (!CrewStationFit.TryGetPose(ship, Role.Gun, gun, ship.Rig.Guns[gun],
                        ship.transform.TransformPoint(stand), out var station, out _) ||
                    !ship.Company.DeckPaths.TryRoute(stand, ship.transform.InverseTransformPoint(station), route)) continue;

                Vector3 previous = stand;
                foreach (Vector3 step in route)
                {
                    var crossed = CrateCrossedBy(ship, crates, previous, step);
                    if (crossed)
                        Require(false, $"AI route from {name} to gun {gun} enters {crossed.name} between {previous:F2} and {step:F2}");
                    previous = step;
                }
                Require(true, $"AI route from {name} to gun {gun} clears all crates across {route.Count} segments");
                return;
            }
            Require(false, name + " has no AI route to a broadside gun");
        }

        static BoxCollider CrateCrossedBy(NavalShip ship, BoxCollider[] crates, Vector3 from, Vector3 to)
        {
            // Independently check the route against solid crate geometry, including its start and end.
            const float bodyCore = .16f;
            int samples = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / .04f));
            for (int i = 0; i <= samples; i++)
            {
                Vector3 probe = ship.transform.TransformPoint(Vector3.Lerp(from, to, (float)i / samples) + Vector3.up * .32f);
                foreach (var crate in crates)
                {
                    if (crate.bounds.SqrDistance(probe) < bodyCore * bodyCore &&
                        (crate.ClosestPoint(probe) - probe).sqrMagnitude < bodyCore * bodyCore)
                        return crate;
                }
            }
            return null;
        }

        IEnumerator WatchCrateDelivery(NavalShip ship, CrewMate hand, BoxCollider[] crates)
        {
            Vector3 previous = hand.transform.localPosition;
            Vector3 pickup = default;
            bool fetched = false;
            int gun = -1;
            int startPoints = hand.Score.Points;
            double deadline = Time.timeAsDouble + 30d;
            while (Time.timeAsDouble < deadline)
            {
                yield return null;
                Physics.SyncTransforms();
                Vector3 current = hand.transform.localPosition;
                var crossed = CrateCrossedBy(ship, crates, previous, current);
                if (crossed)
                    Require(false, $"AI sailor crosses {crossed.name} while walking {previous:F2} to {current:F2}");
                previous = current;
                if (hand.Job != Role.Gun) continue;
                if (!fetched && hand.CarriedAmmo == CannonAmmo.Powder && ship.Rig.AmmoBoxStands.Any(stand =>
                        (stand.position - hand.transform.position).sqrMagnitude < .09f))
                {
                    fetched = true;
                    pickup = current;
                    gun = hand.JobIndex;
                }
                if (fetched && hand.JobIndex == gun && ship.GetGunLoad(gun) == CannonAmmo.Powder &&
                    hand.Score.Points == startPoints + 20) break;
            }
            Require(fetched && ship.GetGunLoad(gun) == CannonAmmo.Powder && hand.Score.Points == startPoints + 20 &&
                Vector3.Distance(pickup, previous) > .35f,
                $"AI walks clear of solid crates from a pickup stand {pickup:F2} to gun {gun} at {previous:F2} and loads powder");
        }

        void CheckAmmoBerths(NavalShip vessel)
        {
            var paths = vessel.Company.DeckPaths;
            var berths = Enumerable.Range(0, vessel.Company.Capacity).Select(paths.Berth).ToArray();
            var boxes = vessel.Rig.GetComponentsInChildren<MeshRenderer>()
                .Where(r => r.name.StartsWith("AmmoBox_", System.StringComparison.Ordinal)).ToArray();
            Require(boxes.Length == vessel.Rig.AmmoBoxes.Length && boxes.Length > 0,
                $"{vessel.Definition.Type} includes every authored ammunition crate in berth clearance checks");
            for (int slot = 0; slot < berths.Length; slot++)
            {
                foreach (var box in boxes)
                {
                    Vector3 foot = box.transform.InverseTransformPoint(vessel.transform.TransformPoint(berths[slot]));
                    Bounds bounds = box.localBounds;
                    if (foot.y > bounds.max.y || foot.y + CrewPlayer.BodyRadius < bounds.min.y) continue;
                    Vector3 nearest = bounds.ClosestPoint(foot);
                    float gap = new Vector2(foot.x - nearest.x, foot.z - nearest.z).magnitude;
                    Require(gap > CrewPlayer.BodyRadius, $"{vessel.Definition.Type} berth {slot} clears {box.name} by {gap:F2} m");
                }
            }
            foreach (int side in new[] { -1, 1 })
            {
                int[] guns = CompanySideGuns(vessel, side);
                Require(guns.Length > 0 && guns.All(gun =>
                    CrewStationFit.TryGetPose(vessel, Role.Gun, gun, vessel.Rig.Guns[gun], vessel.transform.position,
                        out var station, out _) && berths.Any(foot =>
                        !float.IsPositiveInfinity(paths.WalkingDistance(foot, vessel.transform.InverseTransformPoint(station))))),
                    $"{vessel.Definition.Type} crew berths have walking routes to all {guns.Length} guns on side {side}");
            }
        }

        IEnumerator WatchCloseGrapeBattery()
        {
            game.SelectShip(ShipType.Sloop);
            game.StartVoyage();
            var target = game.Navy;
            using (new AcceptanceCompanyFixture(target))
            {
                PlaceEngagementBoundaryTarget(Ship, target, Vector2.right, 16f);
                target.Flooding.enabled = false;
                Physics.SyncTransforms();
                // A hook already loaded on the opposite side reserves the ship's only hook.
                // Leave all engaged guns and crew to supply and fire through ordinary AI orders.
                int port = CompanySideGuns(Ship, -1)[0];
                Require(Ship.TryLoad(port, CannonAmmo.Powder) && Ship.TryLoad(port, CannonAmmo.Grapple),
                    "fixture reserves the only hook on the port battery");
                var cargoSeen = new bool[Ship.Rig.Guns.Length];
                var previousLoad = new CannonAmmo[cargoSeen.Length];
                var previousShots = new int[cargoSeen.Length];
                int grapeGun = -1;
                bool hurt = false;
                double deadline = Time.timeAsDouble + 45d;
                while (Time.timeAsDouble < deadline && !hurt)
                {
                    foreach (var hand in Ship.Company.Mates)
                        if (hand.Job == Role.Gun && hand.CarriedAmmo == CannonAmmo.Grape) cargoSeen[hand.JobIndex] = true;
                    int health = target.Company.Mates.Sum(m => m.Health);
                    for (int gun = 0; gun < cargoSeen.Length; gun++)
                    {
                        previousLoad[gun] = Ship.GetGunLoad(gun);
                        previousShots[gun] = Ship.Company.ShotsFiredByGun(gun);
                    }
                    yield return null;
                    for (int gun = 0; gun < cargoSeen.Length; gun++)
                    {
                        if (!cargoSeen[gun] || previousLoad[gun] != CannonAmmo.Grape ||
                            Ship.Company.ShotsFiredByGun(gun) <= previousShots[gun]) continue;
                        grapeGun = gun;
                        hurt = target.Company.Mates.Sum(m => m.Health) < health;
                        if (hurt) break;
                    }
                }
                Require(grapeGun >= 0 && hurt && Ship.LoadedGrappleGun == port,
                    $"the AI fetched grapeshot, loaded and fired gun {grapeGun} at close personnel while the existing hook stayed reserved");
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator WatchAmmoSwivel(CrewMate hand)
        {
            var target = game.Navy;
            // A forward-quarter bearing gives the swivel a shot outside the broadside traverse.
            Vector2 bearing = new Vector2(.5f, 1f).normalized;
            PlaceEngagementBoundaryTarget(Ship, target, bearing, 85f);
            var lookout = target.Company.Mates.First(m => m.Duty == CrewDuty.Gunner);
            var rail = target.Rig.SwivelGuns.OrderBy(g => (g.Pivot.position - Ship.transform.position).sqrMagnitude).First();
            var foot = target.Company.DeckPaths.ClosestFoot(target.transform.InverseTransformPoint(rail.Station.position), true);
            lookout.transform.localPosition = foot;
            Physics.SyncTransforms();
            int kills = hand.Score.Kills;
            int swivel = -1;
            double deadline = Time.timeAsDouble + 35d;
            while (Time.timeAsDouble < deadline)
            {
                yield return null;
                if (hand.Job != Role.Swivel || !hand.AtPost) continue;
                int index = hand.JobIndex;
                if (Ship.SwivelReloadRemaining(index) > NavalShip.SwivelReloadSeconds - .25f && hand.Score.Kills > kills)
                {
                    swivel = index;
                    break;
                }
            }
            Require(swivel >= 0 && target.Company.Mates.Any(m => m.Health == 0),
                $"AI walked to swivel {swivel} and shot a live opponent at 85m, kills={kills}->{hand.Score.Kills}, job={hand.Job}, at station={hand.AtPost}");
        }

        IEnumerator WatchAmmoSupply(CrewMate hand)
        {
            int start = hand.Score.Points;
            bool powderAtBox = false, roundAtBox = false, powderRun = false, roundRun = false;
            bool powderIdle = false, roundIdle = false, powderAward = false;
            int gun = -1;
            var model = hand.GetComponentInChildren<Animation>();
            var powder = hand.GetComponentsInChildren<Renderer>(true).Single(r => r.name == "CarryPowder");
            var round = hand.GetComponentsInChildren<Renderer>(true).Single(r => r.name == "CarryRound");
            Vector3 last = hand.transform.localPosition;
            double deadline = Time.timeAsDouble + 60d;
            while (Time.timeAsDouble < deadline)
            {
                yield return null;
                bool moving = (hand.transform.localPosition - last).sqrMagnitude > .00001f;
                last = hand.transform.localPosition;
                if (gun >= 0 && Ship.GetGunLoad(gun) == CannonAmmo.Round) break;
                if (hand.Job != Role.Gun || (gun >= 0 && hand.JobIndex != gun)) continue;
                gun = hand.JobIndex;
                bool atBox = Ship.Rig.AmmoBoxStands.Any(s => (s.position - hand.transform.position).sqrMagnitude < .09f);
                if (hand.CarriedAmmo == CannonAmmo.Powder)
                {
                    powderAtBox |= atBox && hand.Score.Points == start;
                    powderRun |= moving && powder.enabled && model["CarryPowderRun"].enabled;
                    powderIdle |= hand.AtPost && powder.enabled && model["CarryPowderIdle"].enabled;
                }
                if (Ship.GetGunLoad(gun) == CannonAmmo.Powder && hand.Score.Points == start + 20) powderAward = true;
                if (hand.CarriedAmmo == CannonAmmo.Round)
                {
                    roundAtBox |= atBox && hand.Score.Points == start + 20;
                    roundRun |= moving && round.enabled && model["CarryRoundRun"].enabled;
                    roundIdle |= hand.AtPost && round.enabled && model["CarryRoundIdle"].enabled;
                }
            }
            Require(gun >= 0 && powderAtBox && powderRun && powderIdle && powderAward && roundAtBox && roundRun &&
                roundIdle && Ship.GetGunLoad(gun) == CannonAmmo.Round && hand.Score.Points == start + 40,
                $"duel AI two physical supply trips at gun {gun}, powder box/run/stand/award={powderAtBox}/{powderRun}/{powderIdle}/{powderAward}, " +
                $"round box/run/stand={roundAtBox}/{roundRun}/{roundIdle}, points={hand.Score.Points - start}, local={last:F2}");
        }
    }
}
