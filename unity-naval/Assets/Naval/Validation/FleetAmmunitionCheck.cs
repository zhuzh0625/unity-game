using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        public static void BeginAmmunition(NavalGame session, string directory)
        {
            var check = session.gameObject.AddComponent<FleetCheck>();
            check.StartCheck(session, directory, "ammunition", "Fleet ammunition", check.RunAmmunition());
        }

        IEnumerator RunAmmunition()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-ammo-section");
            string section = i >= 0 && i + 1 < args.Length ? args[i + 1] : "all";
            Require(section is "player" or "damage" or "ai" or "all", "valid ammunition check selection " + section);
            yield return null;
            if (section is "all" or "player")
            {
                yield return CheckPlayerBroadsideIgnition();
                foreach (var choice in new[] { ShipType.Sloop, ShipType.Brigantine })
                    yield return CheckPlayerSupplies(choice);
            }
            if (section is "all" or "damage") yield return CheckAmmoDamage();
            if (section is "all" or "ai") yield return CheckAmmoAI();
        }

        IEnumerator CheckPlayerBroadsideIgnition()
        {
            type = ShipType.Sloop;
            game.SelectShip(type);
            game.StartVoyage();
            Crew.ReadDeviceInput = false;
            using var isolation = new AcceptanceCompanyFixture(Ship, game.Navy);
            Ship.PlaceAtSea(new Vector3(920f, 0f, -280f), 0f);
            Ship.enabled = false;
            Physics.SyncTransforms();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                int gun = ApproachWeatherGun();
                var station = Ship.Rig.Guns[gun];
                var muzzle = Ship.Rig.GunMuzzles[gun];
                yield return UseKey();
                Require(Crew.IsAiming, "ordinary broadside sight is active for the fuse test");

                foreach (var ammo in new[] { CannonAmmo.Round, CannonAmmo.Grape, CannonAmmo.Grapple })
                {
                    using var targets = new CannonTargets();
                    CombatDummy grapeTarget = null;
                    if (ammo == CannonAmmo.Grape)
                    {
                        targets.Add("Grape fuse damage witness", muzzle.position +
                            NavalShip.ShotDirection(station, Crew.GunYaw, Crew.GunPitch) * 10f);
                        grapeTarget = targets[0];
                        Physics.SyncTransforms();
                    }

                    Require(Ship.TryLoad(gun, CannonAmmo.Powder) && Ship.TryLoad(gun, ammo), $"fuse test loaded {ammo}");
                    float triggerYaw = Crew.GunYaw, triggerPitch = Crew.GunPitch;
                    Vector3 triggerPosition = station.position;
                    double start = Time.timeAsDouble;
                    ReplayBroadsideInput(mouse, leftClick: ammo != CannonAmmo.Round);
                    bool PendingWithoutEffects() => Ship.IsIgniting(gun) && Ship.GetGunLoad(gun) == ammo &&
                        !FindAnyObjectByType<RoundShot>() && !Ship.GrappleInFlight &&
                        (!grapeTarget || grapeTarget.Health == CrewHealth.Maximum);
                    Require(PendingWithoutEffects(), $"{ammo} starts a fuse without consuming ammunition, launching or damaging a target");

                    if (ammo == CannonAmmo.Round)
                    {
                        yield return new WaitForSeconds(.20f);
                        Ship.transform.SetPositionAndRotation(Ship.transform.position + Vector3.forward * 12f,
                            Quaternion.AngleAxis(11f, Vector3.up) * Ship.transform.rotation);
                        ReplayBroadsideInput(mouse, leftClick: true, look: new Vector2(120f, 0f));
                        Require(PendingWithoutEffects() && Mathf.Abs(Crew.GunYaw - triggerYaw) > 8f,
                            "a second input can move the sight while the first round stays pending");

                        float previousScale = Time.timeScale;
                        try
                        {
                            Time.timeScale = 0f;
                            yield return new WaitForSecondsRealtime(.55f);
                            Require(PendingWithoutEffects(), "paused gameplay leaves a lit fuse and the round loaded");
                        }
                        finally { Time.timeScale = previousScale; }
                    }

                    bool stayedPending = PendingWithoutEffects();
                    double lastPending = Time.timeAsDouble;
                    while (Ship.IsIgniting(gun) && Time.timeAsDouble - start < 1d)
                    {
                        stayedPending &= PendingWithoutEffects();
                        lastPending = Time.timeAsDouble;
                        yield return new WaitForEndOfFrame();
                    }
                    double elapsed = Time.timeAsDouble - start;
                    Require(stayedPending && !Ship.IsIgniting(gun) && Ship.GetGunLoad(gun) == CannonAmmo.None &&
                        lastPending - start >= .44d && elapsed >= .5d && elapsed <= .5d + Step + .001d,
                        $"{ammo} is loaded through {lastPending - start:F3}s and discharges at {elapsed:F3}s of gameplay");

                    if (ammo == CannonAmmo.Round)
                    {
                        var round = FindObjectsByType<RoundShot>(FindObjectsSortMode.None).Single();
                        var rangeOrigin = (Vector3)typeof(RoundShot).GetField("rangeOrigin", FloodedFirePrivateInstance).GetValue(round);
                        Vector3 expected = NavalShip.ShotDirection(station, triggerYaw, triggerPitch);
                        Vector3 actual = (round.transform.position - rangeOrigin).normalized;
                        Require(Vector3.Distance(rangeOrigin, station.position) < .01f &&
                            Vector3.Distance(rangeOrigin, triggerPosition) > 10f && Vector3.Angle(expected, actual) < .1f &&
                            Vector3.Angle(NavalShip.ShotDirection(station, Crew.GunYaw, Crew.GunPitch), actual) > 8f,
                            "one live round leaves the moved cannon along the ship-relative aim recorded by Space");
                        var reports = game.GetComponent<NavalAudio>().GetComponentsInChildren<AudioSource>();
                        Require(reports.Count(source => source.isPlaying && source.clip &&
                            source.clip.name == "03-cannon-fire" && Vector3.Distance(source.transform.position, rangeOrigin) < .01f) == 1,
                            "the discharge plays one cannon report at the moved gun");
                    }
                    else if (ammo == CannonAmmo.Grape)
                    {
                        Require(grapeTarget.Health == CrewHealth.Maximum - 50, "the delayed grape blast damages its target exactly once");
                    }
                    else
                    {
                        var tether = Ship.GetComponentsInChildren<GrappleTether>().Single();
                        Require(Ship.GrappleInFlight && tether.Operator == Crew && tether.GunIndex == gun &&
                            Vector3.Distance(tether.Origin, muzzle.position) < .01f,
                            "the delayed hook leaves the selected gun with the player's attribution");
                    }

                    for (int frame = 0; frame < 150 && (FindAnyObjectByType<RoundShot>() || Ship.GrappleInFlight); frame++)
                        yield return null;
                    Require(!FindAnyObjectByType<RoundShot>() && !Ship.GrappleInFlight, $"{ammo} flight resolves before the next fuse test");
                }
            }
            finally { InputSystem.RemoveDevice(mouse); }
            game.ReturnToMenu();
            yield return null;
        }

        void ReplayBroadsideInput(Mouse mouse, bool leftClick, Vector2 look = default)
        {
            InputSystem.QueueStateEvent(testKeyboard, leftClick ? new KeyboardState() : new KeyboardState(Key.Space));
            InputSystem.QueueStateEvent(mouse, new MouseState { delta = look }.WithButton(MouseButton.Left, leftClick));
            InputSystem.Update();
            var command = CrewCommand.Read();
            Require(command.FirePressed && (leftClick ? command.AttackPressed : command.JumpPressed),
                leftClick ? "the production input reader decodes a left click" : "the production input reader decodes Space");
            Tick(command);
            InputSystem.QueueStateEvent(testKeyboard, new KeyboardState());
            InputSystem.QueueStateEvent(mouse, new MouseState());
        }

        Vector3 TestGunFoot(int gun)
        {
            Require(CrewStationFit.TryGetPose(Ship, CrewPlayer.Role.Gun, gun, Ship.Rig.Guns[gun], Crew.transform.position,
                out var feet, out _), "authored broadside station " + gun);
            return Ship.transform.InverseTransformPoint(feet);
        }

        void MoveToTestGun(int gun) => Fixture(TestGunFoot(gun));

        IEnumerator ReachSupplyPoint(Vector3 point, bool walk)
        {
            if (walk)
                yield return HoldRouteCheck.WalkTo(game, point, (ok, label, detail) => Require(ok, label + " " + detail));
            else
                Fixture(point);
        }

        IEnumerator CollectSupply(CannonAmmo cargo, int chest, bool walk = false)
        {
            var stand = Ship.Rig.AmmoBoxStands[chest];
            yield return ReachSupplyPoint(Ship.transform.InverseTransformPoint(stand.position), walk);
            yield return UseKey();
            Require(Crew.StationName == "弹药箱" && Crew.Prompt.Contains("4 钩爪"),
                $"E opens ammunition box {chest} on {type}, actual={Crew.StationName} hint={Crew.Prompt}");
            var key = cargo switch
            {
                CannonAmmo.Powder => Key.Digit1,
                CannonAmmo.Round => Key.Digit2,
                CannonAmmo.Grape => Key.Digit3,
                CannonAmmo.Grapple => Key.Digit4,
                _ => throw new ArgumentOutOfRangeException(nameof(cargo))
            };
            yield return UseKey(key);
            yield return Frames(5);
            Require(Crew.CarriedAmmo == cargo && Crew.StationName.Length == 0 && Crew.Weapon == CrewWeapon.None,
                $"keyboard selects {cargo} without drawing a personal weapon");
            var prop = Crew.GetComponentsInChildren<Renderer>(true).Single(r => r.name == "Carry" + cargo);
            Require(prop.enabled && prop.gameObject.activeInHierarchy, $"{cargo} has a visible hand prop");
            var animation = Crew.GetComponentInChildren<Animation>(true);
            Require(IsPose(animation, "Carry" + cargo + "Idle"), $"{cargo} uses its authored standing pose");
        }

        int SupplyBoxFor(int gun)
        {
            var stands = Ship.Rig.AmmoBoxStands;
            return Enumerable.Range(0, stands.Length).OrderBy(i =>
                (stands[i].position - Ship.Rig.Guns[gun].position).sqrMagnitude).First();
        }

        IEnumerator PreparePlayerGun(int gun, CannonAmmo ammo, bool walk = false)
        {
            int box = SupplyBoxFor(gun);
            Leave();
            foreach (var part in new[] { CannonAmmo.Powder, ammo })
            {
                int before = Crew.Score.Points;
                yield return CollectSupply(part, box, walk);
                Require(Crew.Score.Points == before, "taking a supply earns no points");
                if (walk && Array.IndexOf(Environment.GetCommandLineArgs(), "-ammo-pictures") >= 0)
                    yield return PhotographGameCamera("carrying-" + part + "-" + type, withHud: true);
                yield return ReachSupplyPoint(TestGunFoot(gun), walk);
                yield return UseKey();
                Require(Crew.StationName.EndsWith("舷炮") && Crew.CarriedAmmo == part && !Crew.IsAiming,
                    $"E starts timed insertion of {part} at gun {gun}; prompt={Crew.Prompt}");
                yield return Frames(CannonLoadFrames);
                Require(Ship.GetGunLoad(gun) == part && Crew.CarriedAmmo == CannonAmmo.None && Crew.Score.Points == before + 20,
                    $"{part} consumed once at gun {gun} for exactly 20 points");
            }
            Require(Crew.IsAiming && Ship.IsLoaded(gun), "the completed cannon can be aimed and fired");
            if (ammo is CannonAmmo.Grape or CannonAmmo.Grapple)
            {
                yield return new WaitForEndOfFrame();
                var direction = NavalShip.ShotDirection(Ship.Rig.Guns[gun], Crew.GunYaw, Crew.GunPitch);
                var eye = Ship.Rig.GunMuzzles[gun].position + direction * .08f;
                Require(Vector3.Distance(game.MainCamera.transform.position, eye) < .03f &&
                    Vector3.Angle(game.MainCamera.transform.forward, direction) < .15f &&
                    !Crew.TryGetGunSightPoint(100f, out _), $"{ammo} sight follows its muzzle and short-range aim");
            }
        }

        IEnumerator CheckPlayerSupplies(ShipType choice)
        {
            type = choice;
            game.SelectShip(type);
            game.StartVoyage();
            Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(Ship, game.Navy))
            {
                yield return null;
                Leave();
                Require(Ship.Rig.AmmoBoxes.Length == (Small ? 4 : 9) &&
                    Ship.Rig.AmmoBoxStands.Length == Ship.Rig.AmmoBoxes.Length, "all exported ammunition boxes have pickup stations");
                int gun = ApproachWeatherGun();
                int chest = SupplyBoxFor(gun);
                int initial = Crew.Score.Points;
                yield return CollectSupply(CannonAmmo.Round, chest);
                MoveToTestGun(gun);
                yield return UseKey();
                yield return Frames(CannonLoadFrames + 1);
                Require(Ship.GetGunLoad(gun) == CannonAmmo.None && Crew.CarriedAmmo == CannonAmmo.Round &&
                    Crew.Score.Points == initial, "a projectile cannot be loaded before powder");
                Leave();
                yield return CollectSupply(CannonAmmo.Powder, chest);
                MoveToTestGun(gun);
                Tick(new CrewCommand { UsePressed = true });
                Crew.Tick(default, .44f);
                Require(Crew.HoldProgress > .39f && Crew.HoldProgress < .55f && Ship.GetGunLoad(gun) == CannonAmmo.None,
                    "gun remains empty during the first half-second");
                Leave();
                Require(Crew.HoldProgress == 0f && Crew.CarriedAmmo == CannonAmmo.Powder && Crew.Score.Points == initial,
                    "interrupted insertion keeps the supply and awards no score");
                foreach (var ammo in new[] { CannonAmmo.Round, CannonAmmo.Grape, CannonAmmo.Grapple })
                {
                    yield return PreparePlayerGun(gun, ammo, walk: ammo == CannonAmmo.Round);
                    int score = Crew.Score.Points;
                    yield return Frames(4);
                    Require(!Ship.TryLoad(gun, ammo, Crew) && Crew.Score.Points == score, "repeated completion gives no additional score");
                    Tick(new CrewCommand { AttackPressed = true, FirePressed = true });
                    yield return WaitForBroadsideDischarge(Ship, gun);
                    Require(!Ship.IsLoaded(gun) && !Ship.Fire(gun, 0f, 0f, Crew), "one trigger consumes exactly one " + ammo);
                    Leave();
                    for (int frame = 0; frame < 150 && (FindAnyObjectByType<RoundShot>() || Ship.GrappleInFlight); frame++)
                        yield return null;
                }
            }
            game.ReturnToMenu();
            yield return null;
        }
    }
}
