using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace Galleon
{
    public sealed partial class NavalAudioCheck
    {
        IEnumerator CheckSettingsMenu()
        {
            var menu = game.Menu;
            var backgroundBehavior = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                yield return Tap(keyboard, Key.RightArrow);
                var afterRight = EventSystem.current.currentSelectedGameObject;
                yield return Tap(keyboard, Key.UpArrow);
                var afterUp = EventSystem.current.currentSelectedGameObject;
                Require(EventSystem.current.currentSelectedGameObject == menu.SettingsButton.gameObject,
                    $"main menu keyboard navigation reaches Settings (right={afterRight}, up={afterUp})");
                yield return Tap(keyboard, Key.Enter);
                Require(EventSystem.current.currentSelectedGameObject == menu.EffectsSlider.gameObject &&
                    menu.EffectsSlider.value == 100 && menu.VoicesSlider.value == 100 && NavalSettings.FriendlyFire,
                    "Settings opens with full original mix, friendly fire enabled and first slider focused");
                yield return Tap(keyboard, Key.LeftArrow);
                Require(menu.EffectsSlider.value == 99 && menu.VoicesSlider.value == 100,
                    "left arrow independently adjusts focused effects slider");
                yield return Tap(keyboard, Key.Escape);
                Require(EventSystem.current.currentSelectedGameObject == menu.SettingsButton.gameObject,
                    "Escape returns focus to the main menu Settings button");
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = backgroundBehavior;
            }

            PointerPress(menu.SettingsButton);
            yield return null;
            PointerPress(menu.EffectsSlider, .40f);
            PointerPress(menu.VoicesSlider, .70f);
            PointerPress(menu.FriendlyButton);
            PointerPress(menu.BackFromSettings);
            yield return null;
            PointerPress(menu.SettingsButton);
            Require(menu.EffectsSlider.value == 40 && menu.VoicesSlider.value == 70 && !NavalSettings.FriendlyFire,
                "mouse-edited 40% effects, 70% voices and disabled friendly fire reload on reopening Settings");
            yield return new WaitForEndOfFrame();
            var capture = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                string directory = Path.GetDirectoryName(receipt);
                if (capture && capture.GetPixels32().Where((_, i) => i % 503 == 0).Distinct().Take(40).Count() >= 30)
                {
                    File.WriteAllBytes(Path.Combine(directory, "settings-menu.png"), capture.EncodeToPNG());
                    Require(true, "captured rendered settings and ship preview from the player window");
                }
                else FleetCheck.PhotographFleetMenuCamera(game, directory, "settings-menu", Require);
            }
            finally { if (capture) Destroy(capture); }
            PointerPress(menu.BackFromSettings);
        }

        static IEnumerator Tap(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        void PointerPress(Selectable control, float fraction = .5f)
        {
            Canvas.ForceUpdateCanvases();
            var rect = control is Slider slider ? (RectTransform)slider.handleRect.parent : (RectTransform)control.transform;
            var position = rect.rect.center;
            position.x = Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, fraction);
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(position)),
                button = PointerEventData.InputButton.Left
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            var target = hits.Count > 0 ? ExecuteEvents.GetEventHandler<IPointerDownHandler>(hits[0].gameObject) : null;
            Require(target == control.gameObject, $"pointer reaches {control.name} at {pointer.position} " +
                $"(active={control.isActiveAndEnabled}, top={(hits.Count == 0 ? "none" : hits[0].gameObject.name)})");
            ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerClickHandler);
        }

        void CheckVolumeGroups(AudioSource voice)
        {
            var sea = Playing(Sea);
            var birds = Sources().Single(s => s.clip && s.clip.name == Gulls);
            var effect = Playing(Cannon);
            Require(Mathf.Approximately(sea.volume, .32f * .4f) && Mathf.Approximately(birds.volume, .39f * .4f) &&
                Mathf.Approximately(effect.volume, .65f * .4f) && Mathf.Approximately(voice.volume, .86f * .7f),
                "sea, gulls, cannon and sailor voice use independent saved gains on original mix");
            NavalSettings.EffectsPercent = 0;
            Require(sea.volume == 0 && birds.volume == 0 && effect.volume == 0 && voice.volume > 0,
                "muting effects leaves playing sailor voice audible");
            NavalSettings.EffectsPercent = 40;
            NavalSettings.VoicesPercent = 0;
            Require(voice.volume == 0 && effect.volume > 0 && sea.volume > 0,
                "muting sailor voices leaves current nonvoice sounds audible");
            NavalSettings.VoicesPercent = 70;
        }

        IEnumerator CheckFriendlyFire()
        {
            game.StartFleetBattle(1, true);
            var source = game.Pirate;
            var ally = game.Ships.First(s => s != source && s.IsPirate && s.Definition.Type == ShipType.Sloop);
            var enemy = game.Ships.First(s => !s.IsPirate && s.Definition.Type == ShipType.Sloop);
            game.Crew.ReadDeviceInput = false;
            using var fixture = new AcceptanceCompanyFixture(game.Ships.ToArray());
            var gunner = source.Company.Mates.First(m => m.Duty == CrewDuty.Gunner);
            var victim = ally.Company.Mates.First();
            int index = PrepareCannon(source, ally);
            Vector3 heading = NavalShip.ShotDirection(source.Rig.Guns[index], 0f, 0f);
            var shot = Launch(source, index, gunner);
            AimAtSloopHull(shot, ally, heading);
            Vector3 impact = shot.transform.position + heading * .2f;
            var witness = enemy.Company.Mates.First();
            Vector3 witnessBerth = witness.transform.localPosition;
            witness.transform.position = impact + heading * 1.15f + Vector3.up * .85f;
            Physics.SyncTransforms();
            var hurtbox = witness.GetComponentsInChildren<Collider>().First(c => c.isTrigger);
            Require(Vector3.Distance(hurtbox.ClosestPoint(impact), impact) < RoundShot.InnerRadius,
                "enemy witness stands immediately behind the friendly hull inside its lethal splash radius");
            SeedVoice(true);
            yield return WaitFor(() => !shot, "protected friendly sloop intercepted a real cannonball");
            Require(ally.Flooding.ActiveLeaks == 0 && source.HitsLanded == 0 && witness.Health == 100 &&
                !AnyVoice("hit") && !AnyVoice("miss"), "protected hull blocked splash to the enemy behind it without breach, credit or outcome call");

            var cluster = new Vector3(12, 10, 8);
            victim.transform.position = cluster;
            witness.transform.position = cluster + heading * 1.2f;
            Physics.SyncTransforms();
            shot = Launch(source, index, gunner);
            shot.transform.position = cluster + Vector3.up * .90f - heading * .87f;
            yield return WaitFor(() => !shot, "protected friendly sailor intercepted the projectile");
            victim.TakeWeaponDamage(25, gunner, CrewKillWeapon.Pistol);
            victim.TakeWeaponDamage(25, gunner, CrewKillWeapon.Cutlass);
            Require(victim.Health == 100 && witness.Health == 100,
                "friendly sailor intercepted cannon splash to enemy behind and resisted pistol and cutlass damage");
            witness.transform.localPosition = witnessBerth;

            index = PrepareCannon(enemy, ally);
            heading = NavalShip.ShotDirection(enemy.Rig.Guns[index], 0f, 0f);
            shot = Launch(enemy, index, gunner);
            AimAtSloopHull(shot, ally, heading);
            yield return WaitFor(() => !shot, "boarder's gunner allegiance resolved on captured enemy cannon");
            Require(ally.Flooding.ActiveLeaks == 0 && enemy.HitsLanded == 0, "boarder's own allies stay protected");

            NavalSettings.FriendlyFire = true;
            shot = Launch(enemy, index, gunner);
            AimAtSloopHull(shot, ally, heading);
            yield return WaitFor(() => !shot, "enabled friendly fire reached the same friendly hull");
            victim.TakeWeaponDamage(25, gunner, CrewKillWeapon.Cutlass);
            Require(ally.Flooding.ActiveLeaks == 1 && enemy.HitsLanded == 1 && victim.Health == 75,
                "enabling friendly fire restored hull breach, hit credit and sailor damage");
            game.ReturnToMenu();
        }
    }
}
