using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        IEnumerator CheckPlayerCannonResults()
        {
            using var preferences = new NavalSettings.IsolatedPreferences();
            NavalSettings.FriendlyFire = false;
            type = ShipType.Sloop;
            game.StartFleetBattle(1, true);
            Crew.ReadDeviceInput = false;
            var sea = new Vector3(0f, 0f, -1100f);
            foreach (var vessel in game.Ships)
            {
                vessel.enabled = vessel.Company.enabled = vessel.Flooding.enabled = false;
                var berth = vessel == Ship ? sea : vessel.transform.position;
                vessel.transform.SetPositionAndRotation(new Vector3(berth.x, -vessel.Draft, berth.z), Quaternion.identity);
                foreach (var sailor in vessel.ScoringCrew) CannonHurtbox(sailor.Member).enabled = false;
            }
            var enemy = game.Ships.First(vessel => !vessel.IsPirate && vessel.Definition.Type == type);
            var friend = game.Ships.First(vessel => vessel.IsPirate && vessel != Ship && vessel.Definition.Type == type);
            Vector3 enemyBerth = enemy.transform.position, friendBerth = friend.transform.position;
            int gunIndex = ApproachWeatherGun();
            yield return HoldRouteCheck.FaceAfterApproach(game, Ship.Rig.Guns[gunIndex]);
            var gun = Ship.Rig.Guns[gunIndex];
            yield return UseKey();
            Require(Crew.IsAiming && Crew.StationName == "右舷炮", "keyboard E occupied the player's starboard cannon");
            yield return PreparePlayerGun(gunIndex, CannonAmmo.Round);
            yield return new WaitForEndOfFrame();
            Require(Ship.IsLoaded(gunIndex), "player prepared the first round at the occupied cannon");
            RequireCannonResult(null, null);

            var gunner = Ship.Company.Mates[0];
            int aiGun = System.Array.FindIndex(Ship.Rig.Guns, candidate => Vector3.Dot(candidate.forward, Ship.transform.right) < -.8f);
            Ship.Load(aiGun, gunner);
            var beforeAi = SnapshotCannonPoints();
            Require(Ship.Fire(aiGun, 0f, NavalShip.MinGunPitch, gunner), "AI crew member launched from another cannon");
            yield return WaitForCannonResult(FindAnyObjectByType<RoundShot>());
            RequireCannonPoints(beforeAi, gunner, -20, null, "AI-authored miss");
            RequireCannonResult(null, null);

            AimAtResultHull(gun, enemy, 52f);
            yield return UseKey(Key.Space);
            yield return WaitForBroadsideDischarge(Ship, gunIndex);
            var shot = FindAnyObjectByType<RoundShot>();
            Require(shot && !Ship.IsLoaded(gunIndex), "Space launched the occupied player's projectile");
            RequireCannonResult(null, null);
            yield return WaitForCannonResult(shot);
            Require(enemy.Flooding.ActiveLeaks == 1 && Ship.HitsLanded == 1, "player round struck the real enemy hull and opened a breach");
            RequireCannonResult(CannonShotResult.EnemyShip, "命中敌船");
            yield return Photograph("cannon-result-enemy-ship");
            yield return PreparePlayerGun(gunIndex, CannonAmmo.Round);
            yield return new WaitForEndOfFrame();
            Require(Ship.IsLoaded(gunIndex), "player finished reloading the same cannon");
            RequireCannonResult(null, null);
            enemy.transform.position = enemyBerth;

            AimAtResultHull(gun, friend, 52f);
            yield return UseKey(Key.Space);
            yield return WaitForBroadsideDischarge(Ship, gunIndex);
            RequireCannonResult(null, null);
            yield return WaitForCannonResult(FindAnyObjectByType<RoundShot>());
            Require(friend.Flooding.ActiveLeaks == 0 && Ship.HitsLanded == 1,
                "protected friendly hull blocked the projectile without applying damage");
            RequireCannonResult(CannonShotResult.FriendlyShip, "命中友船");
            yield return Photograph("cannon-result-friendly-ship");
            yield return UseKey();
            Require(!Crew.IsAiming, "keyboard E left the cannon after friendly contact");
            RequireCannonResult(null, null);
            friend.transform.position = friendBerth;

            var nextGun = Ship.Rig.Guns.First(candidate => candidate != gun &&
                Vector3.Dot(candidate.forward, Ship.transform.right) > .9f);
            gunIndex = System.Array.IndexOf(Ship.Rig.Guns, nextGun);
            yield return ApproachGun(nextGun);
            yield return UseKey();
            Require(Crew.IsAiming && Crew.StationName == "右舷炮", "player occupied a different cannon");
            RequireCannonResult(null, null);
            yield return PreparePlayerGun(gunIndex, CannonAmmo.Round);
            Require(Ship.IsLoaded(gunIndex), "player finished loading the second cannon");
            Tick(new CrewCommand { Look = Vector2.up * 1000f });
            Tick(new CrewCommand { FirePressed = true });
            yield return WaitForBroadsideDischarge(Ship, gunIndex);
            shot = FindAnyObjectByType<RoundShot>();
            Require(shot && !Ship.IsLoaded(gunIndex), "normal Fire command launched the second cannon");
            yield return new WaitForEndOfFrame();
            RequireCannonResult(null, null);
            Vector3 retired = Vector3.positiveInfinity;
            shot.gameObject.AddComponent<RangeRetirementProbe>().Record = point => retired = point;
            yield return WaitForCannonResult(shot);
            float range = HorizontalCannonRange(nextGun.position, retired);
            Require(Mathf.Abs(range - 500f) < .01f, $"open-sea player round retired at {range:F3}m");
            RequireCannonResult(CannonShotResult.Miss, "未命中");
            yield return Photograph("cannon-result-miss");

            yield return CheckCannonCrewResult(nextGun, gunIndex, enemy);
            yield return CheckLateCannonResult(gunIndex);
            game.ReturnToMenu();
            yield return null;
        }

        void AimAtResultHull(Transform gun, NavalShip target, float range)
        {
            // This starboard sloop plank is also used by the independent damage checks.
            var plank = new Vector3(2.228373f, 1.65f, 6.65f);
            var heading = Quaternion.Euler(0f, 180f, 0f);
            var final = gun.position + Vector3.ProjectOnPlane(gun.forward, Vector3.up).normalized * range;
            Vector3 location = final - heading * plank;
            location.y = -target.Draft;
            target.transform.SetPositionAndRotation(location, heading);
            Vector3 offset = target.transform.TransformPoint(plank) - gun.position;
            float flight = (Planar(offset).magnitude - NavalShip.ShotSpawnOffset) / NavalShip.ShotSpeed;
            var aim = gun.InverseTransformDirection(offset + Vector3.up * (.5f * NavalShip.ShotDrop * flight * flight));
            float yaw = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Atan2(aim.y, new Vector2(aim.x, aim.z).magnitude) * Mathf.Rad2Deg;
            Tick(new CrewCommand { Look = new Vector2((yaw - Crew.GunYaw) / .10f, (pitch - Crew.GunPitch) / .085f) });
        }

        IEnumerator CheckCannonCrewResult(Transform gun, int gunIndex, NavalShip enemy)
        {
            yield return PreparePlayerGun(gunIndex, CannonAmmo.Round);
            Require(Ship.IsLoaded(gunIndex), "player reloaded before the isolated crew-contact shot");
            RequireCannonResult(null, null);
            var sailor = CombatDummy.Create(enemy.transform, "Cannon test deck sailor", Vector3.zero);
            var body = CannonHurtbox(sailor);
            Vector3 direction = NavalShip.ShotDirection(gun, Crew.GunYaw, Crew.GunPitch);
            Ship.GetShotLaunch(gun.position, direction, out var start, out var velocity);
            Vector3 contact = start + NavalShip.ShotDisplacement(velocity, .25f);
            sailor.transform.position += contact - body.transform.TransformPoint(body.center);
            int breaches = enemy.Flooding.ActiveLeaks;
            yield return UseKey(Key.Space);
            yield return WaitForBroadsideDischarge(Ship, gunIndex);
            yield return WaitForCannonResult(FindAnyObjectByType<RoundShot>());
            Require(sailor.Health == 0 && enemy.Flooding.ActiveLeaks == breaches && Ship.HitsLanded == 1,
                "player hit an enemy crew member without opening a hull breach");
            RequireCannonResult(CannonShotResult.EnemyShip, "命中敌船");
            Destroy(sailor.gameObject);
        }

        IEnumerator CheckLateCannonResult(int gunIndex)
        {
            yield return PreparePlayerGun(gunIndex, CannonAmmo.Round);
            var before = SnapshotCannonPoints();
            Tick(new CrewCommand { Look = Vector2.up * 1000f, FirePressed = true });
            yield return WaitForBroadsideDischarge(Ship, gunIndex);
            var airborne = FindAnyObjectByType<RoundShot>();
            Require(airborne && !Ship.IsLoaded(gunIndex), "player launched a round before leaving the occupied cannon");
            yield return UseKey();
            Require(airborne && !Crew.IsAiming, "the cannon round is still airborne when the player leaves");
            RequireCannonResult(null, null);
            yield return UseKey();
            Require(airborne && Crew.IsAiming, "the still-flying round belongs to a prior occupation of this cannon");
            yield return WaitForCannonResult(airborne);
            RequireCannonPoints(before, Crew, -20, null, "previous occupation round resolved normally");
            RequireCannonResult(null, null);
        }

        IEnumerator WaitForCannonResult(RoundShot shot)
        {
            Require(shot, "observe the live cannon round before impact or retirement");
            for (int i = 0; shot && i < 100; i++) yield return null;
            Require(!shot, "live cannon round resolved");
            // Device input is disabled in this fixture. Supply the idle crew update
            // that normally refreshes the prompt after an asynchronous discharge.
            Tick();
            yield return new WaitForEndOfFrame();
        }

        void RequireCannonResult(CannonShotResult? expected, string text)
        {
            var live = game.transform.Find("航海界面/航行界面");
            var sight = live.Find("炮位瞄点");
            var result = (RectTransform)sight.Find("炮击结果");
            Require(!sight.Find("炮位转角"), "cannon sight has no numeric yaw or pitch panel");
            Require(Crew.GunShotResult == expected && result.gameObject.activeInHierarchy == expected.HasValue,
                $"occupied cannon result is {Crew.GunShotResult?.ToString() ?? "empty"} with HUD visible={result.gameObject.activeInHierarchy}");
            if (!expected.HasValue) return;
            var label = result.Find("结果").GetComponent<TextMeshProUGUI>();
            var prompt = (RectTransform)live.Find("操作提示");
            var reload = prompt.Find("当前操作").GetComponent<TextMeshProUGUI>();
            var low = RectTransformUtility.WorldToScreenPoint(null, result.TransformPoint(new Vector2(0f, result.rect.yMin)));
            var high = RectTransformUtility.WorldToScreenPoint(null, prompt.TransformPoint(new Vector2(0f, prompt.rect.yMax)));
            Require(label.text == text && VisibleCannonGlyphs(label, text) && prompt.gameObject.activeInHierarchy &&
                reload.text == "空炮 · 到弹药箱取火药    E 离开" && VisibleCannonGlyphs(reload, "空炮") && low.y > high.y,
                $"{text} is rendered in its own row above the empty-gun supply prompt " +
                $"(result='{label.text}', prompt='{reload.text}', separation={low.y - high.y:F1}px)");
        }

        static bool VisibleCannonGlyphs(TMP_Text label, string text)
        {
            label.ForceMeshUpdate();
            var info = label.textInfo;
            if (info.characterCount < text.Length) return false;
            for (int i = 0; i < text.Length; i++)
            {
                var glyph = info.characterInfo[i];
                if (glyph.character != text[i] || (!char.IsWhiteSpace(text[i]) &&
                    (!glyph.isVisible || glyph.textElement?.unicode != text[i]))) return false;
            }
            return true;
        }
    }
}
