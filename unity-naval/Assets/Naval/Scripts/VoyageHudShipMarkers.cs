using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class VoyageHud
    {
        static readonly Vector2 MarkerSize = new(148f, 25f);
        static readonly Vector2 EdgeShipMarkerSize = new(168f, 29f);
        const float MarkerGap = 3f;

        sealed class ShipMarker
        {
            internal NavalShip Ship;
            internal RectTransform Panel, Leader, Direction;
            internal TextMeshProUGUI Caption;
            internal Renderer[] Parts;
            internal Bounds ModelBounds;
            internal string Format;
            internal int Distance;
            internal Vector3 Centre;
        }

        RectTransform markerLayer;
        readonly List<ShipMarker> shipMarkers = new(6);
        readonly List<ShipMarker> edgeShipMarkers = new(6);
        readonly List<Vector2> placedMarkers = new(6);
        readonly Plane[] markerFrustum = new Plane[6];
        static readonly Vector2 BasePanelSize = new(160f, 29f);
        sealed class BaseMarker
        {
            internal RectTransform Panel, Direction;
            internal TextMeshProUGUI Caption;
            internal Vector3 Centre;
            internal string Format;
            internal int Distance = -1;
        }
        readonly BaseMarker[] baseMarkers = new BaseMarker[2];
        readonly List<Rect> markerObstacles = new(24);
        readonly Vector3[] hudCorners = new Vector3[4];

        void BuildShipMarkers()
        {
            if (!markerLayer)
            {
                markerLayer = Box(gameplay, "ShipMarkers", Vector2.zero, Vector2.zero, Vector2.zero);
                markerLayer.anchorMax = Vector2.one;
                markerLayer.SetAsFirstSibling();
            }
            HideShipMarkers();
            var ships = game.Ships;
            for (int i = 0; i < ships.Count; i++)
            {
                var ship = ships[i];
                if (i == shipMarkers.Count)
                {
                    var panel = Panel(markerLayer, "ShipMarker" + i, Vector2.zero, Vector2.zero, MarkerSize, Ink);
                    panel.pivot = new Vector2(.5f, 0f);
                    var leader = Rule(panel, new Vector2(.5f, 0f), Vector2.zero, Vector2.one, Paper);
                    leader.name = "Leader";
                    var caption = Label(panel, "Caption", Centre, Vector2.zero, MarkerSize, 17f, Paper,
                        alignment: TextAlignmentOptions.Center);
                    caption.fontStyle = FontStyles.Bold;
                    var direction = CreateDirectionArrow(panel, -70f, Paper);
                    direction.gameObject.SetActive(false);
                    shipMarkers.Add(new ShipMarker
                    {
                        Panel = panel, Caption = caption, Leader = leader.rectTransform, Direction = direction
                    });
                }
                var marker = shipMarkers[i];
                marker.Ship = ship;
                marker.Format = (ship.IsPirate ? "海盗" : "海军") + ship.FleetNumber + "号船 {0}m";
                marker.Caption.color = ship.IsPirate == game.Crew.AllegianceShip.IsPirate ? FriendlyName : EnemyName;
                marker.Leader.GetComponent<UnityEngine.UI.Image>().color = marker.Caption.color;
                foreach (var line in marker.Direction.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                    line.color = marker.Caption.color;
                marker.Distance = -1;
                marker.Panel.gameObject.SetActive(false);
                marker.Parts = ship.Rig.GetComponentsInChildren<MeshRenderer>();
                var bounds = new Bounds(new Vector3(0f, ship.Definition.DryDraft, ship.Definition.PivotZ), Vector3.zero);
                foreach (var part in marker.Parts)
                    if (part.enabled)
                        bounds.Encapsulate(TransformMarkerBounds(ship.transform.worldToLocalMatrix * part.localToWorldMatrix, part.localBounds));
                marker.ModelBounds = bounds;
            }
            for (int i = ships.Count; i < shipMarkers.Count; i++)
            {
                shipMarkers[i].Ship = null;
                shipMarkers[i].Parts = null;
                shipMarkers[i].Panel.gameObject.SetActive(false);
            }
            for (int i = 0; i < baseMarkers.Length; i++)
            {
                if (game.IsFleetBattle)
                {
                    bool friendly = i == 0;
                    var marker = baseMarkers[i] ??= CreateBaseMarker(friendly);
                    marker.Centre = FleetBattle.BaseCentre(friendly == game.Crew.AllegianceShip.IsPirate);
                }
                if (baseMarkers[i] != null)
                    baseMarkers[i].Panel.gameObject.SetActive(game.IsFleetBattle);
            }
        }

        BaseMarker CreateBaseMarker(bool friendly)
        {
            Color color = friendly ? FriendlyName : EnemyName;
            var panel = Panel(markerLayer, friendly ? "FriendlyBaseMarker" : "EnemyBaseMarker", Vector2.zero,
                Vector2.zero, BasePanelSize, Ink);
            panel.pivot = Centre;
            Rule(panel, new Vector2(.5f, 1f), Vector2.zero, new Vector2(BasePanelSize.x, 2f), color);
            var caption = Label(panel, "Caption", Centre, Vector2.zero, BasePanelSize, 17f, color,
                alignment: TextAlignmentOptions.Center);
            caption.fontStyle = FontStyles.Bold;
            var arrow = CreateDirectionArrow(panel, -65f, color);
            return new BaseMarker { Panel = panel, Caption = caption, Direction = arrow,
                Format = friendly ? "己方基地 {0}m" : "敌方基地 {0}m" };
        }

        static RectTransform CreateDirectionArrow(RectTransform panel, float x, Color color)
        {
            var arrow = Box(panel, "Direction", Centre, new Vector2(x, 0f), new Vector2(14f, 14f));
            Rule(arrow, Centre, Vector2.zero, new Vector2(2.3f, 12f), color);
            for (int side = -1; side <= 1; side += 2)
            {
                var wing = Rule(arrow, Centre, new Vector2(side * 2.2f, 3.2f), new Vector2(2.3f, 7f), color);
                wing.rectTransform.localRotation = Quaternion.Euler(0f, 0f, side * 43f);
            }
            return arrow;
        }

        static Bounds TransformMarkerBounds(Matrix4x4 matrix, Bounds bounds)
        {
            Vector3 e = bounds.extents;
            var radius = new Vector3(
                Mathf.Abs(matrix.m00) * e.x + Mathf.Abs(matrix.m01) * e.y + Mathf.Abs(matrix.m02) * e.z,
                Mathf.Abs(matrix.m10) * e.x + Mathf.Abs(matrix.m11) * e.y + Mathf.Abs(matrix.m12) * e.z,
                Mathf.Abs(matrix.m20) * e.x + Mathf.Abs(matrix.m21) * e.y + Mathf.Abs(matrix.m22) * e.z);
            return new Bounds(matrix.MultiplyPoint3x4(bounds.center), radius * 2f);
        }

        void HideShipMarkers()
        {
            if (markerLayer && markerLayer.gameObject.activeSelf) markerLayer.gameObject.SetActive(false);
        }

        void RefreshShipMarkers()
        {
            var keyboard = Keyboard.current;
            if (!markerLayer || !game.Crew || !game.MainCamera || !gameplay.gameObject.activeInHierarchy ||
                game.IsPaused || game.IsGameOver || Time.timeScale <= 0f || keyboard == null || !keyboard.qKey.isPressed)
            {
                HideShipMarkers();
                return;
            }
            if (!markerLayer.gameObject.activeSelf) markerLayer.gameObject.SetActive(true);
            var camera = game.MainCamera;
            var player = game.Crew.transform;
            Vector3 origin = game.Crew.MarkerDistanceOrigin;
            GeometryUtility.CalculateFrustumPlanes(camera, markerFrustum);
            placedMarkers.Clear();
            edgeShipMarkers.Clear();
            foreach (var marker in shipMarkers)
            {
                var ship = marker.Ship;
                if (!ship || ship.Flooding.IsSunk || !ship.gameObject.activeInHierarchy ||
                    player.IsChildOf(ship.transform))
                {
                    if (marker.Panel.gameObject.activeSelf) marker.Panel.gameObject.SetActive(false);
                    continue;
                }
                if (!marker.Panel.gameObject.activeSelf) marker.Panel.gameObject.SetActive(true);
                marker.Centre = ship.transform.TransformPoint(0f, ship.Draft, ship.Definition.PivotZ);
                int metres = Mathf.RoundToInt(Vector3.Distance(origin, marker.Centre));
                if (marker.Distance != metres)
                {
                    marker.Distance = metres;
                    marker.Caption.SetText(marker.Format, metres);
                }
                bool visible = TryProjectShipMarker(marker, camera, out var point);
                SetShipMarkerDirection(marker, !visible);
                if (visible) PlaceShipMarker(marker, point);
                else edgeShipMarkers.Add(marker);
            }
            if (!game.IsFleetBattle && edgeShipMarkers.Count == 0) return;

            ReserveMarkerSpace();
            var canvas = markerLayer.rect;
            var view = new Rect(canvas.min + Vector2.Scale(camera.rect.min, canvas.size),
                Vector2.Scale(camera.rect.size, canvas.size));
            if (game.IsFleetBattle) RefreshBaseMarkers(camera, origin, view);
            Rect safe = MarkerSafeArea(view, EdgeShipMarkerSize);
            foreach (var marker in edgeShipMarkers)
            {
                var projected = camera.WorldToViewportPoint(marker.Centre);
                Vector2 direction = MarkerDirection(camera, marker.Centre, projected, view);
                Vector2 position = FindMarkerSpace(EdgePoint(safe, direction), safe, EdgeShipMarkerSize, true);
                marker.Panel.anchoredPosition = position;
                marker.Direction.localRotation = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.up, direction));
                markerObstacles.Add(new Rect(position - EdgeShipMarkerSize * .5f, EdgeShipMarkerSize));
            }
        }

        static void SetShipMarkerDirection(ShipMarker marker, bool directional)
        {
            if (marker.Direction.gameObject.activeSelf == directional) return;
            marker.Direction.gameObject.SetActive(directional);
            if (directional) marker.Leader.gameObject.SetActive(false);
            marker.Panel.pivot = directional ? Centre : new Vector2(.5f, 0f);
            marker.Panel.sizeDelta = directional ? EdgeShipMarkerSize : MarkerSize;
            marker.Caption.rectTransform.anchoredPosition = directional ? new Vector2(10f, 0f) : Vector2.zero;
            marker.Caption.rectTransform.sizeDelta = directional
                ? new Vector2(EdgeShipMarkerSize.x - 28f, EdgeShipMarkerSize.y) : MarkerSize;
        }

        void ReserveMarkerSpace()
        {
            markerObstacles.Clear();
            foreach (var ship in placedMarkers)
                markerObstacles.Add(new Rect(ship - new Vector2(MarkerSize.x * .5f, 0f), MarkerSize));
            ReserveHudPanel(crewHealth);
            ReserveHudPanel(respawnCountdown);
            ReserveHudPanel(swimCountdown);
            ReserveHudPanel(companyPanel);
            ReserveHudPanel(fleetScore);
            ReserveHudPanel(promptPanel);
            ReserveHudPanel(gunResultPanel);
            foreach (var row in killRows) ReserveHudPanel(row.Panel);
        }

        static Rect MarkerSafeArea(Rect view, Vector2 size)
        {
            Vector2 half = Vector2.Max(Vector2.zero, (view.size - size) * .5f - Vector2.one * 6f);
            return new Rect(view.center - half, half * 2f);
        }

        static Vector2 MarkerDirection(Camera camera, Vector3 centre, Vector3 projected, Rect view)
        {
            Vector3 local = camera.transform.InverseTransformPoint(centre);
            // Projection mirrors points behind the camera. Put aft targets on the lower edge
            // and keep their real port/starboard bearing, including directly astern.
            Vector2 direction = projected.z > camera.nearClipPlane
                ? Vector2.Scale((Vector2)projected - Centre, view.size)
                : new Vector2(local.x, -Mathf.Max(Mathf.Abs(local.y), -local.z));
            return direction.sqrMagnitude < .000001f ? Vector2.down : direction;
        }

        static Vector2 EdgePoint(Rect safe, Vector2 direction)
        {
            float scale = Mathf.Max(Mathf.Abs(direction.x) / Mathf.Max(1f, safe.width * .5f),
                Mathf.Abs(direction.y) / Mathf.Max(1f, safe.height * .5f));
            return safe.center + direction / scale;
        }

        void RefreshBaseMarkers(Camera camera, Vector3 origin, Rect view)
        {
            Rect safe = MarkerSafeArea(view, BasePanelSize);
            foreach (var marker in baseMarkers)
            {
                int metres = Mathf.RoundToInt(Vector3.Distance(origin, marker.Centre));
                if (marker.Distance != metres)
                {
                    marker.Distance = metres;
                    marker.Caption.SetText(marker.Format, metres);
                }
                var projected = camera.WorldToViewportPoint(marker.Centre);
                bool inside = InMarkerView(projected, camera);
                Vector2 wanted;
                if (inside)
                {
                    wanted = view.min + Vector2.Scale((Vector2)projected, view.size);
                    wanted.y += BasePanelSize.y * .5f + 4f;
                }
                else
                {
                    Vector2 direction = MarkerDirection(camera, marker.Centre, projected, view);
                    wanted = EdgePoint(safe, direction);
                    marker.Direction.localRotation = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.up, direction));
                }
                if (marker.Direction.gameObject.activeSelf == inside) marker.Direction.gameObject.SetActive(!inside);
                marker.Caption.rectTransform.anchoredPosition = inside ? Vector2.zero : new Vector2(8f, 0f);
                var position = FindMarkerSpace(wanted, safe, BasePanelSize, !inside);
                marker.Panel.anchoredPosition = position;
                markerObstacles.Add(new Rect(position - BasePanelSize * .5f, BasePanelSize));
            }
        }

        void ReserveHudPanel(RectTransform panel)
        {
            if (!panel.gameObject.activeInHierarchy) return;
            panel.GetWorldCorners(hudCorners);
            var min = markerLayer.InverseTransformPoint(hudCorners[0]);
            var max = markerLayer.InverseTransformPoint(hudCorners[2]);
            markerObstacles.Add(Rect.MinMaxRect(min.x, min.y, max.x, max.y));
        }

        Vector2 FindMarkerSpace(Vector2 wanted, Rect safe, Vector2 size, bool atEdge)
        {
            wanted = new Vector2(Mathf.Clamp(wanted.x, safe.xMin, safe.xMax), Mathf.Clamp(wanted.y, safe.yMin, safe.yMax));
            Vector2 best = wanted;
            float bestCost = float.PositiveInfinity;
            Vector2 half = size * .5f;
            void Try(Vector2 position)
            {
                if (position.x < safe.xMin || position.x > safe.xMax || position.y < safe.yMin || position.y > safe.yMax) return;
                Vector2 delta = position - wanted;
                float cost = delta.sqrMagnitude + (atEdge ? 0f : 8f * delta.x * delta.x);
                if (atEdge)
                {
                    float inset = Mathf.Min(Mathf.Min(position.x - safe.xMin, safe.xMax - position.x),
                        Mathf.Min(position.y - safe.yMin, safe.yMax - position.y));
                    cost += 50f * inset * inset;
                }
                if (cost >= bestCost) return;
                var rect = new Rect(position - half, size);
                foreach (var obstacle in markerObstacles)
                    if (rect.Overlaps(obstacle)) return;
                best = position;
                bestCost = cost;
            }
            Try(wanted);
            if (bestCost == 0f) return wanted;
            foreach (var obstacle in markerObstacles)
            {
                Try(new Vector2(wanted.x, obstacle.yMax + half.y + MarkerGap));
                Try(new Vector2(wanted.x, obstacle.yMin - half.y - MarkerGap));
                Try(new Vector2(obstacle.xMin - half.x - MarkerGap, wanted.y));
                Try(new Vector2(obstacle.xMax + half.x + MarkerGap, wanted.y));
            }
            if (float.IsPositiveInfinity(bestCost))
            {
                // When two obstacles block both axes, try their corners or an adjacent screen edge.
                foreach (var horizontal in markerObstacles)
                {
                    float left = horizontal.xMin - half.x - MarkerGap, right = horizontal.xMax + half.x + MarkerGap;
                    Try(new Vector2(left, safe.yMin));
                    Try(new Vector2(right, safe.yMax));
                    foreach (var vertical in markerObstacles)
                    {
                        float below = vertical.yMin - half.y - MarkerGap, above = vertical.yMax + half.y + MarkerGap;
                        Try(new Vector2(left, below));
                        Try(new Vector2(left, above));
                        Try(new Vector2(right, below));
                        Try(new Vector2(right, above));
                    }
                }
                Try(safe.min);
                Try(safe.max);
                Try(new Vector2(safe.xMin, safe.yMax));
                Try(new Vector2(safe.xMax, safe.yMin));
            }
            return best;
        }

        bool TryProjectShipMarker(ShipMarker marker, Camera camera, out Vector2 point)
        {
            var ship = marker.Ship;
            float z = ship.Definition.PivotZ;
            point = default;
            if (!GeometryUtility.TestPlanesAABB(markerFrustum, TransformMarkerBounds(ship.transform.localToWorldMatrix, marker.ModelBounds)))
                return false;
            var top = camera.WorldToViewportPoint(ship.transform.TransformPoint(0f, marker.ModelBounds.max.y, z));
            var middle = camera.WorldToViewportPoint(marker.Centre);
            if (!InMarkerView(middle, camera) && !InMarkerView(top, camera))
            {
                // A bow, sail or mast may still enter the picture when the midpoint is outside.
                bool visible = false;
                foreach (var part in marker.Parts)
                {
                    if (!part.enabled || !part.gameObject.activeInHierarchy ||
                        !GeometryUtility.TestPlanesAABB(markerFrustum, part.bounds)) continue;
                    if (top.z < camera.nearClipPlane) top = camera.WorldToViewportPoint(part.bounds.center);
                    visible = true;
                    break;
                }
                if (!visible) return false;
            }
            if (top.z < camera.nearClipPlane) top = middle;
            var viewport = new Vector2(Mathf.Clamp01(top.x), Mathf.Clamp01(top.y));
            var screen = camera.rect.min + Vector2.Scale(camera.rect.size, viewport);
            point = markerLayer.rect.min + Vector2.Scale(markerLayer.rect.size, screen);
            return true;
        }

        static bool InMarkerView(Vector3 p, Camera camera) => p.z >= camera.nearClipPlane && p.z <= camera.farClipPlane &&
            p.x >= 0f && p.x <= 1f && p.y >= 0f && p.y <= 1f;

        void PlaceShipMarker(ShipMarker marker, Vector2 point)
        {
            var area = markerLayer.rect;
            float x = Mathf.Clamp(point.x, area.xMin + MarkerSize.x * .5f, area.xMax - MarkerSize.x * .5f);
            float bottom = area.yMin, top = area.yMax - MarkerSize.y;
            float preferred = Mathf.Clamp(point.y + 4f, bottom, top);
            float up = FreeMarkerHeight(x, preferred, 1f);
            float y = up <= top ? up : FreeMarkerHeight(x, preferred, -1f);
            var position = new Vector2(x, Mathf.Clamp(y, bottom, top));
            placedMarkers.Add(position);
            marker.Panel.anchoredPosition = position;

            // When labels stack, a short leader keeps their projected ships identifiable.
            float edge = point.y > position.y + MarkerSize.y ? MarkerSize.y : 0f;
            var end = point - position - Vector2.up * edge;
            bool show = end.sqrMagnitude > 49f;
            if (marker.Leader.gameObject.activeSelf != show) marker.Leader.gameObject.SetActive(show);
            if (!show) return;
            marker.Leader.pivot = new Vector2(.5f, 0f);
            marker.Leader.anchoredPosition = Vector2.up * edge;
            marker.Leader.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(-end.x, end.y) * Mathf.Rad2Deg);
            marker.Leader.sizeDelta = new Vector2(1.3f, end.magnitude);
        }

        float FreeMarkerHeight(float x, float y, float direction)
        {
            float spacing = MarkerSize.y + MarkerGap;
            for (int pass = 0; pass < placedMarkers.Count; pass++)
            {
                float start = y;
                foreach (Vector2 previous in placedMarkers)
                    if (Mathf.Abs(previous.x - x) < MarkerSize.x + MarkerGap && Mathf.Abs(previous.y - y) < spacing - .01f)
                        y = previous.y + direction * spacing;
                if (y == start) break;
            }
            return y;
        }
    }
}
