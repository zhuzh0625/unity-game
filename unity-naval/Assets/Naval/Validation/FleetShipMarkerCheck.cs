using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckShipMarkers()
        {
            Require(game.IsInMenu, "ship marker checks start from the fleet menu");
            type = ShipType.Brigantine;
            game.StartFleetBattle(0, true);
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
                yield return CheckFleetShipMarkers();
            game.ReturnToMenu();
            yield return new WaitForEndOfFrame();
            yield return null;

            type = ShipType.Sloop;
            yield return SelectDuelShip(type);
            Click(game.Menu.StartButton);
            using (new AcceptanceCompanyFixture(Ship, game.Navy))
                yield return CheckDuelShipMarkers();
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator CheckFleetShipMarkers()
        {
            yield return CheckInitialFleetMarkers();
            var ally = game.Ships[1];
            var behind = game.Ships[2];
            var enemy = game.Ships[3];
            var outside = game.Ships[4];
            Vector3 origin = Ship.SpawnCentre;
            ally.PlaceAtSea(origin + new Vector3(-39f, 0f, 95f), 0f);
            behind.PlaceAtSea(origin + new Vector3(-44f, 0f, -135f), 0f);
            outside.PlaceAtSea(origin + new Vector3(175f, 0f, 35f), 180f);
            Vector3 enemyPosition = origin + new Vector3(45f, 0f, 115f);
            enemy.PlaceAtSea(enemyPosition, 180f);
            StageShipMarkerCamera(origin);
            yield return new WaitForEndOfFrame();
            Require(NoVisibleShipMarkers(), "ship identities are hidden without Q");
            Require(NoVisibleBaseMarkers(), "both bases are hidden without Q");

            yield return HoldKeys(2, Key.Q);
            yield return new WaitForEndOfFrame();
            var friendlyLabel = CheckShipMarker(1, "海盗2号船", true);
            var enemyLabel = CheckShipMarker(3, "海军1号船", false);
            var behindLabel = CheckShipMarker(2, "海盗3号船", true);
            var outsideLabel = CheckShipMarker(4, "海军2号船", false);
            CheckShipMarkerAbove(friendlyLabel, ally);
            CheckShipMarkerAbove(enemyLabel, enemy);
            Require(!ShipMarkerVisible(0) && !ShipDirectionVisible(1) && !ShipDirectionVisible(3),
                "the current carrier is hidden and visible ships retain their mast labels");
            var behindProjection = game.MainCamera.WorldToViewportPoint(ShipMarkerCentre(behind));
            var outsideProjection = game.MainCamera.WorldToViewportPoint(ShipMarkerCentre(outside));
            Require(behindProjection.z < 0f && ShipDirectionVisible(2) &&
                ShipDirectionVector(2).x < -.2f && ShipDirectionVector(2).y < -.3f &&
                MarkerScreenRect(behindLabel.rectTransform).center.y < Screen.height * .2f,
                "aft port ship shows its real lower-left bearing rather than a mirrored projection");
            Require(outsideProjection.z > 0f && outsideProjection.x > 1f && ShipDirectionVisible(4) &&
                ShipDirectionVector(4).x > .8f && MarkerScreenRect(outsideLabel.rectTransform).center.x > Screen.width * .8f,
                "forward ship beyond the starboard frustum has a right edge arrow");
            CheckAllMarkerPanels();
            yield return Photograph("3v3-ship-markers");
            behind.PlaceAtSea(origin + new Vector3(0f, 0f, -135f), 0f);
            yield return new WaitForEndOfFrame();
            Require(ShipDirectionVisible(2) && ShipDirectionVector(2).y < -.95f &&
                MarkerScreenRect(behindLabel.rectTransform).center.y < Screen.height * .2f,
                "a ship directly astern has a finite downward arrow and stays along the lower edge");
            CheckAllMarkerPanels();
            yield return CheckFleetBaseDirections();

            string closer = enemyLabel.GetParsedText();
            enemyPosition += Vector3.forward * 45f;
            enemy.PlaceAtSea(enemyPosition, 180f);
            yield return new WaitForEndOfFrame();
            Require(CheckShipMarker(3, "海军1号船", false).GetParsedText() != closer,
                "moving a ship while Q stays held refreshes its whole-metre distance");

            SinkBattleFixture(enemy);
            yield return new WaitForEndOfFrame();
            Require(enemy.Flooding.IsSunk && !ShipMarkerVisible(3) && ShipMarkerVisible(1),
                "sinking removes the enemy marker and leaves the live ally marker visible");
            yield return BattleWait(10.4f);
            Require(!enemy.Flooding.IsSunk, "the sunk target has relaunched");
            enemy.PlaceAtSea(enemyPosition, 180f);
            yield return new WaitForEndOfFrame();
            CheckShipMarker(3, "海军1号船", false);

            // Drop the crew beyond the home ship's ladder so the normal swim transition runs.
            Tick(new CrewCommand { UsePressed = true });
            var motor = Crew.GetComponent<CharacterController>();
            Vector3 water = origin + Vector3.right * (Ship.Definition.Beam + 3f);
            water.y = game.GetComponent<NavalWorld>().SurfaceHeight(water) - .12f;
            motor.enabled = false;
            Crew.transform.position = water;
            motor.enabled = true;
            Physics.SyncTransforms();
            Tick();
            Require(Crew.IsSwimming, "the player entered open water");
            yield return new WaitForEndOfFrame();
            CheckShipMarker(0, "海盗1号船", true);

            Crew.enabled = true;
            Crew.ReadDeviceInput = true;
            yield return HoldKeys(1);
            yield return BoardBattleShip(ally);
            StageShipMarkerCamera(origin);
            yield return HoldKeys(2, Key.Q);
            yield return new WaitForEndOfFrame();
            CheckShipMarker(0, "海盗1号船", true);
            Require(Crew.transform.parent == ally.transform && !ShipMarkerVisible(1),
                "aboard a different ship, Q excludes that deck and still labels the home ship");

            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            Require(NoVisibleShipMarkers() && NoVisibleBaseMarkers(), "releasing Q hides every 3v3 ship and base marker");
        }

        IEnumerator CheckInitialFleetMarkers()
        {
            yield return new WaitForEndOfFrame();
            Require(Crew.IsAtHelm && Ship.Anchored &&
                FleetBattle.BaseCentre(true) == new Vector3(0f, 0f, -500f) &&
                FleetBattle.BaseCentre(false) == new Vector3(0f, 0f, 500f),
                "the default 3v3 helmsman starts at the fixed southern base facing the northern fleet");
            Require(NoVisibleShipMarkers() && NoVisibleBaseMarkers(), "default 3v3 opens without Q labels");
            yield return HoldKeys(2, Key.Q);
            yield return new WaitForEndOfFrame();
            var ships = new TMP_Text[3];
            for (int i = 0; i < ships.Length; i++)
            {
                int slot = i + 3;
                float distance = Vector3.Distance(Crew.transform.position, ShipMarkerCentre(game.Ships[slot]));
                Require(distance > 975f && distance < 1025f, $"enemy slot {slot} remains at its approximately 1000-metre launch range");
                ships[i] = CheckShipMarker(slot, $"海军{i + 1}号船", false);
            }
            var friendly = CheckBaseMarker(true);
            var enemy = CheckBaseMarker(false);
            Require(!BaseDirectionVisible(false), "the enemy base is in the default helmsman's view");
            CheckMarkerSeparation(ships.Append(friendly).Append(enemy).ToArray());
            yield return Photograph("3v3-q-bases");

            yield return HoldKeys(2, Key.Q, Key.Escape);
            yield return HoldKeys(1, Key.Q);
            yield return new WaitForEndOfFrame();
            Require(game.IsPaused && NoVisibleShipMarkers() && NoVisibleBaseMarkers(),
                "Esc hides both kinds of markers even while Q remains held");
            yield return HoldKeys(2, Key.Q, Key.Escape);
            yield return HoldKeys(1, Key.Q);
            yield return new WaitForEndOfFrame();
            Require(!game.IsPaused && ShipMarkerVisible(3) && BaseMarkerVisible(true) && BaseMarkerVisible(false),
                "resuming from Esc restores ship and base markers for the existing Q hold");
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            Require(NoVisibleShipMarkers() && NoVisibleBaseMarkers(), "releasing Q hides the default fleet's labels");
        }

        IEnumerator CheckFleetBaseDirections()
        {
            var camera = game.MainCamera;
            var originalPosition = camera.transform.position;
            var originalRotation = camera.transform.rotation;
            // From the midpoint, turn across the line between the two bases.
            camera.transform.SetPositionAndRotation(new Vector3(-45f, 18f, 0f), Quaternion.Euler(0f, 90f, 0f));
            yield return new WaitForEndOfFrame();
            var friendly = CheckBaseMarker(true);
            var enemy = CheckBaseMarker(false);
            Require(BaseDirectionVisible(true) && BaseDirectionVisible(false) &&
                MarkerScreenRect(friendly.rectTransform).center.x > Screen.width * .5f &&
                MarkerScreenRect(enemy.rectTransform).center.x < Screen.width * .5f,
                "offscreen south and north bases show direction markers on opposite corresponding sides");
            CheckMarkerSeparation(friendly, enemy);

            camera.transform.rotation = Quaternion.identity;
            yield return new WaitForEndOfFrame();
            friendly = CheckBaseMarker(true);
            enemy = CheckBaseMarker(false);
            Require(camera.WorldToViewportPoint(FleetBattle.BaseCentre(true)).z < 0f &&
                camera.WorldToViewportPoint(FleetBattle.BaseCentre(false)).z > 0f &&
                BaseDirectionVisible(true) && !BaseDirectionVisible(false),
                "the base behind the camera still shows direction while the forward base appears in the view");
            CheckMarkerSeparation(friendly, enemy);
            camera.transform.SetPositionAndRotation(originalPosition, originalRotation);
            yield return new WaitForEndOfFrame();
        }

        IEnumerator CheckDuelShipMarkers()
        {
            Vector3 origin = Ship.SpawnCentre;
            game.Navy.PlaceAtSea(origin + new Vector3(29f, 0f, 85f), 180f);
            StageShipMarkerCamera(origin);
            yield return new WaitForEndOfFrame();
            Require(NoVisibleShipMarkers(), "1v1 begins without ship labels");
            yield return HoldKeys(2, Key.Q);
            yield return new WaitForEndOfFrame();
            var label = CheckShipMarker(1, "海军1号船", false);
            CheckShipMarkerAbove(label, game.Navy);
            Require(!ShipMarkerVisible(0) && NoVisibleBaseMarkers(), "1v1 shows only the opposing ship without any base markers");
            yield return Photograph("1v1-ship-markers");
            game.MainCamera.transform.rotation = Quaternion.AngleAxis(180f, Vector3.up) * game.MainCamera.transform.rotation;
            yield return new WaitForEndOfFrame();
            Require(ShipDirectionVisible(1) && ShipDirectionVector(1).y < -.8f &&
                CheckShipMarker(1, "海军1号船", false).isActiveAndEnabled && NoVisibleBaseMarkers(),
                "turning away in 1v1 keeps the opponent's distance with a rear edge arrow and no bases");
            yield return HoldKeys(2);
            yield return new WaitForEndOfFrame();
            Require(NoVisibleShipMarkers(), "releasing Q hides the 1v1 marker");

            Crew.enabled = true;
            Vector3 water = origin - Vector3.right * 46f;
            water.y = game.GetComponent<NavalWorld>().SurfaceHeight(water) - .2f;
            var motor = Crew.GetComponent<CharacterController>();
            motor.enabled = false;
            Crew.transform.position = water;
            motor.enabled = true;
            Tick();
            Require(Crew.IsSwimming, "swimmer is in open water for the 1v1 death-camera check");
            Crew.TakeDamage(Crew.Health);
            yield return new WaitForEndOfFrame();
            var camera = game.MainCamera.transform;
            Quaternion before = camera.rotation;
            float distance = Vector3.Distance(camera.position, Crew.transform.position);
            Tick(new CrewCommand { Look = new Vector2(600f, -300f), Zoom = 20f });
            yield return new WaitForEndOfFrame();
            Require(Crew.IsDead && Quaternion.Angle(before, camera.rotation) > 45f &&
                CameraFollowsBody(camera) && Vector3.Distance(camera.position, Crew.transform.position) < distance - 1f,
                "1v1 uses the same controllable, zoomable orbit for a floating corpse");
            yield return BattleWait(10.4f);
            Require(!Crew.IsDead && Crew.transform.parent == Ship.transform,
                "1v1 still respawns on the original ship");
        }

        void StageShipMarkerCamera(Vector3 origin)
        {
            // Keep the real scene camera on a repeatable view of the staged hulls.
            Crew.enabled = false;
            game.MainCamera.transform.SetPositionAndRotation(origin + new Vector3(0f, 17f, -62f),
                Quaternion.Euler(6f, 0f, 0f));
        }

        static Vector3 ShipMarkerCentre(NavalShip ship) =>
            ship.transform.TransformPoint(0f, ship.Draft, ship.Definition.PivotZ);

        TMP_Text ShipMarkerLabel(int slot) => KillFeedGameplay
            .Find($"ShipMarkers/ShipMarker{slot}/Caption")?.GetComponent<TMP_Text>();

        bool ShipMarkerVisible(int slot) => ShipMarkerLabel(slot) is TMP_Text label && label.isActiveAndEnabled;

        Transform ShipDirection(int slot) => KillFeedGameplay.Find($"ShipMarkers/ShipMarker{slot}/Direction");

        bool ShipDirectionVisible(int slot) => ShipDirection(slot).gameObject.activeInHierarchy;

        Vector2 ShipDirectionVector(int slot) => ShipDirection(slot).localRotation * Vector3.up;

        bool NoVisibleShipMarkers() => !Enumerable.Range(0, game.Ships.Count).Any(ShipMarkerVisible);

        Transform BaseMarker(bool friendly) => KillFeedGameplay.Find(
            "ShipMarkers/" + (friendly ? "FriendlyBaseMarker" : "EnemyBaseMarker"));

        bool BaseMarkerVisible(bool friendly) => BaseMarker(friendly) is Transform panel && panel.gameObject.activeInHierarchy;

        bool BaseDirectionVisible(bool friendly) => BaseMarker(friendly).Find("Direction").gameObject.activeInHierarchy;

        bool NoVisibleBaseMarkers() => !BaseMarkerVisible(true) && !BaseMarkerVisible(false);

        TMP_Text CheckBaseMarker(bool friendly)
        {
            var label = BaseMarker(friendly)?.Find("Caption")?.GetComponent<TMP_Text>();
            string identity = friendly ? "己方基地" : "敌方基地";
            int metres = Mathf.RoundToInt(Vector3.Distance(Crew.transform.position, FleetBattle.BaseCentre(friendly)));
            Require(label && label.isActiveAndEnabled && label.GetParsedText() == $"{identity} {metres}m" &&
                (friendly ? label.color.b > label.color.r : label.color.r > label.color.b),
                $"{identity} visibly shows a faction colour and {metres}m");
            return label;
        }

        void CheckMarkerSeparation(params TMP_Text[] labels)
        {
            var boxes = labels.Select(label => MarkerScreenRect(label.rectTransform)).ToArray();
            for (int i = 0; i < boxes.Length; i++)
            for (int j = i + 1; j < boxes.Length; j++)
                Require(!boxes[i].Overlaps(boxes[j]), $"{labels[i].GetParsedText()} and {labels[j].GetParsedText()} do not overlap");
        }

        void CheckAllMarkerPanels()
        {
            var panels = KillFeedGameplay.Find("ShipMarkers").Cast<RectTransform>()
                .Where(panel => panel.gameObject.activeInHierarchy).ToArray();
            var boxes = panels.Select(MarkerScreenRect).ToArray();
            for (int i = 0; i < boxes.Length; i++)
            {
                var box = boxes[i];
                Require(box.xMin >= -.01f && box.yMin >= -.01f && box.xMax <= Screen.width + .01f &&
                    box.yMax <= Screen.height + .01f, $"{panels[i].name} fits the {Screen.width}x{Screen.height} view");
                for (int j = i + 1; j < boxes.Length; j++)
                    Require(!box.Overlaps(boxes[j]), $"{panels[i].name} and {panels[j].name} panels stay separate");
            }
        }

        static Rect MarkerScreenRect(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        TMP_Text CheckShipMarker(int slot, string identity, bool friendly)
        {
            var label = ShipMarkerLabel(slot);
            int metres = Mathf.RoundToInt(Vector3.Distance(Crew.transform.position, ShipMarkerCentre(game.Ships[slot])));
            Require(label && label.isActiveAndEnabled && label.GetParsedText() == $"{identity} {metres}m" &&
                (friendly ? label.color.b > label.color.r : label.color.r > label.color.b),
                $"slot {slot} visibly shows {identity} {metres}m with its faction colour");
            return label;
        }

        void CheckShipMarkerAbove(TMP_Text label, NavalShip vessel)
        {
            var rect = label.rectTransform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            Vector3 projected = game.MainCamera.WorldToScreenPoint(ShipMarkerCentre(vessel));
            Require(projected.z > 0f && point.y > projected.y && Mathf.Abs(point.x - projected.x) < Screen.width * .08f,
                $"{label.GetParsedText()} is above the visible hull, near its projected centreline");
        }
    }
}
