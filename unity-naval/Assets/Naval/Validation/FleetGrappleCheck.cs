using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        public static void BeginGrapple(NavalGame session, string directory)
        {
            var check = session.gameObject.AddComponent<FleetCheck>();
            check.StartCheck(session, directory, "grapple-check", "Fleet grapple boarding", check.RunGrapple());
        }

        IEnumerator RunGrapple()
        {
            string[] args = Environment.GetCommandLineArgs();
            int start = Array.IndexOf(args, "-grapple-section");
            string section = start < 0 ? "all" : start + 1 < args.Length ? args[start + 1] : "";
            Require(section is "all" or "core" or "crew" or "damage" or "manual" or "shot" or "sight",
                $"grapple section '{section}' must be all, core, crew, damage, manual, shot or sight");
            yield return null;
            Require(game.IsInMenu, "grapple acceptance starts in the fleet menu");
            if (section is "all" or "core")
            {
                yield return CheckGrappleVoyage(ShipType.Sloop);
                yield return CheckGrappleVoyage(ShipType.Brigantine);
                yield return CheckGrappleAI(false);
                yield return CheckGrappleAI(true);
            }
            if (section is "all" or "manual" or "shot" or "sight")
            {
                var mouse = InputSystem.AddDevice<Mouse>();
                try
                {
                    if (section is "all" or "manual") yield return CheckPlayerGrappleInput(mouse);
                    if (section is "all" or "shot") yield return RunGrappleShot(mouse);
                    if (section is "all" or "shot" or "sight")
                    {
                        yield return CheckManualSwivel(mouse, ShipType.Sloop);
                        yield return CheckManualSwivel(mouse, ShipType.Brigantine);
                    }
                }
                finally { InputSystem.RemoveDevice(mouse); }
            }
            if (section is "all" or "crew") yield return RunGrappleCrew();
            if (section is "all" or "damage") yield return RunGrappleDamage();
        }

        IEnumerator CheckPlayerGrappleInput(Mouse mouse)
        {
            type = ShipType.Sloop;
            game.SelectShip(type);
            game.StartVoyage();
            var target = game.Navy;
            Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(Ship, target))
            {
                int index = StarboardGun(Ship);
                var selected = Ship.Rig.Guns[index];
                var direction = GrappleLane(target, index, 34f);
                Require(LoadHook(Ship, index), "gun receives powder then a hook");
                yield return ApproachGun(selected);
                yield return UseKey(Key.E);
                Require(Crew.IsAiming, "E enters the ordinary gun sight");
                var angles = GunTestAngles(selected, direction);
                yield return SwivelMouse(mouse, new Vector2(angles.x / .10f, angles.y / .085f));
                yield return SwivelMouse(mouse, Vector2.zero, click: true);
                yield return WaitForBroadsideDischarge(Ship, index);
                var tether = Ship.GetComponentInChildren<GrappleTether>();
                Require(tether && Ship.GrappleInFlight && tether.Source == Ship && tether.GunIndex == index &&
                    Vector3.Distance(tether.Origin, Ship.Rig.GunMuzzles[index].position) < .10f,
                    "left click launched from the E-selected starboard muzzle");
                for (int i = 0; i < 35 && !Ship.IsBoarding && Ship.GrappleInFlight; i++) yield return null;
                float range = tether ? Vector3.Distance(tether.Origin, tether.HitPosition) : float.NaN;
                Require(Ship.BoardingOpponent == target && target.BoardingOpponent == Ship && range is > 33.5f and < 34.5f,
                    $"the player-fired hook passed through live flight and struck the enemy hull at {range:F2}m");
                var impacts = game.GetComponent<NavalAudio>().GetComponentsInChildren<AudioSource>()
                    .Where(source => source.isPlaying && source.clip && source.clip.name == "01-hook-impact").ToArray();
                Require(impacts.Length == 1 && impacts[0].spatialBlend > .9f &&
                    Vector3.Distance(impacts[0].transform.position, tether.HitPosition) < .5f,
                    "the hook fired by left click played one positional metal impact at the struck hull");
                CheckGrappleVisual(tether);
            }
            game.ReturnToMenu();
            yield return null;
        }

        IEnumerator CheckGrappleVoyage(ShipType choice)
        {
            type = choice;
            game.SelectShip(choice);
            game.StartVoyage();
            Crew.ReadDeviceInput = false;
            var target = game.Navy;
            using (new AcceptanceCompanyFixture(Ship, target))
            {
                CheckSwivelModels(Ship);
                var hull = Ship.Rig.OuterPlanking.First(filter => filter.sharedMesh.uv2.Any(uv => uv.x >= 0f && uv.y >= 0f));
                var surface = hull.GetComponent<Renderer>().sharedMaterial;
                var mask = surface.GetTexture("_WeatherMap");
                var crate = Ship.Rig.AmmoBoxes.Last();
                var crateMesh = Ship.Rig.transform.Find(crate.name.Replace("_Center", "")).GetComponent<MeshRenderer>();
                var atlas = crateMesh.sharedMaterial.GetTexture("_BaseMap");
                float strength = surface.GetFloat("_WeatherEnabled");
                Require(mask && mask.width == 2048 && strength == 1f && atlas && atlas.width == 1024,
                    $"{type} hull={hull.name}/{surface.name} mask={mask?.name}/{mask?.width}, strength={strength}, crate atlas={atlas?.name}/{atlas?.width}");
                Vector3 crateCentre = crate.position + Ship.transform.up * .24f;
                Vector3 inboard = -Mathf.Sign(crate.localPosition.x) * Ship.transform.right;
                yield return WreckPhoto(type + "-ammunition-box", crateCentre + inboard * 1.7f + Ship.transform.up * 1.05f,
                    crateCentre);
                int index = StarboardGun(Ship);
                Require(Ship.GrappleReady && target.GrappleReady && !Ship.CanFire(index) && !Ship.Fire(index, 0f, 0f),
                    "both hulls are free and an empty cannon cannot launch a hook");
                Require(LoadHook(Ship, index), "initial hook loaded in two stages");

                if (Small)
                {
                    Vector3 farDirection = GrappleLane(target, index, 50.7f);
                    Require(FireLoadedHook(Ship, index, farDirection) && Ship.GrappleInFlight,
                        "a shot beyond the range boundary still launches");
                    var shot = Ship.GetComponentInChildren<GrappleTether>();
                    Require(shot && !FireLoadedHook(Ship, index, farDirection) &&
                        !Ship.Fire(index, 0f, 0f),
                        "one in-flight hook occupies the whole ship, including its other swivel");
                    yield return Frames(5);
                    Require(Ship.GrappleInFlight && Vector3.Distance(shot.Origin, shot.transform.position) > 7f,
                        "the visible hook traverses open water before contact");
                    for (int i = 0; i < 35 && Ship.GrappleInFlight; i++) yield return null;
                    Require(!Ship.GrappleInFlight && !Ship.IsBoarding && !target.IsBoarding && Ship.GrappleReady && !Ship.IsLoaded(index),
                        "the actual side of the opposing ship beyond 50 m cannot catch the hook");
                    Require(LoadHook(Ship, index), "another hook requires fresh powder and a projectile");
                }

                Vector3 direction = GrappleLane(target, index, Small ? 34f : 21f, Small ? 180f : 162f);
                double fired = Time.timeAsDouble;
                var gun = Ship.Rig.GunMuzzles[index];
                Require(FireLoadedHook(Ship, index, direction), $"a real {type} hook launches from the selected cannon");
                var tether = Ship.GetComponentInChildren<GrappleTether>();
                Require(tether && tether.GunIndex == index && Vector3.Distance(tether.Origin, gun.position) < .005f,
                    "the launched hook retains its gun and origin");
                for (int i = 0; i < 40 && !Ship.IsBoarding && Ship.GrappleInFlight; i++) yield return null;
                Require(Ship.IsBoarding && target.IsBoarding && Ship.BoardingOpponent == target &&
                    target.BoardingOpponent == Ship && !Ship.GrappleInFlight && !target.GrappleReady,
                    $"physical hook flight joined both ships in {Time.timeAsDouble - fired:F2} s");
                float hitRange = Vector3.Distance(tether.Origin, tether.HitPosition);
                Require(hitRange <= NavalShip.GrappleRange + .015f && hitRange > (Small ? 33.3f : 20f),
                    $"actual collision lies {hitRange:F2} m from the muzzle at fire time");
                Vector3 targetAnchor = target.transform.InverseTransformPoint(Ship.HookPosition);
                yield return new WaitForEndOfFrame();
                CheckGrappleVisual(tether);

                Vector2 sourceStart = HullCentre(Ship), targetStart = HullCentre(target);
                float initialGap = Vector2.Distance(sourceStart, targetStart);
                float initialCourse = target.Course;
                double drawStarted = Time.timeAsDouble;
                while (Time.timeAsDouble - drawStarted < 2d) yield return null;
                float sampleTime = (float)(Time.timeAsDouble - drawStarted);
                float sourceSpeed = Vector2.Distance(sourceStart, HullCentre(Ship)) / sampleTime;
                float targetSpeed = Vector2.Distance(targetStart, HullCentre(target)) / sampleTime;
                Require(!Ship.BoardingAlongside && Mathf.Abs(sourceSpeed - .75f) < .02f &&
                    Mathf.Abs(targetSpeed - .75f) < .02f,
                    $"{type} hulls close at {sourceSpeed:F2} + {targetSpeed:F2} m/s during the first {sampleTime:F2}s");
                if (!Small)
                {
                    float turnSpeed = Mathf.Abs(Mathf.DeltaAngle(initialCourse, target.Course)) / sampleTime;
                    Require(Mathf.Abs(turnSpeed - 6.25f) < .05f,
                        $"the angled brigantine turns alongside at {turnSpeed:F2} degrees/s");
                }
                while (!Ship.BoardingAlongside && Time.timeAsDouble - drawStarted < 40d) yield return null;
                float gap = Vector2.Distance(HullCentre(Ship), HullCentre(target));
                var separation = (HullCentre(target) - HullCentre(Ship)).normalized;
                var heading = new Vector2(Ship.transform.forward.x, Ship.transform.forward.z).normalized;
                Require(Ship.BoardingAlongside && target.BoardingAlongside && initialGap - gap > 10f &&
                    Mathf.Abs(Vector2.Dot(separation, heading)) < .04f &&
                    Vector2.Distance(sourceStart, HullCentre(Ship)) > 4f &&
                    Vector2.Distance(targetStart, HullCentre(target)) > 4f &&
                    Mathf.Abs(gap - Ship.Definition.Beam - .35f) < .24f,
                    $"the rope drew the actual hulls alongside from {initialGap:F2} m to {gap:F2} m in {Time.timeAsDouble-drawStarted:F2}s");
                yield return new WaitForEndOfFrame();
                Require(Vector3.Distance(targetAnchor, target.transform.InverseTransformPoint(Ship.HookPosition)) < .01f,
                    "the moving hook tip remains attached to the same point on the opposing hull");
                CheckGrappleVisual(tether);
                Ship.SetHelm(1f);
                target.SetHelm(-1f);
                Ship.SetSailStep(2);
                target.SetSailStep(2);
                var held = HullCentre(Ship);
                yield return Frames(12);
                Require(Ship.Anchored && target.Anchored && Ship.Speed < .001f && target.Speed < .001f &&
                    Mathf.Abs(Ship.Rudder) < .001f && Mathf.Abs(target.Rudder) < .001f &&
                    Vector2.Distance(held, HullCentre(Ship)) < .015f,
                    "locked hulls reject both helm and sail commands while joined");

                if (Small)
                {
                    var focus = (tether.Muzzle.position + tether.HitPosition) * .5f;
                    yield return WreckPhoto("sloop-swivel-and-grapnel", focus + new Vector3(0f, 4.5f, -5f), focus);
                    Require(target.TryDetachGrapple() && !Ship.IsBoarding && !target.IsBoarding &&
                        Ship.GrappleReady && target.GrappleReady && !Ship.IsLoaded(index) && !Ship.TryDetachGrapple(),
                        "one manual removal clears the shared link and leaves the gun empty");
                    yield return Frames(1);
                    Require(!tether, "removing the hook destroys its live rope and visual");
                    CheckGrappleDistanceRule(target, index);
                }
                else
                {
                    foreach (var mate in target.Company.Mates) mate.TakeDamage(100);
                    yield return Frames(2);
                    Require(target.Company.LivingCrewCount == 0 && target.Flooding.IsSunk &&
                        !Ship.IsBoarding && !target.IsBoarding && game.IsGameOver && game.WonVoyage,
                        "losing every sailor while attached sinks the enemy hull and wins the duel");
                }
            }
            game.ReturnToMenu();
            yield return null;
        }

        int CheckSwivelModels(NavalShip vessel)
        {
            var guns = vessel.Rig.SwivelGuns;
            int expected = vessel.Definition.Type == ShipType.Sloop ? 2 : 4;
            Require(guns.Length == expected &&
                guns.Count(gun => vessel.Rig.transform.InverseTransformPoint(gun.Pivot.position).x > 0f) == expected / 2,
                $"{vessel.Definition.Type} contains {expected} authored swivels split across both gunwales");
            foreach (var gun in guns)
            {
                var basePart = vessel.Rig.transform.Find(gun.Station.name + "_Base");
                var barrel = gun.Muzzle.parent;
                Require(basePart && barrel.parent == gun.Pivot &&
                    basePart.TryGetComponent<MeshRenderer>(out var baseMesh) && baseMesh.enabled &&
                    gun.Pivot.TryGetComponent<MeshRenderer>(out var yokeMesh) && yokeMesh.enabled &&
                    barrel.TryGetComponent<MeshRenderer>(out var barrelMesh) && barrelMesh.enabled &&
                    barrel.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh.vertexCount > 500,
                    $"{gun.Station.name} binds a separate live base, turning yoke and barrel");
                Vector3 rest = gun.Muzzle.position, fixedBase = basePart.position, station = gun.Station.position;
                Vector3 aim = (gun.RestForward + vessel.transform.up * .26f + vessel.transform.forward * .24f).normalized;
                gun.Aim(aim);
                Require(Vector3.Angle(gun.Muzzle.forward, aim) < .06f && Vector3.Distance(gun.Muzzle.position, rest) > .08f &&
                    Vector3.Distance(basePart.position, fixedBase) < .001f && Vector3.Distance(gun.Station.position, station) < .001f,
                    $"{gun.Station.name} moves the physical muzzle in yaw and pitch with its station and base fixed");
                gun.ResetAim();
                Require(Vector3.Distance(gun.Muzzle.position, rest) < .001f, "the muzzle returns to the original painted pose");
            }
            int index = Array.FindIndex(guns, gun => Vector3.Dot(gun.RestForward, vessel.transform.right) > .7f);
            Require(index >= 0, "an authored starboard swivel is available for the firing lane");
            return index;
        }

        static int StarboardGun(NavalShip ship) =>
            Array.FindIndex(ship.Rig.Guns, gun => Vector3.Dot(gun.forward, ship.transform.right) > .7f);

        internal static bool LoadHook(NavalShip ship, int index) =>
            ship.TryLoad(index, CannonAmmo.Powder) && ship.TryLoad(index, CannonAmmo.Grapple);

        static Vector2 GunTestAngles(Transform gun, Vector3 direction)
        {
            var local = gun.InverseTransformDirection(direction);
            return new Vector2(Mathf.Atan2(local.x, local.z), Mathf.Atan2(local.y, new Vector2(local.x,local.z).magnitude)) * Mathf.Rad2Deg;
        }

        static bool FireLoadedHook(NavalShip ship, int index, Vector3 direction, CrewDamageTarget gunner = null)
        {
            var angles = GunTestAngles(ship.Rig.Guns[index], direction);
            return ship.Fire(index, angles.x, angles.y, gunner);
        }

        // A collision fixture still needs the live projectile associated with the firing cannon.
        internal static bool LaunchFixtureHook(NavalShip source, int index) =>
            LoadHook(source, index) && source.Fire(index, 0f, 0f);

        Vector3 GrappleLane(NavalShip target, int index, float range, float targetCourse = 180f)
        {
            // Reset only the fixture's starting poses. All subsequent flight and docking are live.
            Vector3 origin = new(920f, 0f, -280f);
            Ship.PlaceAtSea(origin, 0f);
            var gun = Ship.Rig.GunMuzzles[index];
            float x = range + Ship.Definition.Beam;
            Vector3 direction = default;
            float measured = 0f;
            for (int i = 0; i < 4; i++)
            {
                target.PlaceAtSea(origin + Vector3.right * x, targetCourse);
                Physics.SyncTransforms();
                Vector3 amid = target.transform.InverseTransformPoint(gun.position);
                var point = target.transform.TransformPoint(0f, target.Definition.Data.mainDeck - .24f, amid.z);
                Vector3 bore = (point - gun.position).normalized;
                Require(Ship.CastHook(gun.position, bore, 70f, out var hit, out var struck) && struck == target,
                    $"{type} range fixture uses the actual opposing hull collider");
                measured = hit.distance;
                Require(GrappleTether.TryGetLaunchDirection(gun.position, hit.point, out direction),
                    "the physical muzzle has a low ballistic arc to the measured planking");
                x += range - measured;
            }
            Require(Mathf.Abs(measured - range) < .05f, $"measured real muzzle-to-planking contact at {measured:F2} m");
            return direction;
        }

        void CheckGrappleDistanceRule(NavalShip target, int index)
        {
            var gun = Ship.Rig.GunMuzzles[index];
            Vector3 origin = gun.position;
            Require(LaunchFixtureHook(Ship, index), "newly loaded cannon supplies the distance fixture");
            Vector3 boundary = new(40f, 30f, 0f);
            Require(!Ship.TryAttachGrapple(target, index, origin + boundary + Vector3.up * .1f, -Vector3.right),
                "the 50 m boundary measures all three axes, even when horizontal displacement is only 40 m");
            Require(Ship.TryAttachGrapple(target, index, origin + boundary, -Vector3.right),
                "the 40 m by 30 m fixture at exactly 50 m is accepted");
            Require(Ship.TryDetachGrapple(), "the distance fixture leaves no shared grapple behind");
        }

        void CheckGrappleVisual(GrappleTether tether)
        {
            Require(tether && tether.TryGetComponent<MeshRenderer>(out var mesh) && mesh.enabled && mesh.sharedMaterial &&
                tether.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh && filter.sharedMesh.vertexCount > 60,
                "the visibly attached hook has a rendered grapnel body");
            var rope = tether.GetComponentInChildren<LineRenderer>();
            int points = rope ? rope.positionCount : 0;
            Require(rope && rope.enabled && rope.sharedMaterial && rope.useWorldSpace && points > 2,
                $"rope renderer='{(rope ? rope.name : "missing")}' enabled={rope && rope.enabled} " +
                $"material={rope && rope.sharedMaterial} world-space={rope && rope.useWorldSpace} points={points}");
            // The eye is behind the prongs. PoseAttached keeps the hook root 25 mm above the ray contact.
            Vector3 eye = tether.transform.TransformPoint(0f, 0f, .5f);
            Vector3 start = rope.GetPosition(0), end = rope.GetPosition(points - 1);
            float muzzleError = Vector3.Distance(start, tether.Muzzle.position);
            float eyeError = Vector3.Distance(end, eye);
            float hullOffset = Vector3.Distance(tether.HitPosition, tether.transform.position);
            Require(muzzleError < .025f && eyeError < .025f && Mathf.Abs(hullOffset - .025f) < .007f,
                $"rope-to-muzzle error={muzzleError:F4}m, rope-to-eye error={eyeError:F4}m, " +
                $"hook-to-hull offset={hullOffset:F4}m (expected .0250m), rope world points={start:F3}->{end:F3}");
        }

        IEnumerator CheckGrappleAI(bool fleet)
        {
            type = ShipType.Sloop;
            if (fleet) game.StartFleetBattle(0, true);
            else
            {
                game.SelectShip(type);
                game.StartVoyage();
            }
            type = Ship.Definition.Type;
            Crew.ReadDeviceInput = false;
            var ai = game.Navy;
            var secondAI = fleet ? game.Ships[4] : null;
            var alternate = fleet ? game.Ships[1] : null;
            var spare = fleet ? game.Ships[2] : null;
            using (new AcceptanceCompanyFixture(game.Ships.Where(v => v != ai && v != secondAI).ToArray()))
            {
                var position = new Vector3(920f, 0f, -280f);
                var isolated = position + Vector3.forward * 175f;
                Ship.PlaceAtSea(position, 0f);
                ai.PlaceAtSea(position + Vector3.right * 31f, 180f);
                if (fleet)
                {
                    alternate.PlaceAtSea(isolated, 0f);
                    secondAI.PlaceAtSea(isolated + Vector3.right * 31f, 180f);
                    spare.PlaceAtSea(position - Vector3.forward * 155f, 0f);
                    game.Ships[5].PlaceAtSea(isolated + Vector3.forward * 180f, 180f);
                }
                Physics.SyncTransforms();
                double began = Time.timeAsDouble;
                while (!Ship.IsBoarding && Time.timeAsDouble - began < 90) yield return null;
                Require(Ship.BoardingOpponent == ai && ai.BoardingOpponent == Ship,
                    $"active {(fleet ? "3v3" : "1v1")} AI selected, fired and caught its opponent without a direct attachment fixture");
                if (fleet)
                {
                    while (!alternate.IsBoarding && Time.timeAsDouble - began < 90) yield return null;
                    Require(alternate.BoardingOpponent == secondAI && secondAI.BoardingOpponent == alternate,
                        "separate AI companies can engage two independent pairs in 3v3");
                    var hit = ai.HookPosition;
                    spare.PlaceAtSea(new Vector3(hit.x + 18f, 0f, hit.z), 0f);
                    for (int i = 0; i < spare.Rig.Guns.Length; i++)
                    {
                        var muzzle = spare.Rig.GunMuzzles[i];
                        Require(Vector3.Distance(muzzle.position, hit) < 50f &&
                            !spare.TryAttachGrapple(ai, i, hit, Vector3.right), "a third ship in range cannot claim an attached enemy");
                    }
                    Require(spare.GrappleReady && !spare.TryAimGrappleAt(StarboardGun(spare), ai, out _) && Ship.BoardingOpponent == ai &&
                        !spare.IsBoarding && alternate.BoardingOpponent == secondAI,
                        "a ready third ship skips the unavailable pair, and both existing links survive");
                    SinkBattleFixture(ai);
                    Require(!Ship.IsBoarding && !ai.IsBoarding, "sinking a linked fleet ship retires its hook");
                    double sunkAt = Time.timeAsDouble;
                    while (ai.Flooding.IsSunk && Time.timeAsDouble - sunkAt < 33) yield return null;
                    Require(!ai.Flooding.IsSunk && ai.GrappleReady && !ai.GrappleInFlight,
                        "a respawned ship starts with no live hook and no in-flight projectile");
                }
            }
            game.ReturnToMenu();
            yield return null;
        }
    }
}
