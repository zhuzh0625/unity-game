using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator RunHelmGrip()
        {
            yield return null;
            bool sloop = Array.IndexOf(Environment.GetCommandLineArgs(), "-helm-grip-sloop") >= 0;
            game.StartFleetBattle(sloop ? 1 : 0, true);
            float wheelScale = sloop ? .90f : 1f;
            type = Ship.Definition.Type;
            Crew.ReadDeviceInput = false;
            yield return Frames(12);
            Require(game.IsFleetBattle && game.IsPlayerHelmsman && Crew.IsAtHelm && type == (sloop ? ShipType.Sloop : ShipType.Brigantine),
                $"3v3 {type} captain is operating the wheel");
            var camera = game.MainCamera;
            var gaze = Ship.transform.InverseTransformDirection(camera.transform.forward);
            float yaw = Mathf.Atan2(gaze.x, gaze.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Asin(Mathf.Clamp(gaze.y, -1f, 1f)) * Mathf.Rad2Deg;
            Tick(new CrewCommand { Look = new Vector2(Mathf.DeltaAngle(yaw, 8f) / .115f, (pitch - 32f) / .10f) });
            var wheel = Ship.Rig.transform.Find("Wheel");
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            bool stable = true;
            try
            {
                Require(target.Create(), "created raw game camera target");
                camera.targetTexture = target;
                foreach (bool turned in new[] { false, true })
                {
                    string label = turned ? "turned" : "neutral";
                    var steer = new CrewCommand { Move = turned ? Vector2.right : Vector2.zero };
                    yield return Frames(20, steer);
                    yield return new WaitForEndOfFrame();
                    CheckCrewEye("captain looking down at the wheel");
                    Require(turned ? Ship.Rudder > .98f : Mathf.Abs(Ship.Rudder) < .02f, "settled rudder " + Ship.Rudder);
                    // Follow the lowest of the eight actual grips, including after the wheel turns.
                    var spoke = Enumerable.Range(0, 8).Select(i => Quaternion.AngleAxis(i * 45f, Vector3.forward) * Vector3.down)
                        .OrderBy(axis => Vector3.Dot(wheel.TransformDirection(axis), Ship.transform.up)).First();
                    var cap = spoke * (.56f * wheelScale);
                    Vector2 firstPixel = camera.WorldToScreenPoint(wheel.TransformPoint(cap));
                    Vector3 shipStart = Ship.transform.position;
                    Color32[] previous = null;
                    float maxShift = 0f, shipTravel = 0f;
                    int jumpPairs = 0;
                    for (int frame = 0; frame < 18; frame++)
                    {
                        yield return Frames(3, steer);
                        yield return new WaitForEndOfFrame();
                        Vector3 pixel = camera.WorldToScreenPoint(wheel.TransformPoint(cap));
                        Require(pixel.z > camera.nearClipPlane && pixel.x > 35 && pixel.x < target.width - 35 &&
                            pixel.y > 35 && pixel.y < target.height - 35, $"{label} lower handle inside frame");
                        maxShift = Mathf.Max(maxShift, Vector2.Distance(firstPixel, pixel));
                        shipTravel = Mathf.Max(shipTravel, Vector3.Distance(shipStart, Ship.transform.position));
                        var image = RenderScreenshot(camera, target);
                        if (frame == 0 || (!turned && (frame == 1 || frame == 6)))
                            File.WriteAllBytes(Path.Combine(output, $"{label}-{frame:D2}.png"), image.EncodeToPNG());
                        var colors = SampleGripDisk(camera, image, wheel, spoke, wheelScale);
                        Destroy(image);
                        if (previous != null)
                        {
                            int changed = 0;
                            for (int i = 0; i < colors.Length; i++)
                            {
                                Color32 a = previous[i], b = colors[i];
                                if (Math.Max(Math.Abs(a.r-b.r), Math.Max(Math.Abs(a.g-b.g), Math.Abs(a.b-b.b))) > 12) changed++;
                            }
                            if (changed > colors.Length * .20f) jumpPairs++;
                            Note($"{label} {frame-1:D2}->{frame:D2} inner-disk RGB jumps {changed}/{colors.Length} ({changed/(float)colors.Length:P1})");
                        }
                        previous = colors;
                    }
                    Require(maxShift < 1f && shipTravel > .005f, $"{label} ship moved {shipTravel:F3} m, grip drift {maxShift:F3} px");
                    Note($"{label} frame pairs with over 20% changed samples: {jumpPairs}/17");
                    stable &= jumpPairs <= 1;
                }
                Require(stable, "neither settled wheel angle repeatedly changes color on the lower grip");
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                target.Release();
                Destroy(target);
            }
        }

        static Color32[] SampleGripDisk(Camera camera, Texture2D image, Transform wheel, Vector3 spoke, float wheelScale)
        {
            // The inner cap is .048 m in radius. Sample its central .034 m to exclude silhouette aliasing.
            var colors = new System.Collections.Generic.List<Color32>(160);
            var tangent = Vector3.Cross(Vector3.forward, spoke);
            for (int y = -7; y <= 7; y++)
            for (int x = -7; x <= 7; x++)
            {
                if (x*x + y*y > 49) continue;
                var local = spoke * .56f + (tangent*x + Vector3.forward*y) * (.034f / 7f);
                var pixel = camera.WorldToScreenPoint(wheel.TransformPoint(local * wheelScale));
                colors.Add(image.GetPixel(Mathf.FloorToInt(pixel.x), Mathf.FloorToInt(pixel.y)));
            }
            return colors.ToArray();
        }
    }
}
