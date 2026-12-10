using System;
using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        public static void BeginHelmSail(NavalGame session, string directory)
        {
            var check = session.gameObject.AddComponent<FleetCheck>();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-helm-grip-check") >= 0)
            {
                check.StartCheck(session, directory, "helm-grip-check", "Brigantine helm grip", check.RunHelmGrip());
                return;
            }
            check.StartCheck(session, directory, "helm-sail-check", "Helm sail and anchor", check.RunHelmSail());
        }

        IEnumerator RunHelmSail()
        {
            yield return null;
            foreach (var choice in new[] { ShipType.Sloop, ShipType.Brigantine })
            {
                type = choice;
                yield return OpenDuelSetup();
                game.Menu.GetShipButton(type).Select();
                yield return KeyTap(Key.Enter);
                Require(game.IsInMenu && game.SelectedType == type, "keyboard selected the requested ship");
                game.Menu.StartButton.Select();
                yield return KeyTap(Key.Enter);
                // Isolate helm controls from opposing fire and company orders.
                using (new AcceptanceCompanyFixture(Ship, game.Navy))
                    yield return CheckHelmSailVoyage();
                game.ReturnToMenu();
                yield return new WaitForEndOfFrame();
                yield return null;
            }
            yield return CheckNavySailOrders();
        }

        IEnumerator CheckNavySailOrders()
        {
            game.StartVoyage();
            var navy = game.Navy;
            Require(Ship.Anchored && navy.Anchored && navy.Company.Captain is CrewMate,
                "both ships start at anchor with an AI captain aboard the navy ship");
            using (new AcceptanceCompanyFixture(Ship))
            {
                // Keep the player at anchor and allow the navy's regular helm and gunnery orders to run.
                bool weighed = false, stopped = false;
                for (int frame = 0; frame < 1000 && !game.IsGameOver; frame++)
                {
                    yield return null;
                    weighed |= navy.SailStep > 0 && !navy.Anchored && navy.Speed > .3f;
                    if (weighed && navy.Company.ShotsFired > 0 && navy.Anchored && navy.Speed < .03f)
                    {
                        stopped = true;
                        break;
                    }
                }
                Require(weighed && stopped && navy.SailStep == 0 && Ship.Anchored,
                    $"navy captain sailed then furled and anchored on broadside: made way={weighed}, " +
                    $"AI shots={navy.Company.ShotsFired}, sail={navy.SailStep}, speed={navy.Speed:F2} m/s");
            }
        }

        IEnumerator CheckHelmSailVoyage()
        {
            yield return new WaitForEndOfFrame();
            Require(!game.IsInMenu && !game.IsCombatTest && Ship.Definition.Type == type && Crew.ReadDeviceInput,
                "normal menu voyage uses the selected ship and live device controls");
            var sails = Ship.Rig.transform.Cast<Transform>()
                .Where(part => part.name.StartsWith("Sail", StringComparison.Ordinal)).ToArray();
            Require(sails.Length == (Small ? 2 : 4) && sails.All(sail =>
                sail.TryGetComponent<MeshRenderer>(out var renderer) && renderer.enabled && renderer.gameObject.activeInHierarchy &&
                sail.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh && filter.sharedMesh.vertexCount > 3),
                $"found {sails.Length} actual imported sail meshes");
            var start = Ship.transform.position;
            CheckHelmSailState(0, "fresh voyage");
            CheckHelmCanvas(sails, .12f);
            Require(Ship.Speed < .01f, $"fresh voyage speed is {Ship.Speed:F2} m/s");
            yield return TakeWheelFromSide();
            var helmFoot = CrewOnShip;
            var helmEye = Ship.transform.InverseTransformPoint(game.MainCamera.transform.position);
            CheckHelmSailHint(0);

            yield return KeyTap(Key.S);
            yield return KeyTap(Key.Space);
            yield return new WaitForEndOfFrame();
            CheckHelmSailState(0, "S below minimum and Space at the wheel");
            Require(Crew.IsAtHelm && !Crew.IsJumping && HorizontalTravel(start, Ship.transform.position) < .10f,
                "Space neither jumped nor moved the stopped ship");

            Keyboard(Key.W);
            yield return null;
            yield return ObserveSailDelay(Time.timeAsDouble, 0, 1, sails, start);
            yield return HoldKeys(33, Key.W);
            yield return new WaitForEndOfFrame();
            CheckHelmSailState(1, "holding the first W changed exactly one step");
            CheckHelmSailHint(1);
            CheckHelmCanvas(sails, .56f);
            float halfSpeed = Ship.Speed;
            Require(halfSpeed > .6f && HorizontalTravel(start, Ship.transform.position) > .45f,
                $"half sail weighed anchor and made way at {halfSpeed:F2} m/s");
            yield return HoldKeys(2);

            yield return KeyTap(Key.W);
            yield return new WaitForEndOfFrame();
            CheckHelmSailHint(1, 2);
            yield return HoldKeys(38);
            yield return new WaitForEndOfFrame();
            CheckHelmSailState(2, "a second W raised full sail");
            CheckHelmSailHint(2);
            CheckHelmCanvas(sails, 1f);
            Require(Ship.Speed > halfSpeed + .35f, $"full sail continued to accelerate past {halfSpeed:F2} m/s to {Ship.Speed:F2} m/s");
            yield return KeyTap(Key.W);
            yield return KeyTap(Key.Space);
            yield return new WaitForEndOfFrame();
            CheckHelmSailState(2, "W at the maximum and Space underway");
            Require(Crew.IsAtHelm && !Crew.IsJumping, "Space underway did not end helm operation or jump");
            yield return PhotographGameCamera("helm-sail-full-" + type, withHud: true);

            float priorCourse = Ship.Course;
            yield return HoldKeys(24, Key.D);
            Require(Ship.Rudder > .5f, $"D moved rudder right to {Ship.Rudder:F2}");
            yield return HoldKeys(36, Key.A);
            Require(Ship.Rudder < -.5f && Mathf.Abs(Mathf.DeltaAngle(priorCourse, Ship.Course)) > .2f,
                $"A moved rudder left to {Ship.Rudder:F2} and the ship turned");
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            CheckHelmSailState(2, "A/D steering preserved full sail and raised anchor");

            Keyboard(Key.S);
            yield return null;
            yield return ObserveSailDelay(Time.timeAsDouble, 2, 1, sails, start);
            yield return HoldKeys(18, Key.S);
            yield return new WaitForEndOfFrame();
            CheckHelmSailState(1, "holding the first S reefed only one step without anchoring");
            CheckHelmCanvas(sails, .56f);
            yield return HoldKeys(2);
            Keyboard(Key.S);
            yield return null;
            yield return ObserveSailDelay(Time.timeAsDouble, 1, 0, sails, start);
            yield return HoldKeys(1);
            yield return new WaitForEndOfFrame();
            CheckHelmSailState(0, "a second S stowed the sails and dropped anchor");
            float brakingSpeed = Ship.Speed;
            yield return HoldKeys(65);
            yield return new WaitForEndOfFrame();
            Require(brakingSpeed > .45f && Ship.Speed < .03f,
                $"anchored ship braked from {brakingSpeed:F2} m/s to {Ship.Speed:F2} m/s");
            CheckHelmCanvas(sails, .12f);
            var stop = Ship.transform.position;
            yield return HoldKeys(12);
            Require(HorizontalTravel(stop, Ship.transform.position) < .12f, "the stopped hull stayed at anchor");

            yield return CheckSimplePauseControls(Small ? "1v1-esc-pause-sloop" : null);
            yield return new WaitForEndOfFrame();
            CheckHelmSailHint(0);

            Keyboard(Key.W);
            yield return null;
            double firstOrder = Time.timeAsDouble;
            yield return new WaitForEndOfFrame();
            CheckHelmSailHint(0, 1);
            yield return HoldKeys(6);
            Keyboard(Key.S);
            yield return null;
            double secondOrder = Time.timeAsDouble;
            yield return new WaitForEndOfFrame();
            CheckHelmSailHint(0, 0);
            yield return HoldKeys(1);
            yield return KeyTap(Key.E);
            yield return new WaitForEndOfFrame();
            Require(!Crew.IsAtHelm && Crew.StationName.Length == 0, "keyboard E left the helm");
            var prompt = game.transform.Find("航海界面/航行界面/操作提示/当前操作").GetComponent<TMP_Text>();
            string remaining = prompt.isActiveAndEnabled ? prompt.GetParsedText() : "";
            Require(!remaining.Contains("A/D 转舵") && !remaining.Contains("W 加速") && !remaining.Contains("S 减速") &&
                !remaining.Contains("E 离开"), $"leaving the helm cleared its controls, remaining HUD='{remaining}'");
            CheckHelmPosition(helmFoot, helmEye, "released");
            yield return ObserveSailDelay(firstOrder, 0, 1, sails, stop);
            yield return ObserveSailDelay(secondOrder, 1, 0, null, stop);
            // Take a side step to clear the wheel pedestal, then walk forward with the former sail key.
            yield return HoldKeys(5, Key.D);
            yield return HoldKeys(2);
            Vector3 foot = CrewOnShip;
            yield return HoldKeys(9, Key.W);
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            Require(!Crew.IsSwimming && HorizontalTravel(foot, CrewOnShip) > .12f,
                $"off-helm W walked {HorizontalTravel(foot, CrewOnShip):F2} m on deck");
            yield return new WaitForSeconds(1f);
            CheckHelmSailState(0, "W after leaving the helm only walks and cannot weigh anchor");
        }

        IEnumerator TakeWheelFromSide()
        {
            // The sloop spawns to starboard of its wheel. On the brigantine, step to port first.
            if (!Small) yield return HoldKeys(3, Key.A);
            yield return HoldKeys(4);
            var hull = Ship.transform;
            var camera = game.MainCamera;
            yield return new WaitForEndOfFrame();
            var label = game.transform.Find("航海界面/航行界面/操作提示/当前操作").GetComponent<TMP_Text>();
            Vector3 helmPosition = Ship.Rig.Helm.position;
            HoldRouteCheck.LookAt(game, camera.transform.position * 2f - helmPosition);
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            string awayHint = label.isActiveAndEnabled ? label.GetParsedText() : "";
            Require(!Crew.Prompt.Contains("掌舵") && !awayHint.Contains("掌舵"),
                $"facing away at the helm hides the action in gameplay and HUD: '{Crew.Prompt}' / '{awayHint}'");
            yield return KeyTap(Key.E);
            Require(!Crew.IsAtHelm && Crew.StationName.Length == 0, "E facing away leaves the nearby helm free");
            HoldRouteCheck.LookAt(game, Ship.Rig.Helm.position - hull.right * .1f);
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            Vector3 foot = CrewOnShip, eye = hull.InverseTransformPoint(camera.transform.position);
            Vector3 heading = hull.InverseTransformDirection(camera.transform.forward);
            Vector3 wheel = camera.WorldToViewportPoint(Ship.Rig.transform.Find("Wheel").position);
            string prompt = label.isActiveAndEnabled ? label.GetParsedText() : "";
            Require((Small ? foot.x : -foot.x) > .20f && wheel.z > 0f && wheel.x > 0f && wheel.x < 1f && wheel.y > 0f && wheel.y < 1f &&
                (Small || wheel.x > .5f), $"approached the visible wheel from {foot:F2}, wheel viewport={wheel:F2}, heading={heading:F2}");
            Require(Crew.Prompt.Contains("掌舵") && prompt.Contains("E") && prompt.Contains("掌舵"),
                $"before E: foot={foot:F2} gameplay prompt='{Crew.Prompt}', visible HUD='{prompt}'");
            yield return KeyTap(Key.E);
            yield return new WaitForEndOfFrame();
            Require(Crew.IsAtHelm && Crew.StationName == "舵轮", $"E took the requested wheel, actual station='{Crew.StationName}'");
            float angle = Vector3.Angle(heading, hull.InverseTransformDirection(camera.transform.forward));
            Require(angle < .25f, $"E preserved the captain's yaw and pitch, angle change {angle:F3} degrees");
            CheckHelmPosition(foot, eye, "entered");
            if (game.IsFleetBattle) yield return PhotographGameCamera("3v3-helm-port-in-place", withHud: true);
            HoldRouteCheck.LookAt(game, camera.transform.position - hull.forward * 10f);
            yield return HoldKeys(8, Key.D);
            yield return new WaitForEndOfFrame();
            string workingHint = label.isActiveAndEnabled ? label.GetParsedText() : "";
            Require(Vector3.Angle(hull.forward, camera.transform.forward) > 150f && Crew.IsAtHelm &&
                Ship.Rudder > .05f && workingHint.Contains("A/D 转舵"),
                $"looking astern keeps the occupied helm, active D input and HUD; rudder={Ship.Rudder:F2}, hint='{workingHint}'");
            HoldRouteCheck.LookAt(game, camera.transform.position + hull.forward * 10f);
            yield return HoldKeys(10);
            yield return new WaitForEndOfFrame();
            Require(Vector3.Angle(hull.forward, camera.transform.forward) < .5f,
                "captain can look forward over the bow from the side of the wheel");
            CheckHelmPosition(foot, eye, "after free look");
        }

        void CheckHelmPosition(Vector3 foot, Vector3 eye, string action)
        {
            var eyeOnDeck = Ship.transform.InverseTransformPoint(game.MainCamera.transform.position);
            Require(Vector3.Distance(CrewOnShip, foot) < .035f && Vector3.Distance(eyeOnDeck, eye) < .035f,
                $"{action} helm at the original deck position: foot drift {Vector3.Distance(CrewOnShip, foot):F3} m, eye drift {Vector3.Distance(eyeOnDeck, eye):F3} m");
        }

        IEnumerator ObserveSailDelay(double issued, int before, int after, Transform[] settledSails, Vector3 anchorPosition)
        {
            if (Crew.IsAtHelm)
            {
                yield return new WaitForEndOfFrame();
                CheckHelmSailHint(before, after);
            }
            float display = .12f + .44f * before;
            bool unchanged = true;
            while (Ship.SailStep == before && Time.timeAsDouble - issued < 1.15)
            {
                unchanged &= Ship.Anchored == (before == 0);
                if (settledSails != null)
                    unchanged &= settledSails.All(sail => Mathf.Abs(sail.localScale.y - display) < .025f);
                if (before == 0)
                    unchanged &= Ship.Speed < .03f && HorizontalTravel(anchorPosition, Ship.transform.position) < .12f;
                yield return null;
            }
            double elapsed = Time.timeAsDouble - issued;
            Require(unchanged && elapsed >= .995 && elapsed <= 1.08 && Ship.SailStep == after && Ship.Anchored == (after == 0),
                $"sail {before}->{after} applied {elapsed:F3} game seconds from the key press; prior sail, anchor and motion held={unchanged}");
        }

        void CheckHelmSailState(int step, string action)
        {
            bool anchored = step == 0;
            Require(Ship.SailStep == step && Ship.Anchored == anchored,
                $"{action}: sail step {Ship.SailStep}, anchored={Ship.Anchored}");
        }

        void CheckHelmCanvas(Transform[] sails, float drop)
        {
            Require(sails.All(sail => Mathf.Abs(sail.localScale.y - drop) < .025f &&
                Mathf.Abs(sail.localScale.x - 1f) < .01f && Mathf.Abs(sail.localScale.z - 1f) < .01f),
                $"imported sails reached drop {drop:F2}: {string.Join(", ", sails.Select(sail => sail.name + "=" + sail.localScale.y.ToString("F2")))}");
        }

        void CheckHelmSailHint(int applied, int? ordered = null)
        {
            int requested = ordered ?? applied;
            string hint = requested switch
            {
                0 => "A/D 转舵   W 加速   E 离开",
                1 => "A/D 转舵   W 加速   S 减速（停船）   E 离开",
                2 => "A/D 转舵   S 减速   E 离开",
                _ => throw new ArgumentOutOfRangeException(nameof(ordered))
            };
            var readout = game.transform.Find("航海界面/航行界面/操作提示/当前操作").GetComponent<TMP_Text>();
            Require(Ship.SailStep == applied && Ship.OrderedSailStep == requested && Crew.IsAtHelm && readout.isActiveAndEnabled &&
                readout.GetParsedText() == hint && readout.preferredWidth <= readout.rectTransform.rect.width,
                $"wheel HUD: sail applied={Ship.SailStep}/{applied}, ordered={Ship.OrderedSailStep}/{requested}, visible='{readout.GetParsedText()}'");
        }
    }
}
