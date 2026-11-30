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
                int starboard = Array.FindIndex(Ship.Rig.SwivelGuns, gun => Vector3.Dot(gun.RestForward, Ship.transform.right) > .7f);
                int port = Array.FindIndex(Ship.Rig.SwivelGuns, gun => Vector3.Dot(gun.RestForward, Ship.transform.right) < -.7f);
                Require(starboard >= 0 && port >= 0, "3v3 player can visit both model swivel stations");
                Ship.PlaceAtSea(new Vector3(920, 0, -280), 0);
                Physics.SyncTransforms();
                StandAtTestSwivel(starboard);
                yield return WaitForGrapple(Ship, Time.timeAsDouble, "3v3 open sea initial load");
                Tick();
                var before = SnapshotCannonPoints();
                int friendly = game.FriendlyTickets, hostile = game.EnemyTickets;
                yield return EnterTestSwivel(starboard);
                Require(game.Ships.Where(s => !s.IsPirate).All(s => Vector3.Distance(s.transform.position, Ship.transform.position) > 100),
                    "all three enemies are beyond hook range for the empty-sea shot");
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                var shot = Ship.GetComponentInChildren<GrappleTether>();
                Require(shot && Ship.GrappleInFlight && shot.Operator == Crew && shot.Source == Ship &&
                    shot.SwivelIndex == starboard && Vector3.Distance(shot.Muzzle.position, shot.Origin) < .12f,
                    "left click launches the player's shared hook from the starboard muzzle");
                var early = shot.transform.position;
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                yield return null;
                yield return null;
                var middle = shot.transform.position;
                yield return UseKey(Key.E);
                Require(!Crew.IsSwivelAiming, "E leaves the firing station with its hook in flight");
                StandAtTestSwivel(port);
                yield return EnterTestSwivel(port);
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                var late = shot.transform.position;
                Require(Ship.GrappleInFlight && Ship.GetComponentsInChildren<GrappleTether>().Single() == shot &&
                    shot.SwivelIndex == starboard,
                    "clicks at both occupied swivels leave only the original airborne projectile");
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
                Require(!Ship.GrappleInFlight && !Ship.IsBoarding && Ship.GrappleReloadRemaining > 9.8f,
                    "the missed physical shot starts a ten-second ship-wide reload");
                RequireCannonPoints(before, Crew, -20, null, "empty-sea miss once for the actual player");
                var afterMiss = SnapshotCannonPoints();
                double readyAt = Time.timeAsDouble + Ship.GrappleReloadRemaining;

                var target = game.Ships[4];
                yield return UseKey(Key.E);
                while (Time.timeAsDouble < readyAt - 1.2d) yield return null;
                var direction = GrappleLane(target, starboard, 32f);
                StandAtTestSwivel(starboard);
                yield return EnterTestSwivel(starboard);
                yield return PointSwivelWithMouse(mouse, Ship.Rig.SwivelGuns[starboard], SwivelTestAngles(direction), .16f, .12f);
                while (Time.timeAsDouble < readyAt - .20d) yield return null;
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                Require(!Ship.GrappleReady && !Ship.GrappleInFlight && !Ship.IsBoarding,
                    "left click just before the ten-second reload cannot fire at the sighted enemy");
                while (!Ship.GrappleReady && Time.timeAsDouble < readyAt + .1d) yield return null;
                Require(Ship.GrappleReady && Math.Abs(Time.timeAsDouble - readyAt) <= Step + .001d,
                    "both swivels share the same ten-second readiness deadline");
                RequireCannonPoints(afterMiss, null, 0, null, "a rejected loading input does not score");
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                var caught = Ship.GetComponentInChildren<GrappleTether>();
                Require(caught && caught.Operator == Crew && caught.SwivelIndex == starboard && Ship.GrappleInFlight,
                    "the reloaded player swivel launches at the enemy selected from this side");
                for (int i = 0; Ship.GrappleInFlight && i < 60; i++) yield return null;
                Require(Ship.BoardingOpponent == target && target.BoardingOpponent == Ship && !caught.FlightTrail.enabled &&
                    game.FriendlyTickets == friendly && game.EnemyTickets == hostile,
                    "the player's real hook catches the target, switches to its attached rope and leaves team tickets intact");
                RequireCannonPoints(afterMiss, Crew, 100, null, "physical grapple hit by the player alone");
            }
            game.ReturnToMenu();
            yield return null;
        }

        void StandAtTestSwivel(int index)
        {
            var station = Ship.transform.InverseTransformPoint(Ship.Rig.SwivelGuns[index].Station.position);
            Fixture(Ship.Company.DeckPaths.ClosestFoot(station - Vector3.up * .9f, weatherDeck: true));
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
                yield return WaitForGrapple(ai, Time.timeAsDouble, "AI test swivel load");
                var before = SnapshotCannonPoints();
                int friendly = game.FriendlyTickets, hostile = game.EnemyTickets;
                ai.Company.enabled = true;
                for (int i = 0; !ai.GrappleInFlight && i < 15; i++) yield return null;
                var shot = ai.GetComponentInChildren<GrappleTether>();
                Require(shot && ai.GrappleInFlight && shot.Source == ai && shot.Operator is CrewMate hand &&
                    ai.Company.Mates.Contains(hand) && hand.Health > 0, "the automatic launcher attributes the real shot to a living sailor on that ship");
                var gunner = shot.Operator;
                ai.Company.enabled = false;
                if (snatch)
                {
                    // Claim the pirate ship from its other side while the scored navy hook is still airborne.
                    rival.PlaceAtSea(centre - Vector3.right * 18f, 0f);
                    Physics.SyncTransforms();
                    var mark = Ship.Rig.LeakOutside[1];
                    Require(rival.TryAttachGrapple(Ship, 1, mark.position, mark.forward),
                        "a second navy ship claims the target before the first projectile strikes");
                }
                for (int i = 0; ai.GrappleInFlight && i < 60; i++) yield return null;
                if (snatch)
                {
                    Require(!ai.IsBoarding && !ai.GrappleInFlight && !ai.GrappleReady && Ship.BoardingOpponent == rival,
                        "the real incoming hook is rejected by the already attached target and starts reloading");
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
            }
            game.ReturnToMenu();
            yield return null;
        }
    }
}
