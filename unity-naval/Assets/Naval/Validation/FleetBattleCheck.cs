using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        public static void BeginFleetBattle(NavalGame game, string dir)
        {
            var check = game.gameObject.AddComponent<FleetCheck>();
            check.StartCheck(game, dir, "fleet-battle-check", "3v3 fleet battle", check.RunFleetBattle());
        }

        IEnumerator RunFleetBattle()
        {
            yield return null;
            for (int slot = 0; slot < 3; slot++)
            {
                bool helm = slot != 2;
                type = slot == 0 ? ShipType.Brigantine : ShipType.Sloop;
                Require(game.IsInMenu && game.Ships.Count == 0 && !Crew &&
                    FindObjectsByType<NavalShip>(FindObjectsSortMode.None).Length == 0, "no voyage ships before setup");
                Click(game.Menu.FleetButton);
                yield return null;
                Click(game.Menu.GetFleetShipButton(slot));
                Click(game.Menu.GetFleetRoleButton(helm));
                Require(game.IsInMenu && game.Ships.Count == 0 && !Crew && game.Menu.FleetStartButton.isActiveAndEnabled,
                    $"slot {slot} and role {(helm ? "helm" : "sailor")} selected before launching");
                if (slot == 2) yield return Photograph("3v3-menu");
                Click(game.Menu.FleetStartButton);
                Crew.ReadDeviceInput = false;
                Require(game.IsFleetBattle && !game.IsInMenu && game.Ships.Count == 6 &&
                    Crew.AllegianceShip == game.Ships[slot] && Ship == game.Ships[slot] && Ship.Definition.Type == type,
                    $"confirmed slot {slot} starts aboard the selected individual ship {Ship.name}");
                Require(game.IsPlayerHelmsman == helm && Ship.Company.CanSteer(Crew) == helm &&
                    Crew.IsAtHelm == helm && (Ship.Company.Captain == Crew) == helm,
                    $"role {(helm ? "helm" : "sailor")} has the correct initial station and authority");
                CheckFleetBerthsAndCrews();
                yield return new WaitForEndOfFrame();
                CheckCrewEye(helm ? "3v3 captain at helm" : "3v3 crew on deck");
                Require(Ship.Company.Mates.Any(mate => mate.GetComponentsInChildren<SkinnedMeshRenderer>()
                    .Any(r => r.sharedMesh && r.sharedMesh.name == "Body" && SailorDrawable(r))),
                    "other sailors aboard the selected ship remain drawable by the first-person camera");
                if (slot == 0) yield return CheckFleetHelmPause();
                if (slot == 2)
                {
                    yield return FleetBattleApproach();
                    yield return FleetBattleRelief();
                    yield return FleetBattleContact();
                }
                game.ReturnToMenu();
                // Screenshots may return after presentation. Allow the re-enabled canvas a render.
                yield return new WaitForEndOfFrame();
                yield return null;
            }

            type = ShipType.Sloop;
            yield return SelectDuelShip(type);
            Click(game.Menu.StartButton);
            CheckVoyagePair();
            Require(!game.IsFleetBattle && game.Ships.Count == 2 && !Ship.IsFleetShip && !game.Navy.IsFleetShip,
                "1v1 menu still opens the two original opposing ships");
            game.ReturnToMenu();
            yield return null;
            yield return CompleteFleetMatch();
        }

        IEnumerator CheckFleetHelmPause()
        {
            Crew.ReadDeviceInput = true;
            yield return new WaitForEndOfFrame();
            CheckHelmSailHint(0);
            yield return KeyTap(Key.E);
            yield return TakeWheelFromSide();
            yield return KeyTap(Key.W);
            yield return new WaitForSeconds(1f);
            CheckHelmSailHint(1);
            yield return KeyTap(Key.W);
            yield return new WaitForSeconds(1f);
            CheckHelmSailHint(2);
            yield return Photograph("3v3-helm-hud");
            yield return CheckSimplePauseControls("3v3-esc-pause");
            yield return new WaitForEndOfFrame();
            CheckHelmSailHint(2);
            yield return KeyTap(Key.S);
            yield return KeyTap(Key.S);
            yield return new WaitForSeconds(1f);
            CheckHelmSailHint(0);
            Require(Ship.Anchored, "3v3 helm moves through both sail steps and stops on the second S");
            Crew.ReadDeviceInput = false;
        }

        IEnumerator CompleteFleetMatch()
        {
            game.StartFleetBattle(2, false);
            Crew.ReadDeviceInput = false;
            Time.captureDeltaTime = .2f;
            double start = Time.timeAsDouble;
            double nextReport = start + 180;
            while (!game.IsGameOver && Time.timeAsDouble - start < 7200)
            {
                yield return null;
                if (Time.timeAsDouble < nextReport) continue;
                nextReport += 180;
                Note($"Fleet match {Time.timeAsDouble - start:F0}s: {game.FriendlyTickets} / {game.EnemyTickets} tickets");
            }
            Require(game.IsGameOver && Mathf.Min(game.FriendlyTickets, game.EnemyTickets) == 0 &&
                game.WonVoyage == (game.FriendlyTickets > 0) && game.IsDraw == (game.FriendlyTickets == game.EnemyTickets),
                $"unmodified 150-ticket match finished at {game.FriendlyTickets} / {game.EnemyTickets} " +
                $"after {Time.timeAsDouble - start:F1} game seconds");
        }

        void CheckFleetBerthsAndCrews()
        {
            Vector3[] bases = { Vector3.zero, Vector3.zero };
            for (int i = 0; i < game.Ships.Count; i++)
            {
                var vessel = game.Ships[i];
                bool medium = i % 3 == 0;
                int capacity = medium ? 12 : 6;
                bool playerAboard = vessel == Ship;
                var company = vessel.Company;
                bases[i / 3] += vessel.SpawnCentre / 3f;
                Require(vessel.IsPirate == (i < 3) && vessel.Definition.Type == (medium ? ShipType.Brigantine : ShipType.Sloop) &&
                    Vector2.Distance(HullCentre(vessel), new Vector2(vessel.SpawnCentre.x, vessel.SpawnCentre.z)) < .02f &&
                    vessel.FleetShips == game.Ships && company.Capacity == capacity &&
                    company.Mates.Count == capacity - (playerAboard ? 1 : 0) &&
                    vessel.GetComponentsInChildren<CrewDamageTarget>().Length == capacity &&
                    (company.Captain is CrewMate) == !(playerAboard && game.IsPlayerHelmsman),
                    $"ship {i}: {vessel.name} berth={vessel.SpawnCentre} crew={capacity} AI={company.Mates.Count}");
            }
            float distance = Vector3.Distance(bases[0], bases[1]);
            Require(Mathf.Abs(distance - 1000f) < .1f && game.FriendlyTickets == 150 && game.EnemyTickets == 150,
                $"bases {distance:F1} m apart, 150 tickets each");
        }

        IEnumerator FleetBattleApproach()
        {
            // Use normal game time and the full crew and motion pipeline at four frames per game second.
            Time.captureDeltaTime = .25f;
            float began = Time.time;
            float initial = FleetBattleNearestEnemy();
            bool sawProjectile = false;
            float nearest = initial;
            while (Time.time - began < 260f && (!sawProjectile || nearest > NavalShip.MaxShotRange))
            {
                yield return null;
                nearest = FleetBattleNearestEnemy();
                if (!sawProjectile && game.Ships.Any(s => s.Company.ShotsFired > 0))
                    sawProjectile = FindAnyObjectByType<RoundShot>();
            }
            foreach (var vessel in game.Ships)
            {
                var current = HullCentre(vessel);
                float distance = Vector2.Distance(current, new Vector2(vessel.SpawnCentre.x, vessel.SpawnCentre.z));
                Require(distance > 25f && vessel.Company.TargetShip && vessel.Company.TargetShip.IsPirate != vessel.IsPirate,
                    $"{vessel.name} AI sailed {distance:F1} m from berth and acquired an enemy");
            }
            Require(initial > 990f && nearest <= NavalShip.MaxShotRange && sawProjectile,
                $"AI closed from {initial:F1} to {nearest:F1} m and launched a live projectile at {Time.time - began:F1} s");
            yield return Photograph("3v3-battle");
        }

        float FleetBattleNearestEnemy()
        {
            float nearest = float.PositiveInfinity;
            foreach (var friendly in game.Ships)
            foreach (var opponent in game.Ships)
                if (friendly.IsPirate && !opponent.IsPirate)
                    nearest = Mathf.Min(nearest, Vector2.Distance(HullCentre(friendly), HullCentre(opponent)));
            return nearest;
        }

        IEnumerator FleetBattleRelief()
        {
            var observer = Ship.Company;
            var target = observer.TargetShip;
            int index = game.Ships.ToList().IndexOf(target);
            var berth = new Vector2(target.SpawnCentre.x, target.SpawnCentre.z);
            Require(index >= 3 && Vector2.Distance(HullCentre(target), berth) > 25f, "sinking fixture targets an underway enemy");
            // Fill the actual hold to its sinking boundary so the ordinary sinking and respawn events run.
            SinkBattleFixture(target);
            double sank = Time.timeAsDouble;
            yield return null;
            Require(target.Flooding.IsSunk && target.Rig.gameObject.activeInHierarchy && observer.TargetShip &&
                !observer.TargetShip.Flooding.IsSunk && observer.TargetShip != target && !observer.TargetShip.IsPirate,
                $"crew retargeted from visibly sinking {target.name} to live {observer.TargetShip?.name}");
            while (Time.timeAsDouble - sank < 11 && target.Flooding.IsSunk)
            {
                yield return null;
                if (Time.timeAsDouble - sank < 9.99 && !target.Flooding.IsSunk)
                    throw new System.InvalidOperationException("Enemy ship returned before 10 seconds");
            }
            double elapsed = Time.timeAsDouble - sank;
            Require(elapsed >= 9.99 && elapsed <= 10.51 && game.Ships[index] == target &&
                !target.Flooding.IsSunk && target.Rig.gameObject.activeInHierarchy && target.Flooding.ActiveLeaks == 0 &&
                target.Flooding.WaterLevel01 == 0f && Vector2.Distance(HullCentre(target), berth) < .1f &&
                Enumerable.Range(0, target.Rig.Guns.Length).All(gun => !target.IsLoaded(gun)),
                $"same ship returned dry with empty guns to berth {berth} after {elapsed:F2} s");
        }

        IEnumerator FleetBattleContact()
        {
            Time.captureDeltaTime = .1f;
            using var orders = new AcceptanceCompanyFixture(game.Ships.ToArray());
            foreach (var vessel in game.Ships)
            {
                vessel.SetSailStep(0);
                vessel.PlaceAtSea(vessel.SpawnCentre, vessel.IsPirate ? 0f : 180f);
            }
            var blocker = game.Ships[0];
            var ally = game.Ships[1];
            var enemy = game.Ships[4];
            var near = new ModelHullProbe(ally, blocker);
            var far = new ModelHullProbe(enemy, blocker);
            near.Reset();
            far.Reset();
            float north = far.PlayerReach(180f, Vector2.down) + far.NavyReach(90f, Vector2.up) + 7f;
            float south = near.PlayerReach(0f, Vector2.up) + near.NavyReach(90f, Vector2.down) + 7f;
            blocker.PlaceAtSea(Vector3.zero, 90f);
            ally.PlaceAtSea(Vector3.back * south, 0f);
            enemy.PlaceAtSea(Vector3.forward * north, 180f);
            ally.SetSailStep(2);
            enemy.SetSailStep(2);
            float together = 0f;
            for (int frame = 0; frame < 140 && together < 1f; frame++)
            {
                yield return null;
                bool allyHeld = near.Sample() < NearHull;
                bool enemyHeld = far.Sample() < NearHull;
                together = allyHeld && enemyHeld ? together + Time.deltaTime : 0f;
            }
            Require(together >= 1f && near.MaxOverlap < .005f && far.MaxOverlap < .005f &&
                HullCentre(blocker).magnitude < .03f && HullCentre(ally).y < 0f && HullCentre(enemy).y > 0f,
                $"one anchored hull blocked a friendly and an enemy at the same time for {together:F1} s; " +
                $"friendly {near.Evidence}; enemy {far.Evidence}");
        }
    }
}
