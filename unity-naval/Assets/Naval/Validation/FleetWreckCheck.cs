using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckWreckPresentation()
        {
            game.StartFleetBattle(1, true);
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                var vessel = game.Navy;
                vessel.PlaceAtSea(vessel.SpawnCentre + new Vector3(25f, 0f, -75f), 135f);
                vessel.SetSailStep(2);
                yield return BattleWait(2f);
                yield return WatchWreck(vessel);
            }
            game.ReturnToMenu();
            yield return null;

            game.SelectShip(ShipType.Sloop);
            game.StartVoyage();
            using (new AcceptanceCompanyFixture(Ship, game.Navy))
            {
                yield return null;
                yield return WatchWreck(game.Navy);
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator WatchWreck(NavalShip vessel)
        {
            bool fleet = vessel.IsFleetShip;
            var rig = vessel.Rig.transform;
            var colliders = rig.GetComponentsInChildren<Collider>().Where(c => c.enabled).ToArray();
            var meshes = rig.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled).ToArray();
            vessel.Load(0);
            Require(vessel.IsLoaded(0), "loaded a live cannon before advancing the flooding fixture");
            int friendly = game.FriendlyTickets, enemy = game.EnemyTickets;
            int aboard = vessel.Company.Mates.Count(mate => mate.Health > 0);
            double sunkAt = Time.timeAsDouble;
            SinkBattleFixture(vessel);
            Require(vessel.Flooding.IsSunk && meshes.Length > 0 && meshes.All(r => r.enabled && r.gameObject.activeInHierarchy) &&
                colliders.Length > 0 &&
                colliders.All(c => !c.enabled || !c.gameObject.activeInHierarchy) && !vessel.Fire(0, 0f, 0f),
                $"{vessel.Definition.Type} has visible geometry and no active hull colliders on the sinking event");
            if (fleet)
                Require(!game.IsGameOver && game.FriendlyTickets == friendly && game.EnemyTickets == enemy - aboard &&
                    Mathf.Abs(vessel.RespawnSecondsRemaining - 10f) < .01f,
                    $"ship loss immediately costs the {aboard} living crew tickets and starts the ten-second berth clock");
            else
            {
                Require(game.IsGameOver && game.GetComponent<VoyageHud>().IsVictoryVisible && Time.timeScale == 0f,
                    "duel victory appears while the enemy ship is still visible");
                yield return Photograph("duel-wreck-victory");
            }

            Vector3 initial = rig.position;
            Quaternion rotation = rig.rotation;
            float initialTop = meshes.Max(r => r.bounds.max.y);
            Require(initialTop > 3f, $"{vessel.Definition.Type} starts with its highest visible mesh at {initialTop:F2} m");
            Vector3 centre = rig.TransformPoint(0f, 0f, vessel.Definition.PivotZ);
            centre.y = initialTop * .38f;
            float distance = Mathf.Max(vessel.Definition.Length * .86f, initialTop * 1.32f);
            Vector3 eye = centre + new Vector3(.91f, .22f, -.35f).normalized * distance;
            if (fleet) yield return WreckPhoto("3v3-wreck-start", eye, centre);

            bool middle = false, vertical = true;
            int descentFrames = 0;
            float priorY = rig.position.y;
            for (int frame = 0; frame < 900 && rig.gameObject.activeInHierarchy; frame++)
            {
                yield return null;
                Vector3 here = rig.position;
                vertical &= Mathf.Abs(here.x - initial.x) < .005f && Mathf.Abs(here.z - initial.z) < .005f &&
                    Quaternion.Angle(rotation, rig.rotation) < .05f && here.y <= priorY + .002f;
                if (here.y < priorY - .002f) descentFrames++;
                priorY = here.y;
                if (!rig.gameObject.activeInHierarchy) break;

                float top = meshes.Max(r => r.bounds.max.y);
                if (middle || top > initialTop * .55f || top < initialTop * .20f) continue;
                middle = true;
                Require(meshes.All(r => r.enabled && r.gameObject.activeInHierarchy) && vessel.Flooding.IsSunk,
                    $"{vessel.Definition.Type} still shows its rigging halfway down, highest mesh {top:F2} m");
                if (!fleet) continue;
                yield return WreckPhoto("3v3-wreck-middle", eye, centre);
                yield return KeyTap(Key.Escape);
                Vector3 pausedAt = rig.position;
                float respawnAtPause = vessel.RespawnSecondsRemaining;
                for (int i = 0; i < 15; i++) yield return null;
                Require(game.IsPaused && Vector3.Distance(pausedAt, rig.position) < .001f &&
                    Mathf.Abs(respawnAtPause - vessel.RespawnSecondsRemaining) < .001f,
                    "Esc freezes the visible wreck and its berth countdown together");
                yield return KeyTap(Key.Escape);
                Require(!game.IsPaused, "Esc resumes the wreck and berth clocks");
            }

            // Inactive renderers need not update their bounds. Translate the measured upper bound
            // from the last known orientation using the final transform on the first hidden frame.
            float hiddenTop = initialTop + rig.position.y - initial.y;
            Require(middle && descentFrames >= 8 && vertical && !rig.gameObject.activeInHierarchy &&
                vessel.Flooding.IsSunk && hiddenTop < -.20f,
                $"{vessel.Definition.Type} descended vertically across {descentFrames} frames; " +
                $"highest mesh {hiddenTop:F2} m at concealment");
            if (!fleet)
            {
                Require(game.IsGameOver && game.GetComponent<VoyageHud>().IsVictoryVisible &&
                    Time.timeAsDouble == sunkAt, "duel wreck completed behind the victory screen while match time stayed frozen");
                yield break;
            }
            yield return WreckPhoto("3v3-wreck-submerged", eye, centre);
            while (vessel.Flooding.IsSunk && Time.timeAsDouble - sunkAt < 10.5) yield return null;
            double elapsed = Time.timeAsDouble - sunkAt;
            Vector3 pivot = rig.TransformPoint(0f, 0f, vessel.Definition.PivotZ);
            Require(!vessel.Flooding.IsSunk && elapsed >= 9.99 && elapsed <= 10.12 &&
                Vector2.Distance(new Vector2(pivot.x, pivot.z), new Vector2(vessel.SpawnCentre.x, vessel.SpawnCentre.z)) < .02f &&
                Mathf.Abs(pivot.y + vessel.Definition.DryDraft) < .15f && Mathf.Abs(Mathf.DeltaAngle(vessel.Course, 180f)) < .01f &&
                meshes.All(r => r.enabled && r.gameObject.activeInHierarchy) &&
                colliders.All(c => c.enabled && c.gameObject.activeInHierarchy) &&
                game.FriendlyTickets == friendly && game.EnemyTickets == enemy - aboard,
                $"same ship reappeared at its dry berth pose with colliders and unchanged scores {elapsed:F2}s after sinking");
        }

        IEnumerator WreckPhoto(string label, Vector3 eye, Vector3 centre)
        {
            var camera = game.MainCamera.transform;
            Vector3 position = camera.position;
            Quaternion rotation = camera.rotation;
            bool following = Crew.enabled;
            try
            {
                Crew.enabled = false;
                camera.SetPositionAndRotation(eye, Quaternion.LookRotation(centre - eye));
                yield return PhotographGameCamera(label);
            }
            finally
            {
                camera.SetPositionAndRotation(position, rotation);
                Crew.enabled = following;
            }
        }
    }
}
