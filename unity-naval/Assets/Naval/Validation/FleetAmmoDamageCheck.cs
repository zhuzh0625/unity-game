using System.Collections;
using System.Linq;
using UnityEngine;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckAmmoDamage()
        {
            using var preferences = new NavalSettings.IsolatedPreferences();
            NavalSettings.FriendlyFire = false;
            game.StartFleetBattle(1, true);
            type = Ship.Definition.Type;
            Crew.ReadDeviceInput = false;
            var enemy = game.Ships.First(s => s.IsPirate != Ship.IsPirate && s.Definition.Type == ShipType.Sloop);
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                foreach (var ship in game.Ships)
                {
                    ship.enabled = ship.Flooding.enabled = false;
                    foreach (var row in ship.ScoringCrew)
                        CannonHurtbox(row.Member).enabled = false;
                }
                Require(!Ship.IsSwivelReady(0) && Ship.SwivelReloadRemaining(0) > 9f,
                    "each swivel initially needs its ten-second load");

                const int gun = 0;
                Transform muzzle = Ship.Rig.GunMuzzles[gun];
                var station = Ship.Rig.Guns[gun];
                Require(muzzle != station && Vector3.Dot(muzzle.position - station.position, station.forward) > .5f,
                    "exported barrel mouth lies forward of the separate crew station");
                Ship.transform.position += new Vector3(0, 100, 0) - muzzle.position;
                Vector3 origin = muzzle.position;
                Vector3 outward = Vector3.ProjectOnPlane(muzzle.forward, Vector3.up).normalized;
                Vector3 Point(float distance, float degrees) =>
                    origin + Quaternion.AngleAxis(degrees, Vector3.up) * outward * distance;
                var planking = enemy.Rig.LeakOutside[0];
                enemy.transform.rotation = Quaternion.FromToRotation(planking.forward, -outward) * enemy.transform.rotation;
                enemy.transform.position += Point(5, 0) - planking.position;

                using (var targets = new CannonTargets())
                {
                    targets.Add("Left grape edge", Point(14, -5));
                    targets.Add("Right grape edge", Point(16, 5));
                    targets.Add("Grape range edge", Point(20, 0));
                    targets.Add("Past grape range", Point(20.02f, 0));
                    targets.Add("Past left angle", Point(17, -5.1f));
                    targets.Add("Past right angle", Point(17, 5.1f));
                    targets.Add("Behind barrel", Point(5, 180));
                    targets.AddCapsule(0, Vector3.zero);
                    var friend = Ship.Company.Mates.First(m => m.Health > 0);
                    var friendlyBody = friend.GetComponentsInChildren<CapsuleCollider>(true).First(c => c.isTrigger);
                    friendlyBody.enabled = true;
                    friend.transform.position += Point(8, 0) - friendlyBody.transform.TransformPoint(friendlyBody.center);
                    Physics.SyncTransforms();
                    Require(Ship.CastHook(origin, outward, 10, out var wall, out var obstruction) &&
                        obstruction == enemy && wall.distance < 8f, "real enemy hull lies between muzzle and grape targets");
                    int points = Crew.Score.Points;
                    Require(!Ship.TryLoad(gun, CannonAmmo.Grape, Crew) && !Ship.Fire(gun, 0, 0, Crew) &&
                        Ship.TryLoad(gun, CannonAmmo.Powder, Crew) && !Ship.TryLoad(gun, CannonAmmo.Powder, Crew) &&
                        Crew.Score.Points == points + 20 && Ship.GetGunLoad(gun) == CannonAmmo.Powder &&
                        !Ship.Fire(gun, 0, 0, Crew), "only the first powder delivery scores and powder alone cannot fire");
                    Require(Ship.TryLoad(gun, CannonAmmo.Grape, Crew) && !Ship.TryLoad(gun, CannonAmmo.Round, Crew) &&
                        Crew.Score.Points == points + 40 && Ship.IsLoaded(gun), "first ammunition delivery scores exactly twenty");
                    int hits = Ship.HitsLanded, leaks = enemy.Flooding.ActiveLeaks;
                    var feedback = new CannonShotFeedback();
                    Require(Ship.Fire(gun, 0, 0, Crew, feedback) && !Ship.Fire(gun, 0, 0, Crew) &&
                        Ship.GetGunLoad(gun) == CannonAmmo.None && feedback.Result == CannonShotResult.EnemyCrew,
                        "one grape shot empties the barrel and reports a personnel hit");
                    Require(targets[0].Health == 50 && targets[1].Health == 50 && targets[2].Health == 50 &&
                        targets[3].Health == 100 && targets[4].Health == 100 && targets[5].Health == 100 &&
                        targets[6].Health == 100, "real grape damage includes both five-degree edges and twenty metres, "
                        + "excludes overshoot/rear, and de-duplicates the first sailor's two hurtboxes");
                    Require(friend.Health == 100 && Ship.HitsLanded == hits && enemy.Flooding.ActiveLeaks == leaks &&
                        Crew.Score.Points == points + 40, "grape crosses planking without ship damage, sharing or friendly injury");
                    NavalSettings.FriendlyFire = true;
                    Require(Ship.TryLoad(gun, CannonAmmo.Powder) && Ship.TryLoad(gun, CannonAmmo.Grape) &&
                        Ship.Fire(gun, 0, 0, Crew) && friend.Health == 50, "same grape damages friendly crew by fifty with friendly fire on");
                    friendlyBody.enabled = false;
                }

                enemy.transform.position += Vector3.up * 400f;
                Physics.SyncTransforms();
                int beforeHook = Crew.Score.Points;
                int spare = Enumerable.Range(1, Ship.Rig.Guns.Length - 1).First(i => !Ship.IsGunSubmerged(i));
                Require(Ship.TryLoad(spare, CannonAmmo.Powder) && Ship.TryLoad(gun, CannonAmmo.Powder) &&
                    Ship.TryLoad(gun, CannonAmmo.Grapple) && Ship.LoadedGrappleGun == gun &&
                    !Ship.TryLoad(spare, CannonAmmo.Grapple, Crew), "only one hook can occupy a gun on the whole ship");
                Require(Ship.Fire(gun, 0, 0, Crew) && Ship.GrappleInFlight &&
                    !Ship.TryLoad(spare, CannonAmmo.Grapple, Crew) && !Ship.Fire(spare, 0, 0, Crew) &&
                    Ship.GetGunLoad(spare) == CannonAmmo.Powder, "no other gun can finish loading or firing an airborne hook");
                var tether = Ship.GetComponentInChildren<GrappleTether>();
                Require(tether && tether.Muzzle == muzzle && tether.GunIndex == gun &&
                    Vector3.Distance(tether.Origin, muzzle.position) < .001f, "line is tied to the ordinary firing gun");
                yield return BattleWait(2f);
                Require(!Ship.GrappleInFlight && !Ship.IsLoaded(gun) && Crew.Score.Points == beforeHook - 20 &&
                    Ship.LoadedGrappleGun < 0 && !Ship.CanFire(spare) && Ship.TryLoad(spare, CannonAmmo.Grapple, Crew) &&
                    Crew.Score.Points == beforeHook, "miss costs twenty once and another hook must be loaded for a new shot");

                var hookGun = Ship.Rig.GunMuzzles[spare];
                var hookHeading = NavalShip.ShotDirection(Ship.Rig.Guns[spare], 0, 0);
                enemy.transform.rotation = Quaternion.FromToRotation(planking.forward, -hookHeading) * enemy.transform.rotation;
                enemy.transform.position += hookGun.position + hookHeading * 8f - planking.position;
                Physics.SyncTransforms();
                Require(Ship.TryLoad(gun, CannonAmmo.Powder) && Ship.TryLoad(gun, CannonAmmo.Round) &&
                    Ship.Fire(spare, 0, 0, Crew), "newly delivered hook fires while a separate round stays loaded");
                yield return BattleWait(.5f);
                Require(Ship.IsBoarding && enemy.IsBoarding && Crew.Score.Points == beforeHook + 100 &&
                    !Ship.Fire(gun, 0, 0, Crew) && Ship.IsLoaded(gun) && !Ship.TryLoad(spare, CannonAmmo.Powder, Crew),
                    "ordinary gun hook on planking awards one hundred and boarding locks loaded and empty guns");
                Require(Ship.TryDetachGrapple(Crew) && !Ship.TryDetachGrapple(Crew) &&
                    Crew.Score.Points == beforeHook + 200 && Ship.CanFire(gun),
                    "detach scores one hundred once and re-enables ordinary guns");
                enemy.transform.position += Vector3.up * 400f;
                yield return BattleWait(8.2f);
                Require(Ship.IsSwivelReady(0) && Ship.IsSwivelReady(1), "both swivel stations finish their initial loads");
                var swivel = Ship.Rig.SwivelGuns[0].Muzzle;
                Ship.transform.rotation = Quaternion.FromToRotation(swivel.forward, Vector3.forward) * Ship.transform.rotation;
                Ship.transform.position += new Vector3(0, 100, 0) - swivel.position;
                using (var targets = new CannonTargets())
                {
                    var from = swivel.position;
                    var heading = swivel.forward;
                    // The near face of this trigger is exactly 200 m along the independently aligned world axis.
                    targets.Add("Swivel distance target", from + Vector3.forward * 200.5f);
                    CannonHurtbox(targets[0]).enabled = false;
                    var face = targets[0].gameObject.AddComponent<BoxCollider>();
                    face.isTrigger = true;
                    face.size = Vector3.one;
                    face.center = face.transform.InverseTransformPoint(from + Vector3.forward * 200.5f);
                    Physics.SyncTransforms();
                    Require(Ship.TraceSwivel(from, Vector3.forward, Crew) == targets[0] &&
                        !Ship.TraceSwivel(from - Vector3.forward * .02f, Vector3.forward, Crew),
                        "swivel accepts a hurtbox face exactly at 200 metres and rejects one at 200.02");
                    enemy.transform.rotation = Quaternion.FromToRotation(planking.forward, -heading) * enemy.transform.rotation;
                    enemy.transform.position += from + heading * 7f - planking.position;
                    Physics.SyncTransforms();
                    int leaks = enemy.Flooding.ActiveLeaks, hits = Ship.HitsLanded;
                    Require(Ship.CastHook(from, heading, 12f, out _, out var blocker) && blocker == enemy &&
                        Ship.TryFireSwivel(0, Crew) && targets[0].Health == 100 && enemy.Flooding.ActiveLeaks == leaks &&
                        Ship.HitsLanded == hits, "swivel projectile is stopped by actual planking and opens no breach");
                    Require(!Ship.TryFireSwivel(0, Crew) && Ship.IsSwivelReady(1) && Ship.TryFireSwivel(1, Crew) &&
                        !Ship.IsSwivelReady(1), "opposite swivel can fire independently and deliberately away from target");
                    enemy.transform.position += Vector3.up * 400f;
                    targets[0].transform.position -= heading * 2f;
                    Physics.SyncTransforms();
                    yield return BattleWait(9.4f);
                    Require(!Ship.IsSwivelReady(0), "spent swivel remains unavailable before ten seconds");
                    yield return BattleWait(.8f);
                    Require(Ship.TryFireSwivel(0, Crew) && targets[0].Health == 0 &&
                        Ship.HitsLanded == hits && enemy.Flooding.ActiveLeaks == leaks,
                        "swivel's real muzzle hits one exposed sailor for one hundred after ten seconds");
                }
            }
            game.ReturnToMenu();
            yield return null;
        }
    }
}
