using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        internal IEnumerator CheckBattleLife()
        {
            Require(game.IsInMenu, "fleet crew life starts at the menu");
            game.StartFleetBattle(0, true);
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                yield return null;
                Require(Crew.IsAtHelm && Crew.Health == 100, "fleet helmsman starts occupying the wheel");
                yield return BattleSuicideAndCamera();
                yield return BattleRespawnClocks();
                // The two outer ships on each side were absent from the duel's ladder search.
                // Place the swimmer just beyond reach, then approach and climb using the real controls.
                foreach (int slot in new[] { 0, 2, 3, 4, 5, 1 })
                    yield return BoardBattleShip(game.Ships[slot]);
                yield return BattleDrowning(game.Ships[1]);
            }
            game.ReturnToMenu();
            yield return null;
            Require(game.IsInMenu && !game.Crew, "fleet crew life returns to the selection menu");
            yield return SloopFleetRespawns();
        }

        IEnumerator SloopFleetRespawns()
        {
            game.StartFleetBattle(1, false);
            type = ShipType.Sloop;
            Crew.ReadDeviceInput = false;
            var sloops = game.Ships.Where(vessel => vessel.Definition.Type == ShipType.Sloop).ToArray();
            var mates = sloops.SelectMany(vessel => vessel.Company.Mates).ToArray();
            Vector3[] startingFeet;
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                Crew.TakeDamage(CrewHealth.Maximum);
                foreach (var vessel in sloops) SinkBattleFixture(vessel);
                Require(sloops.Length == 4 && mates.Length == 23 && Crew.IsDead &&
                    sloops.All(vessel => vessel.Flooding.IsSunk) && mates.All(mate => mate.Health == 0),
                    "both fleets' sloops sank with the player and 23 AI waiting to respawn");
                yield return BattleWait(10.4f);
                foreach (var vessel in sloops)
                {
                    var members = game.Scoreboard.Where(row => row.Ship == vessel).Select(row => row.Member).ToArray();
                    Require(!vessel.Flooding.IsSunk && members.Length == 6 && members.All(member =>
                        member.Health == CrewHealth.Maximum && member.transform.parent == vessel.transform &&
                        OnSloopWeatherDeck(vessel, member.transform.localPosition)),
                        $"{vessel.name}: all six sailors returned directly to their home weather deck");
                    float nearest = float.PositiveInfinity;
                    for (int i = 0; i < members.Length; i++)
                    for (int j = 0; j < i; j++)
                    {
                        var delta = members[i].transform.localPosition - members[j].transform.localPosition;
                        nearest = Mathf.Min(nearest, new Vector2(delta.x, delta.z).magnitude);
                    }
                    Require(nearest >= 2f * CrewPlayer.BodyRadius - .01f,
                        $"{vessel.name}: closest two respawned sailors are {nearest:F2}m apart");
                }
                startingFeet = mates.Select(mate => mate.transform.localPosition).ToArray();
            }
            yield return BattleWait(2f);
            foreach (var vessel in sloops)
                Require(mates.Where((mate, i) => mate.AllegianceShip == vessel &&
                    Vector3.Distance(mate.transform.localPosition, startingFeet[i]) > .35f).Any(),
                    $"{vessel.name}: crew resume walking to their stations after respawn");
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator BattleSuicideAndCamera()
        {
            int before = game.FriendlyTickets;
            yield return HoldKeys(18, Key.R);
            Require(Crew.SuicideProgress > .4f && Crew.Health == 100, "holding R builds progress at the wheel");
            yield return HoldKeys(1);
            Require(Crew.SuicideProgress == 0f && !Crew.IsDead, "releasing R cancels the hold");
            yield return HoldKeys(15, Key.R);
            game.SetPaused(true);
            yield return HoldKeys(3, Key.R);
            Require(Crew.SuicideProgress == 0f && Crew.Health == 100, "pausing cancels the partial hold");
            game.SetPaused(false);
            yield return HoldKeys(39, Key.R);
            Require(Crew.Health == 100 && Crew.SuicideProgress > .96f && game.FriendlyTickets == before,
                $"R still alive at 1.95 seconds, progress={Crew.SuicideProgress:F3}");
            yield return HoldKeys(1, Key.R);
            Require(Crew.IsDead && !Crew.IsAtHelm && game.FriendlyTickets == before - 1,
                "two seconds of R cause one death and release the wheel");
            yield return new WaitForEndOfFrame();
            var camera = game.MainCamera.transform;
            var oldRotation = camera.rotation;
            Tick(new CrewCommand { SuicideHeld = true, Look = new Vector2(540f, -400f), Move = Vector2.up });
            yield return new WaitForEndOfFrame();
            Require(Quaternion.Angle(oldRotation, camera.rotation) > 55f && camera.forward.y < -.67f && Crew.IsDead,
                "dead player can turn and tilt the observation camera");
            yield return HoldKeys(1, Key.R, Key.Q);
            yield return new WaitForEndOfFrame();
            string initialDistance = CheckShipMarker(3, "海军1号船", false).GetParsedText();
            Vector3 observed = camera.position;
            Vector3 bodyBefore = Crew.transform.position;
            Quaternion cameraOnCarrier = Quaternion.Inverse(Ship.transform.rotation) * camera.rotation;
            Ship.PlaceAtSea(Ship.SpawnCentre + new Vector3(22f, 0f, 37f), Ship.Course + 25f);
            yield return new WaitForEndOfFrame();
            Require(Crew.transform.parent == Ship.transform &&
                Vector3.Distance(camera.position, observed) > 20f &&
                Vector3.Distance(camera.position - observed, Crew.transform.position - bodyBefore) < 4f &&
                Quaternion.Angle(cameraOnCarrier, Quaternion.Inverse(Ship.transform.rotation) * camera.rotation) < 2f &&
                CameraFollowsBody(camera),
                "the deck corpse and orbit camera move together as the carrier translates and turns");
            Require(CheckShipMarker(3, "海军1号船", false).GetParsedText() != initialDistance,
                "Q distance changes from the moving corpse's position");
            yield return Photograph("3v3-death-camera");
            yield return HoldKeys(1, Key.R);
            yield return BattleWait(13f);
            Require(!Crew.IsDead && Crew.Health == 100 && Crew.transform.parent == Ship.transform &&
                game.FriendlyTickets == before - 1 && Crew.SuicideProgress == 0f,
                "same R press through respawn and two more seconds cannot consume another ticket");
            yield return HoldKeys(2);
        }

        IEnumerator BattleRespawnClocks()
        {
            int before = game.FriendlyTickets;
            var lostMate = Ship.Company.Mates[0];
            var waterPoint = Ship.transform.TransformPoint(Ship.Definition.Beam + 3f, 0f, Ship.Definition.PivotZ);
            waterPoint.y = game.GetComponent<NavalWorld>().SurfaceHeight(waterPoint) - .15f;
            lostMate.transform.position = waterPoint;
            yield return null;
            Require(lostMate.Health == 0 && game.FriendlyTickets == before - 1, "AI entering open water dies immediately");
            Crew.TakeWeaponDamage(100, game.Navy.Company.Mates[0], CrewKillWeapon.Pistol);
            double death = Time.timeAsDouble;
            Crew.TakeDamage(100);
            Require(Crew.IsDead && game.FriendlyTickets == before - 2,
                "weapon death costs one ticket even with a subsequent damage event");
            yield return BattleWait(3f);
            int living = Ship.Company.Mates.Count(mate => mate.Health > 0);
            int atSink = game.FriendlyTickets;
            SinkBattleFixture(Ship);
            var camera = game.MainCamera.transform;
            yield return new WaitForEndOfFrame();
            Require(Ship.Flooding.IsSunk && Crew.IsDead && Ship.Company.Mates.All(mate => mate.Health == 0) &&
                game.FriendlyTickets == atSink - living,
                "sinking counts only living AI aboard and leaves the player's existing death alone");
            Require(Crew.transform.parent != Ship.transform && CameraFollowsBody(camera),
                "when the carrier sinks its corpse floats free and the camera follows it");
            // Look down to keep the camera clear of the waves and submerged wreck while zooming.
            Tick(new CrewCommand { Look = new Vector2(0f, -460f), Zoom = 10f });
            yield return new WaitForEndOfFrame();
            float close = Vector3.Distance(camera.position, Crew.transform.position);
            Tick(new CrewCommand { Zoom = -12f });
            yield return HoldKeys(20);
            yield return new WaitForEndOfFrame();
            Require(CameraFollowsBody(camera) && Vector3.Distance(camera.position, Crew.transform.position) > close + .8f,
                "the floating corpse remains the orbit target through scroll zoom");
            lostMate.HandleFleetSinking();
            Crew.HandleFleetSinking(Ship);
            Require(game.FriendlyTickets == atSink - living, "repeated sinking notification cannot charge a second ticket");
            yield return BattleWait(7.3f);
            Require(Time.timeAsDouble - death >= 10 && Crew.IsDead && Crew.RespawnSecondsRemaining == 0f &&
                Ship.Flooding.IsSunk && Ship.RespawnSecondsRemaining > 1f,
                "elapsed personal ten seconds still waits for the independently sunk home ship");
            yield return BattleWait(3.1f);
            yield return new WaitForEndOfFrame();
            CheckCrewEye("3v3 respawn after sinking");
            Require(!Ship.Flooding.IsSunk && Crew.Health == 100 && Crew.transform.parent == Ship.transform &&
                Ship.Company.Mates.All(mate => mate.Health == 100) &&
                Mathf.Abs(Vector3.Dot(camera.forward, Crew.transform.up)) < .2f,
                "ship and crew respawn once both clocks expire and restore the living camera");
        }

        bool CameraFollowsBody(Transform camera)
        {
            Vector3 toBody = Crew.transform.position + Crew.transform.up * .32f - camera.position;
            return toBody.sqrMagnitude < 5.5f * 5.5f && Vector3.Dot(camera.forward, toBody.normalized) > .78f;
        }

        static void SinkBattleFixture(NavalShip vessel)
        {
            // Jump to the final water level and run the normal ship, crew and scoring subscriptions.
            vessel.Flooding.SendMessage("SetWater", vessel.Flooding.SinkingHeight, SendMessageOptions.RequireReceiver);
        }

        IEnumerator BoardBattleShip(NavalShip vessel)
        {
            var ladder = vessel.Definition.Data.boardingLadders[0];
            var outward = Vector3.right * Mathf.Sign(ladder.bottom.x);
            Vector3 staging = vessel.transform.TransformPoint(ladder.bottom + outward * 1.35f);
            staging.y = game.GetComponent<NavalWorld>().SurfaceHeight(staging) - .12f;
            var motor = Crew.GetComponent<CharacterController>();
            motor.enabled = false;
            Crew.transform.position = staging;
            motor.enabled = true;
            Physics.SyncTransforms();
            Tick();
            Require(Crew.IsSwimming, $"swimming outside {vessel.name} ({vessel.IsPirate})");
            yield return FaceLadder(vessel, ladder);
            for (int i = 0; i < 65 && Crew.IsSwimming; i++)
            {
                Vector3 toward = vessel.transform.TransformPoint(ladder.bottom) - Crew.transform.position;
                yield return HoldKeys(1, TowardKey(toward));
            }
            Require(Crew.IsClimbing && Crew.transform.parent == vessel.transform,
                $"swimming approach grips {vessel.name} ({vessel.IsPirate}) ladder");
            Keyboard(Key.W);
            for (int i = 0; i < 120 && Crew.IsClimbing; i++) yield return null;
            yield return HoldKeys(1);
            Require(!Crew.IsSwimming && !Crew.IsClimbing && !Crew.IsDead && Crew.transform.parent == vessel.transform &&
                Crew.AllegianceShip == Ship && Vector3.Distance(Crew.transform.localPosition, ladder.landing) < .7f,
                $"climbed onto {vessel.name} ({vessel.IsPirate}) and kept original allegiance");
        }

        IEnumerator BattleDrowning(NavalShip carrier)
        {
            Vector3 prior = Crew.transform.position;
            SinkBattleFixture(Ship);
            Require(!Crew.IsDead && !Crew.IsSwimming && Crew.transform.parent == carrier.transform &&
                Vector3.Distance(prior, Crew.transform.position) < .02f,
                "loss of the home ship leaves its living player on the other ship");
            // Sink away from the berth so the relaunch cannot put a ladder under the swimmer.
            carrier.PlaceAtSea(carrier.SpawnCentre + Vector3.forward * 40f, carrier.Course);
            SinkBattleFixture(carrier);
            double entry = Time.timeAsDouble;
            int atEntry = game.FriendlyTickets;
            Require(Crew.IsSwimming && Crew.Health == 100 && Crew.transform.parent != carrier.transform &&
                Crew.SwimSecondsRemaining > 19.9f, "loss of the current carrier releases the player alive into the sea");
            Vector3 start = Crew.transform.position;
            yield return HoldKeys(16, Key.W);
            yield return HoldKeys(1);
            Require(Crew.IsSwimming && Vector3.ProjectOnPlane(Crew.transform.position - start, Vector3.up).magnitude > 1f,
                "player swims under real input while the home ship is sunk");
            Time.timeScale = 4f;
            double lastSwim = Time.timeAsDouble;
            for (int i = 0; i < 500 && Crew.IsSwimming; i++)
            {
                lastSwim = Time.timeAsDouble;
                yield return null;
            }
            double drowned = Time.timeAsDouble;
            float clockStep = Time.deltaTime;
            Time.timeScale = 1f;
            Require(Crew.IsDead && drowned - entry >= 20d - .001 && drowned - entry <= 20d + clockStep + .002 &&
                lastSwim - entry >= 20d - clockStep - .002 && !Ship.Flooding.IsSunk &&
                game.FriendlyTickets == atEntry - 1,
                $"swam continuously for {drowned-entry:F2}s through the home relaunch, drowning cost one ticket");
            yield return new WaitForEndOfFrame();
            Require(Crew.transform.parent != carrier.transform && CameraFollowsBody(game.MainCamera.transform),
                "drowning leaves the observation camera centered at the floating corpse");
            yield return BattleWait(10.4f);
            Require(!Crew.IsDead && Crew.Health == 100 && Crew.transform.parent == Ship.transform,
                "drowned player respawns on the original ship");
        }

        static IEnumerator BattleWait(float gameSeconds)
        {
            double until = Time.timeAsDouble + gameSeconds;
            float prior = Time.timeScale;
            Time.timeScale = 4f;
            try
            {
                for (int frame = 0; frame < 600 && Time.timeAsDouble < until; frame++) yield return null;
            }
            finally { Time.timeScale = prior; }
        }
    }
}
