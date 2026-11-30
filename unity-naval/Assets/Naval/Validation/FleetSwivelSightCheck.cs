using System;
using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        void RequireSwivelApproach(int index)
        {
            Require(!Crew.IsSwimming && Crew.StationName.Length == 0 && Crew.Prompt.Contains("E") &&
                Crew.Prompt.Contains("旋转炮") && !Crew.Prompt.Contains("F") && !Crew.Prompt.Contains("G"),
                $"on deck by {Ship.Rig.SwivelGuns[index].Station.name} at {Crew.transform.localPosition:F2}, prompt='{Crew.Prompt}'");
        }

        IEnumerator EnterTestSwivel(int index)
        {
            RequireSwivelApproach(index);
            yield return UseKey(Key.E);
            Require(Crew.IsSwivelAiming && Crew.AimedSwivelIndex == index && !Crew.IsAiming,
                $"E takes {Ship.Rig.SwivelGuns[index].Station.name}, actual post={Crew.StationName}, index={Crew.AimedSwivelIndex}");
        }

        IEnumerator CheckSwivelStationSelection()
        {
            for (int index = 0; index < Ship.Rig.SwivelGuns.Length; index++)
            {
                var swivel = Ship.Rig.SwivelGuns[index];
                StandAtTestSwivel(index);
                yield return EnterTestSwivel(index);
                CheckSwivelOptics(swivel);
                yield return UseKey(Key.E);
                Require(Crew.StationName.Length == 0 && !game.GetComponent<VoyageHud>().IsSwivelSightVisible,
                    $"E releases {swivel.Station.name} back to the deck");
                if (!Small) continue;
                var gun = Ship.Rig.Guns.OrderBy(g => Vector3.Distance(g.position, swivel.Station.position)).First();
                Require(Vector3.Distance(gun.position, swivel.Station.position) < 1.5f,
                    $"{gun.name} and {swivel.Station.name} are genuinely adjacent");
                ApproachGun(gun);
                Require(Crew.Prompt.Contains("舷炮") && !Crew.Prompt.Contains("旋转炮"),
                    $"on deck by {gun.name}, prompt='{Crew.Prompt}'");
                yield return UseKey(Key.E);
                CheckGunView(gun, 0f, 0f);
                yield return UseKey(Key.E);
                Require(Crew.StationName.Length == 0 && !ReticleVisible, $"E also releases the adjacent {gun.name}");
            }
        }

        IEnumerator CheckManualSwivel(Mouse mouse, ShipType choice)
        {
            type = choice;
            bool starboard = choice == ShipType.Sloop;
            game.StartFleetBattle(starboard ? 1 : 0, false);
            Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                var target = game.Ships[starboard ? 4 : 3];
                int index = Array.FindIndex(Ship.Rig.SwivelGuns, gun =>
                    Vector3.Dot(Ship.transform.right, gun.RestForward) * (starboard ? 1f : -1f) > .6f);
                Require(index >= 0, $"{choice} has a {(starboard ? "starboard" : "port")} swivel for the input check");
                var gun = Ship.Rig.SwivelGuns[index];
                Vector3 centre = new(920f, 0f, -280f);
                Ship.PlaceAtSea(centre, 0f);
                target.PlaceAtSea(centre + Vector3.right * (starboard ? 37f : -37f), 180f);
                // Keep both poses fixed so measured angular changes come entirely from mouse input.
                Ship.enabled = target.enabled = false;
                Physics.SyncTransforms();
                StandAtTestSwivel(index);
                yield return WaitForGrapple(Ship, Time.timeAsDouble, $"{choice} manual sight initial load");
                yield return CheckSwivelStationSelection();
                StandAtTestSwivel(index);
                var local = target.transform.InverseTransformPoint(gun.Pivot.position);
                var aimPoint = target.transform.TransformPoint(0f, target.Definition.Data.mainDeck - .24f,
                    Mathf.Clamp(local.z, target.Definition.Length * .12f, target.Definition.Length * .88f));
                Require(GrappleTether.TryGetLaunchDirection(gun.Pivot.position, aimPoint, out var aim) &&
                    GrappleTether.TryGetLaunchDirection(gun.MuzzleAtAim(aim), aimPoint, out aim) &&
                    GrappleTether.TryFindContact(Ship, gun.MuzzleAtAim(aim), aim, out var automaticHit, out var wouldCatch) &&
                    wouldCatch == target && automaticHit.distance > 0f && !Ship.IsBoarding && !Ship.GrappleInFlight,
                    "before E the nearby enemy presents a real unobstructed automatic hook shot");
                if (starboard)
                {
                    yield return new WaitForEndOfFrame();
                    RequireSwivelApproach(index);
                    string approachPrompt = SwivelHudPrompt();
                    Require(approachPrompt.Contains("旋转炮") && approachPrompt.Contains("E"),
                        $"the live approach HUD displays '{approachPrompt}'");
                    yield return PhotographGameCamera("3v3-swivel-station-prompt", withHud: true);
                }
                yield return EnterTestSwivel(index);
                Require(Crew.IsSwivelAiming && Crew.AimedSwivelIndex == index && !Ship.TryLaunchAIGrapple() &&
                    !Ship.GrappleInFlight && Ship.GrappleReady, "a ready AI cannot consume the shared hook at the E-occupied swivel");
                foreach (var key in new[] { Key.F, Key.G, Key.Space })
                {
                    yield return UseKey(key);
                    Require(Crew.AimedSwivelIndex == index && Ship.GrappleReady && !Ship.GrappleInFlight,
                        $"{key} leaves the occupied swivel and its ready hook untouched");
                }
                CheckSwivelOptics(gun);
                var rest = SwivelTestAngles(gun.Muzzle.forward);
                yield return SwivelMouse(mouse, new Vector2(35, 0));
                var movedX = SwivelTestAngles(gun.Muzzle.forward);
                float yawPerPixel = Mathf.DeltaAngle(rest.x, movedX.x) / 35f;
                Require(yawPerPixel > .02f && Mathf.Abs(movedX.y - rest.y) < .15f,
                    $"physical mouse horizontal input rotates only the yaw pivot ({rest.x:F2} to {movedX.x:F2} degrees)");
                yield return SwivelMouse(mouse, new Vector2(0, 40));
                var movedY = SwivelTestAngles(gun.Muzzle.forward);
                float pitchPerPixel = (movedY.y - movedX.y) / 40f;
                Require(pitchPerPixel > .02f && Mathf.Abs(Mathf.DeltaAngle(movedX.x, movedY.x)) < .15f,
                    $"physical mouse vertical input elevates the real barrel ({movedX.y:F2} to {movedY.y:F2} degrees)");
                CheckSwivelOptics(gun);
                if (!starboard)
                {
                    // Exercise both stops, then require that the same barrel can reverse away from each stop.
                    yield return SwivelMouse(mouse, new Vector2(4000f, 2000f));
                    var upper = SwivelTestAngles(gun.Muzzle.forward);
                    Require(Mathf.Abs(Mathf.DeltaAngle(upper.x, gun.RestYawDegrees + gun.MaxYawDegrees)) < .15f &&
                        Mathf.Abs(upper.y - gun.MaxPitchDegrees) < .15f, "large port-side input stops at the authored upper traverse limits");
                    yield return SwivelMouse(mouse, new Vector2(-4000f, -2000f));
                    var lower = SwivelTestAngles(gun.Muzzle.forward);
                    Require(Mathf.Abs(Mathf.DeltaAngle(lower.x, gun.RestYawDegrees + gun.MinYawDegrees)) < .15f &&
                        Mathf.Abs(lower.y - gun.MinPitchDegrees) < .15f, "reversed input reaches the opposite yaw and depression stops");
                    yield return PointSwivelWithMouse(mouse, gun, movedY, yawPerPixel, pitchPerPixel);
                    game.SetPaused(true);
                    yield return SwivelMouse(mouse, Vector2.zero, click: true);
                    Require(game.IsPaused && Crew.IsSwivelAiming && !game.GetComponent<VoyageHud>().IsSwivelSightVisible &&
                        !Ship.GrappleInFlight && Vector2.Distance(SwivelTestAngles(gun.Muzzle.forward), movedY) < .1f,
                        "the pause menu hides the sight and suppresses firing while preserving the station and barrel");
                    game.SetPaused(false);
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    Require(Crew.IsSwivelAiming && Crew.AimedSwivelIndex == index, "resume restores the same occupied swivel");
                    CheckSwivelOptics(gun);
                    yield return UseKey(Key.E);
                    Require(!Crew.IsSwivelAiming && !game.GetComponent<VoyageHud>().IsSwivelSightVisible,
                        "E releases the port station and its camera sight");
                    yield return EnterTestSwivel(index);
                }
                // Place the selected enemy well away from the barrel's actual line of fire.
                Vector2 off = new(rest.x + (starboard ? 34f : -34f), 18f);
                yield return PointSwivelWithMouse(mouse, gun, off, yawPerPixel, pitchPerPixel);
                Require(!GrappleTether.TryFindContact(Ship, gun.Muzzle.position, gun.Muzzle.forward, out _, out _) &&
                    Vector3.Angle(gun.Muzzle.forward, aim) > 15f, "manual bore is clear while the capturable enemy remains nearby");
                CheckSwivelOptics(gun);
                var before = SnapshotCannonPoints();
                var launchDirection = gun.Muzzle.forward;
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                var shot = Ship.GetComponentInChildren<GrappleTether>();
                Require(shot && Ship.GrappleInFlight && shot.Operator == Crew && shot.SwivelIndex == index,
                    "left click launched the occupied swivel's real hook");
                for (int frame = 0; frame < 8 && HorizontalCannonRange(shot.Origin, shot.transform.position) < 2f; frame++)
                    yield return null;
                var actual = Vector3.ProjectOnPlane(shot.transform.position - shot.Origin, Vector3.up);
                Require(Vector3.Angle(actual, Vector3.ProjectOnPlane(launchDirection, Vector3.up)) < .3f,
                    "the airborne hook tracks the mouse-selected azimuth instead of steering toward the opponent");
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                Require(Ship.GrappleInFlight && Ship.GetComponentInChildren<GrappleTether>() == shot,
                    "a second left click cannot replace the airborne hook");
                for (int frame = 0; frame < 80 && Ship.GrappleInFlight; frame++) yield return null;
                Require(!Ship.IsBoarding && !target.IsBoarding && Ship.GrappleReloadRemaining > 9.8f,
                    "a player can deliberately miss the enemy in automatic capture range");
                RequireCannonPoints(before, Crew, -20, null, "one physical manual hook miss");
                if (starboard)
                {
                    var missed = SnapshotCannonPoints();
                    double ready = Time.timeAsDouble + Ship.GrappleReloadRemaining;
                    yield return UseKey(Key.E);
                    Require(!Crew.IsSwivelAiming, "E returns the player to walking beside the swivel");
                    yield return EnterTestSwivel(index);
                    yield return PointSwivelWithMouse(mouse, gun, SwivelTestAngles(aim), yawPerPixel, pitchPerPixel);
                    Require(GrappleTether.TryFindContact(Ship, gun.Muzzle.position, gun.Muzzle.forward, out _, out var manualTarget) &&
                        manualTarget == target, "the mouse-driven barrel now has a measured physical path to the hull");
                    CheckSwivelOptics(gun);
                    while (Time.timeAsDouble < ready - .20d) yield return null;
                    yield return SwivelMouse(mouse, Vector2.zero, click: true);
                    Require(!Ship.GrappleInFlight && !Ship.IsBoarding, "left click cannot fire early during the shared cooldown");
                    while (Time.timeAsDouble < ready + .05d && !Ship.GrappleReady) yield return null;
                    Require(Ship.GrappleReady, "the shared hook returns at its original ten-second deadline");
                    Crew.ReadDeviceInput = true;
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    Crew.ReadDeviceInput = false;
                    string prompt = SwivelHudPrompt();
                    Require(prompt.Contains("左键") && prompt.Contains("发射钩爪") && prompt.Contains("E") &&
                        prompt.Contains("离开") && !prompt.Contains("空格") && !prompt.Contains("F") && !prompt.Contains("G"),
                        $"the live HUD renders the ready controls: '{prompt}'");
                    yield return PhotographGameCamera("3v3-manual-swivel-aim", withHud: true);
                    yield return SwivelMouse(mouse, Vector2.zero, click: true);
                    var fired = Ship.GetComponentInChildren<GrappleTether>();
                    Require(fired && fired.Operator == Crew && Ship.GrappleInFlight, "left click fires the reloaded, manually aimed hook");
                    for (int frame = 0; frame < 80 && !Ship.IsBoarding; frame++) yield return null;
                    yield return new WaitForEndOfFrame();
                    Require(Ship.BoardingOpponent == target && target.BoardingOpponent == Ship && !Crew.IsSwivelAiming &&
                        !game.GetComponent<VoyageHud>().IsSwivelSightVisible, "physical attachment closes manual aiming and its HUD");
                    RequireCannonPoints(missed, Crew, 100, null, "a real manual hook hits the sighted hull");
                }
            }
            game.ReturnToMenu();
            yield return null;
        }

        string SwivelHudPrompt()
        {
            var prompt = game.transform.Find("航海界面/航行界面/操作提示/当前操作").GetComponent<TMP_Text>();
            prompt.ForceMeshUpdate();
            return prompt.isActiveAndEnabled ? prompt.GetParsedText() : "";
        }

        Vector2 SwivelTestAngles(Vector3 direction)
        {
            Vector3 p = Ship.transform.InverseTransformDirection(direction);
            return new Vector2(Mathf.Atan2(p.x, p.z), Mathf.Atan2(p.y, new Vector2(p.x, p.z).magnitude)) * Mathf.Rad2Deg;
        }

        IEnumerator PointSwivelWithMouse(Mouse mouse, GalleonRig.SwivelGun gun, Vector2 wanted, float yawScale, float pitchScale)
        {
            for (int i = 0; i < 3; i++)
            {
                var at = SwivelTestAngles(gun.Muzzle.forward);
                var error = new Vector2(Mathf.DeltaAngle(at.x, wanted.x), wanted.y - at.y);
                if (error.magnitude < .15f) break;
                yield return SwivelMouse(mouse, new Vector2(error.x / yawScale, error.y / pitchScale));
            }
            var final = SwivelTestAngles(gun.Muzzle.forward);
            Require(Mathf.Abs(Mathf.DeltaAngle(final.x, wanted.x)) < .3f && Mathf.Abs(final.y - wanted.y) < .3f,
                $"real barrel reached manual azimuth {final.x:F2} and elevation {final.y:F2}");
        }

        IEnumerator SwivelMouse(Mouse mouse, Vector2 delta, bool click = false)
        {
            // A batch player has no OS window to capture. Replay only after the same
            // virtual mouse event has been decoded by the production input reader.
            bool replay = Application.isBatchMode;
            Crew.ReadDeviceInput = !replay;
            var state = new MouseState { delta = delta };
            if (click) state = state.WithButton(MouseButton.Left, true);
            InputSystem.QueueStateEvent(mouse, state);
            if (replay) InputSystem.Update();
            else yield return null;
            var command = CrewCommand.Read();
            var received = mouse.delta.ReadValue();
            Require(Mouse.current == mouse && Vector2.Distance(received, delta) < .1f &&
                Vector2.Distance(command.Look, delta) < .1f && (!click || command.AttackPressed),
                $"physical mouse decoded: expected={delta}, device={received}, command={command.Look}, click={command.AttackPressed}; " +
                $"current={Mouse.current == mouse}, focus={Application.isFocused}, cursor={Cursor.lockState}, batch replay={replay}");
            if (replay) Tick(command);
            InputSystem.QueueStateEvent(mouse, new MouseState());
            yield return null;
            Crew.ReadDeviceInput = false;
            yield return new WaitForEndOfFrame();
        }

        void CheckSwivelOptics(GalleonRig.SwivelGun gun)
        {
            var hud = game.GetComponent<VoyageHud>();
            var camera = game.MainCamera;
            var mark = (RectTransform)game.transform.Find("航海界面/航行界面/旋转炮瞄点/中心瞄点");
            var projected = camera.WorldToScreenPoint(gun.Muzzle.position + gun.Muzzle.forward * NavalShip.GrappleRange);
            Canvas.ForceUpdateCanvases();
            float angle = Vector3.Angle(camera.transform.forward, gun.Muzzle.forward);
            float pixels = mark ? Vector2.Distance(MarkerScreenRect(mark).center, projected) : float.PositiveInfinity;
            Require(hud.IsSwivelSightVisible && !hud.IsGunSightVisible && mark && mark.gameObject.activeInHierarchy &&
                projected.z > 0f && angle < .15f && Vector3.Distance(camera.transform.position, gun.Muzzle.position) < .3f &&
                pixels < 1.5f, $"visible swivel sight agrees with the real muzzle: camera error {angle:F3} degrees, marker error {pixels:F2}px");
        }
    }
}
