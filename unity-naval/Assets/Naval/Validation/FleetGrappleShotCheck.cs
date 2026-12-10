using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator RunGrappleShot(Mouse mouse)
        {
            yield return CheckOpenSeaGrapple(mouse);
            yield return CheckAttributedAIGrapple(false);
            yield return CheckAttributedAIGrapple(true);
        }

        IEnumerator CheckOpenSeaGrapple(Mouse mouse)
        {
            type = ShipType.Sloop;
            game.StartFleetBattle(1, false);
            Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                int starboard = StarboardGun(Ship);
                int port = Array.FindIndex(Ship.Rig.Guns, gun => Vector3.Dot(gun.forward, Ship.transform.right) < -.7f);
                Require(starboard >= 0 && port >= 0 && LoadHook(Ship, starboard) && Ship.TryLoad(port, CannonAmmo.Powder) &&
                    !Ship.TryLoad(port, CannonAmmo.Grapple),
                    "only one cannon can hold a hook and the other can still be primed");
                Ship.PlaceAtSea(new Vector3(920, 0, -280), 0);
                Physics.SyncTransforms();
                yield return ApproachGun(Ship.Rig.Guns[starboard]);
                var before = SnapshotCannonPoints();
                int friendly = game.FriendlyTickets, hostile = game.EnemyTickets;
                yield return UseKey(Key.E);
                Require(Crew.IsAiming, "player sights the loaded standard gun");
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                yield return WaitForBroadsideDischarge(Ship, starboard);
                var shot = Ship.GetComponentInChildren<GrappleTether>();
                Require(shot && Ship.GrappleInFlight && shot.Operator == Crew && shot.Source == Ship &&
                    shot.GunIndex == starboard && Vector3.Distance(shot.Muzzle.position, shot.Origin) < .12f,
                    "left click launches the player's hook from the ordinary starboard gun");
                var early = shot.transform.position;
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                yield return null;
                yield return null;
                var middle = shot.transform.position;
                Require(!Ship.TryLoad(port, CannonAmmo.Grapple) && !Ship.Fire(port, 0f, 0f, Crew) && Ship.GetGunLoad(port) == CannonAmmo.Powder,
                    "the other primed gun cannot take a second hook while the first is in flight");
                yield return Frames(3);
                var late = shot.transform.position;
                Require(Ship.GrappleInFlight && Ship.GetComponentsInChildren<GrappleTether>().Single() == shot &&
                    shot.GunIndex == starboard,
                    "attempts at both cannons leave only the original airborne projectile");
                RequireCannonPoints(before, null, 0, null, "in-flight requests do not debit or credit any sailor");
                float firstSlope = (middle.y - early.y) / HorizontalCannonRange(early, middle);
                float secondSlope = (late.y - middle.y) / HorizontalCannonRange(middle, late);
                var trail = shot.FlightTrail;
                Require(HorizontalCannonRange(early, middle) > 2f && HorizontalCannonRange(middle, late) > 2f &&
                    secondSlope < firstSlope - .015f && shot.GetComponent<MeshRenderer>().enabled &&
                    trail && trail.enabled && trail.emitting && trail.sharedMaterial && trail.startWidth > 0f &&
                    trail.time is > 0f and < .5f && trail.positionCount >= 2,
                    $"the visible grapnel follows a downward-curving arc ({firstSlope:F3} to {secondSlope:F3}) with a short live trail");

                // Freeze this real shot so both views document the same renderable state.
                float previousScale = Time.timeScale;
                try
                {
                    Time.timeScale = 0;
                    Vector3 centre = Vector3.Lerp(shot.Origin, late, .54f);
                    Vector3 side = Vector3.Cross(Vector3.up, late - shot.Origin).normalized;
                    float width = Vector3.Distance(shot.Origin, late);
                    yield return WreckPhoto("3v3-open-sea-grapple-flight",
                        centre + side * (width * .80f) + Vector3.up * 3f, centre);
                    yield return WreckPhoto("3v3-open-sea-grapple-flight-detail",
                        late + side * 4.5f + Vector3.up * 1.2f, late + (shot.Origin - late).normalized * 1.2f);
                }
                finally { Time.timeScale = previousScale; }
                for (int i = 0; Ship.GrappleInFlight && i < 60; i++) yield return null;
                Require(Ship.GrappleReady && !Ship.IsLoaded(starboard) && Ship.CanLoad(port, CannonAmmo.Grapple),
                    "miss releases the ship and keeps each cannon's ammunition state");
                RequireCannonPoints(before, Crew, -20, null, "empty-sea miss once for the actual player");
                var afterMiss = SnapshotCannonPoints();
                var target = game.Ships[4];
                yield return UseKey(Key.E);
                var direction = GrappleLane(target, starboard, 32f);
                Require(LoadHook(Ship, starboard), "the missed gun requires another powder and hook");
                yield return ApproachGun(Ship.Rig.Guns[starboard]);
                yield return UseKey(Key.E);
                var angles = GunTestAngles(Ship.Rig.Guns[starboard], direction);
                yield return SwivelMouse(mouse, new Vector2(angles.x / .10f, angles.y / .085f));
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                yield return WaitForBroadsideDischarge(Ship, starboard);
                var caught = Ship.GetComponentInChildren<GrappleTether>();
                Require(caught && caught.Operator == Crew && caught.GunIndex == starboard && Ship.GrappleInFlight,
                    "manual fire from the resupplied ordinary cannon uses the selected sightline");
                for (int i = 0; Ship.GrappleInFlight && i < 60; i++) yield return null;
                Require(Ship.BoardingOpponent == target && target.BoardingOpponent == Ship && !caught.FlightTrail.enabled &&
                    game.FriendlyTickets == friendly && game.EnemyTickets == hostile,
                    "the player's real hook catches the target, switches to its attached rope and leaves team tickets intact");
                RequireCannonPoints(afterMiss, Crew, 100, null, "physical grapple hit by the player alone");
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator StandAtTestSwivel(int index)
        {
            var station = Ship.transform.InverseTransformPoint(Ship.Rig.SwivelGuns[index].Station.position);
            Fixture(Ship.Company.DeckPaths.ClosestFoot(station - Vector3.up * .9f, weatherDeck: true));
            yield return HoldRouteCheck.FaceAfterApproach(game, Ship.Rig.SwivelGuns[index].Barrel);
        }

        IEnumerator CheckAttributedAIGrapple(bool snatch)
        {
            game.StartFleetBattle(1, false);
            Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                var ai = game.Ships[4];
                var rival = game.Ships[5];
                Vector3 centre = new(920f, 0f, -280f);
                Ship.PlaceAtSea(centre, 0f);
                ai.PlaceAtSea(centre + Vector3.right * 34f, 180f);
                Physics.SyncTransforms();

                int friendly = game.FriendlyTickets, hostile = game.EnemyTickets;
                ai.Company.enabled = true;
                for (int i = 0; !ai.GrappleInFlight && i < 2000; i++) yield return null;
                var shot = ai.GetComponentInChildren<GrappleTether>();
                Require(shot && ai.GrappleInFlight && shot.Source == ai && shot.Operator is CrewMate hand &&
                    ai.Company.Mates.Contains(hand) && hand.Health > 0, "the automatic launcher attributes the real shot to a living sailor on that ship");
                // Other live gunners can already have round shot in the air when the hook
                // leaves. Pause those independent awards while checking only hook attribution.
                var unrelatedShots = FindObjectsByType<RoundShot>(FindObjectsSortMode.None);
                foreach (var ball in unrelatedShots) ball.enabled = false;
                var before = SnapshotCannonPoints();
                var gunner = shot.Operator;
                ai.Company.enabled = false;
                if (snatch)
                {
                    // Claim the pirate ship from its other side while the scored navy hook is still airborne.
                    rival.PlaceAtSea(centre - Vector3.right * 18f, 0f);
                    Physics.SyncTransforms();
                    var mark = Ship.Rig.LeakOutside[1];
                    Require(LaunchFixtureHook(rival, 1) && rival.TryAttachGrapple(Ship, 1, mark.position, mark.forward),
                        "a second navy ship claims the target before the first projectile strikes");
                }
                for (int i = 0; ai.GrappleInFlight && i < 60; i++) yield return null;
                if (snatch)
                {
                    Require(!ai.IsBoarding && !ai.GrappleInFlight && ai.GrappleReady && Ship.BoardingOpponent == rival,
                        "the real incoming hook is rejected by the already attached target and leaves its cannon empty");
                    shot.Miss();
                    shot.Release();
                    RequireCannonPoints(before, gunner, -20, null, "one AI miss even after repeated retirement calls");
                }
                else
                {
                    Require(ai.BoardingOpponent == Ship && Ship.BoardingOpponent == ai, "the automatic projectile physically attaches to the pirate ship");
                    RequireCannonPoints(before, gunner, 100, null, "successful AI hook credits only its actual operator");
                }
                Require(game.FriendlyTickets == friendly && game.EnemyTickets == hostile, "AI grapple scoring leaves both teams' tickets intact");
                foreach (var ball in unrelatedShots) if (ball) ball.enabled = true;
            }
            game.ReturnToMenu();
            yield return null;
        }
    }
}
