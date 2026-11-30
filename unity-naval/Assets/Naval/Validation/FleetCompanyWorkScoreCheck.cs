using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using Role = Galleon.CrewPlayer.Role;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator RunCompanyWorkScore()
        {
            yield return null;
            foreach (var choice in new[] { ShipType.Sloop, ShipType.Brigantine })
            {
                type = choice;
                yield return SelectDuelShip(type);
                Click(game.Menu.StartButton);
                CheckVoyagePair();
                using (new AcceptanceCompanyFixture(game.Navy))
                {
                    using (new AcceptanceCompanyFixture(Ship))
                        yield return CompanyPlayerWorkScore();
                    yield return CompanyMateWorkScore();
                }
                yield return CompanyBackToMenu();
            }
        }

        IEnumerator CompanyPlayerWorkScore()
        {
            var water = Ship.Flooding;
            int lastLeak = Ship.Rig.LeakInside.Length - 1;
            Crew.ReadDeviceInput = false;
            int gun = ApproachWeatherGun();
            yield return Frames(3);
            yield return UseKey();
            Require(Crew.IsAiming && !Ship.IsLoaded(gun) && Crew.Score.Points == 0,
                "captain starts a real load at an empty gun with zero points");
            yield return Frames(CannonLoadFrames);
            Require(Ship.IsLoaded(gun) && Crew.Score.Points == 50, "captain loads an empty gun for 50 points");
            yield return Frames(CannonLoadFrames);
            Ship.Load(gun, Crew);
            Ship.Load(-1, Crew);
            Require(Crew.Score.Points == 50, "a loaded gun and an invalid gun never grant another load award");
            Leave();

            yield return KeyTap(Key.F6);
            Require(water.ActiveLeaks == 2, "drill opens both authored breaches for the player's work");
            yield return CompanyScorePlayerRepair(0);
            Require(!water.Repair(0, Crew) && Crew.Score.Points == 100,
                "repeating a completed repair does not award points");

            water.SendMessage("SetWater", water.DryHeight + .45f, SendMessageOptions.RequireReceiver);
            ApproachPump();
            yield return UseKey();
            Require(Crew.StationName == "舱底泵" && water.ActiveLeaks == 1, "captain takes the pump with one breach open");
            float before = water.WaterHeight;
            yield return Frames(15);
            Require(water.WaterHeight < before && Crew.Score.Points == 100,
                "a fractional second of continuous drainage does not award a full second");
            yield return Frames(8);
            Require(Crew.Score.Points == 110 && water.ActiveLeaks == 1, "captain earns 10 after one full second of pumping a leaking hull");

            Crew.ReadDeviceInput = true;
            yield return KeyTap(Key.Escape);
            before = water.WaterHeight;
            for (int frame = 0; frame < 25; frame++) yield return null;
            Require(Time.timeScale == 0f && Crew.Score.Points == 110 && water.WaterHeight == before,
                "pause freezes both water and the captain's pump points");
            yield return KeyTap(Key.Escape);
            Crew.ReadDeviceInput = false;
            Require(Time.timeScale == 1f, "resume returns to the same working pump");
            water.SendMessage("SetWater", water.DryHeight + .02f, SendMessageOptions.RequireReceiver);
            Crew.Tick(default, 5f);
            water.Pump(5f, Crew);
            Require(water.WaterHeight == water.DryHeight && water.ActiveLeaks == 1 && Crew.Score.Points == 110,
                "the end of a long frame counts only the brief removal of water and the empty pump earns nothing");
            Leave();

            yield return CompanyScorePlayerRepair(lastLeak);
            Require(water.ActiveLeaks == 0 && Crew.Score.Points == 160, "second player repair closes the last breach for another 50 points");
            water.SendMessage("SetWater", water.DryHeight + .40f, SendMessageOptions.RequireReceiver);
            ApproachPump();
            yield return UseKey();
            Require(Crew.StationName == "舱底泵", "captain occupies the pump with residual water and no breaches");
            yield return Frames(65);
            Require(water.WaterHeight == water.DryHeight && Crew.Score.Points == 160,
                "captain drains residual water across multiple game seconds and earns no points");
            Crew.ReadDeviceInput = true;
        }

        IEnumerator CompanyScorePlayerRepair(int index)
        {
            int before = Crew.Score.Points;
            yield return ApproachRepairSite(index);
            yield return UseKey();
            Require(Crew.StationName == "船壳破口", $"captain enters the repair pose for breach {index}");
            yield return Frames(HullRepairFrames);
            Require(!Ship.Flooding.IsLeaking(index) && Crew.Score.Points == before + 50,
                $"captain seals breach {index} for 50 points");
        }

        IEnumerator CompanyMateWorkScore()
        {
            var company = Ship.Company;
            var water = Ship.Flooding;
            // The company still staffs its standby battery beyond range. This keeps cannon impact
            // awards out of the load, repair and pump measurements without replacing its AI orders.
            var target = game.Navy;
            Vector3 starboard = Quaternion.Euler(0f, Ship.Course, 0f) * Vector3.right;
            PlaceEngagementBoundaryTarget(Ship, target, new Vector2(starboard.x, starboard.z), NavalShip.MaxShotRange + 100f);
            Physics.SyncTransforms();
            yield return null;
            float minimumRange = Vector2.Distance(HullCentre(Ship), HullCentre(target));
            Require(target.Anchored && minimumRange > NavalShip.MaxShotRange + 50f,
                $"opponent remains at anchor beyond gun range after the motion update: separation={minimumRange:F1} m");
            var emptyGuns = Enumerable.Range(0, Ship.Rig.Guns.Length).Where(index => !Ship.IsLoaded(index)).ToArray();
            var startingScores = company.Mates.ToDictionary(mate => mate, mate => mate.Score.Points);
            int captainPoints = Crew.Score.Points;
            CrewMate gunner = null;
            for (int frame = 0; frame < 240 && !gunner; frame++)
            {
                yield return null;
                minimumRange = Mathf.Min(minimumRange, Vector2.Distance(HullCentre(Ship), HullCentre(target)));
                gunner = company.Mates.FirstOrDefault(mate => mate.Job == Role.Gun && mate.AtPost &&
                    emptyGuns.Contains(mate.JobIndex) && Ship.IsLoaded(mate.JobIndex));
            }
            string duties = string.Join(", ", company.Mates.Select(mate =>
                $"slot={mate.Slot} job={mate.Job} index={mate.JobIndex} atPost={mate.AtPost} points={mate.Score.Points}"));
            Require(gunner && gunner.Score.Points == startingScores[gunner] + 50 &&
                Crew.Score.Points == captainPoints && company.ShotsFired == 0 && minimumRange > NavalShip.MaxShotRange + 50f,
                $"AI loads an initially empty standby cannon for 50 personal points: gun={gunner?.JobIndex}, " +
                $"captain={captainPoints}→{Crew.Score.Points}, shots={company.ShotsFired}, minimum separation={minimumRange:F1} m, assignments {duties}");

            using (new AcceptanceCompanyFixture(Ship))
            {
                Crew.ReadDeviceInput = false;
                yield return KeyTap(Key.F6);
                Require(water.ActiveLeaks == 2, "AI damage-control drill starts with two open sites");
                // Keep one breach reserved so the pump can work while the other site is repaired.
                yield return ApproachRepairSite(0);
                yield return UseKey();
                Require(Crew.StationName == "船壳破口" && water.IsLeaking(0), "player reserves an open site during the AI drill");
                water.SendMessage("SetWater", water.DryHeight + .50f, SendMessageOptions.RequireReceiver);
            }

            int repairSite = Ship.Rig.LeakInside.Length - 1;
            CrewMate repairer = null;
            int repairPoints = 0;
            for (int frame = 0; frame < 300 && water.IsLeaking(repairSite); frame++)
            {
                var working = company.Mates.FirstOrDefault(mate => mate.Job == Role.Leak && mate.JobIndex == repairSite && mate.AtPost);
                if (working && working != repairer)
                {
                    repairer = working;
                    repairPoints = repairer.Score.Points;
                }
                yield return null;
            }
            Require(repairer && !water.IsLeaking(repairSite) && repairer.Score.Points == repairPoints + 50,
                $"AI seals breach {repairSite} for 50 personal points: slot={repairer?.Slot}, points={repairPoints}→{repairer?.Score.Points}, leaks={water.ActiveLeaks}");

            water.SendMessage("SetWater", water.DryHeight + .50f, SendMessageOptions.RequireReceiver);
            CrewMate pumper = null;
            int pumpPoints = 0;
            float waterAtPumpStart = water.WaterHeight;
            for (int frame = 0; frame < 200; frame++)
            {
                var working = company.Mates.FirstOrDefault(mate => mate.Job == Role.Pump && mate.AtPost);
                if (working && working != pumper)
                {
                    pumper = working;
                    pumpPoints = pumper.Score.Points;
                    waterAtPumpStart = water.WaterHeight;
                }
                if (working && working.Score.Points > pumpPoints) break;
                yield return null;
            }
            Require(pumper && pumper.Score.Points == pumpPoints + 10 && water.WaterHeight < waterAtPumpStart &&
                water.IsLeaking(0) && Crew.Score.Points == captainPoints,
                $"AI earns 10 personal points while pumping a leaking hull: slot={pumper?.Slot}, " +
                $"points={pumpPoints}→{pumper?.Score.Points}, water={waterAtPumpStart:F3}→{water.WaterHeight:F3} m, leaks={water.ActiveLeaks}");

            Leave();
            Require(water.Repair(0), "fixture closes the reserved leak to isolate the AI residual drainage");
            water.SendMessage("SetWater", water.DryHeight + .30f, SendMessageOptions.RequireReceiver);
            pumpPoints = pumper.Score.Points;
            Require(pumper.Job == Role.Pump && pumper.AtPost, "AI pump operator stays at its working post after closure");
            for (int frame = 0; frame < 100 && water.WaterHeight > water.DryHeight; frame++) yield return null;
            Require(water.WaterHeight == water.DryHeight && pumper.Score.Points == pumpPoints && water.ActiveLeaks == 0,
                $"AI drains the remaining water without points: slot={pumper.Slot}, points={pumpPoints}→{pumper.Score.Points}, " +
                $"water={water.WaterHeight:F3} m, leaks={water.ActiveLeaks}");
            Crew.ReadDeviceInput = true;
        }
    }
}
