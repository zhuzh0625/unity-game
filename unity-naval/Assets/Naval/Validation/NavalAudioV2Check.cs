using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace Galleon
{
    public sealed partial class NavalAudioCheck
    {
        const string MenuMusic = "01-menu", VictoryMusic = "02-victory", DefeatMusic = "03-defeat";
        const string HookImpact = "01-hook-impact", EnemySinking = "02-enemy-ship-sunk";
        const string FriendlySinking = "03-friendly-ship-sunk";

        bool MenuMusicOnly()
        {
            var menu = Playing(MenuMusic);
            return game.IsInMenu && menu && menu.loop && menu.spatialBlend == 0f &&
                Sources().Count(source => source.isPlaying) == 1;
        }

        bool OutcomeMusicPlaying() => MusicHasStarted(VictoryMusic) || MusicHasStarted(DefeatMusic);

        bool MusicHasStarted(string clipName)
        {
            var music = Playing(clipName);
            // A delayed source may be scheduled before its first sample is played.
            return music && music.timeSamples > 0;
        }

        int PlayingCount(string clipName) => Sources().Count(source => source.isPlaying &&
            source.clip && source.clip.name == clipName);

        bool HasOutput(AudioSource source)
        {
            if (!source) return false;
            source.GetOutputData(outputSamples, 0);
            return outputSamples.Any(sample => Mathf.Abs(sample) > .00001f);
        }

        void CheckV2Gain(AudioSource source, string label)
        {
            Require(source && source.isPlaying && source.volume > 0f &&
                NavalSettings.EffectsPercent == 40 && NavalSettings.VoicesPercent == 70,
                $"{label} starts audibly with the saved mix");
            float volume = source.volume;
            NavalSettings.EffectsPercent = 80;
            Require(Mathf.Approximately(source.volume, volume * 2f), $"{label} scales with Effects");
            NavalSettings.EffectsPercent = 0;
            Require(source.volume == 0f, $"{label} mutes with Effects");
            NavalSettings.EffectsPercent = 40;
            NavalSettings.VoicesPercent = 0;
            Require(Mathf.Approximately(source.volume, volume), $"{label} is independent of Voices");
            NavalSettings.VoicesPercent = 70;
        }

        IEnumerator CheckV2FleetAudio()
        {
            game.StartFleetBattle(1, false);
            game.Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                var player = game.Pirate;
                var ally = game.Ships[2];
                var enemy = game.Ships[4];
                var otherEnemy = game.Ships[5];
                yield return CheckHookAudio(player, enemy, ally, otherEnemy);
                yield return CheckSinkingAudio(enemy, EnemySinking, FriendlySinking, "enemy ship");
                enemy.RespawnAtBerth();
                Require(!enemy.Flooding.IsSunk && !Playing(EnemySinking), "the enemy returned to its berth without a sinking cue");
                enemy.Flooding.SinkFromBoarding();
                Require(enemy.Flooding.IsSunk && PlayingCount(EnemySinking) == 1,
                    "the same enemy ship played a new cue when it sank after respawning");
                yield return WaitFor(() => !Playing(EnemySinking), "the second enemy sinking cue finished", 3f);
                yield return CheckSinkingAudio(ally, FriendlySinking, EnemySinking, "another allied ship");
                yield return CheckSinkingAudio(player, FriendlySinking, EnemySinking, "the player's own ship");

                // Drive the fleet's normal late-update resolution from a same-frame last ticket on both teams.
                var battle = ActiveFleet();
                ExhaustFleetTickets(battle, player);
                ExhaustFleetTickets(battle, enemy);
                yield return WaitFor(() => game.IsDraw && game.IsGameOver && !game.WonVoyage,
                    "both zero ticket totals resolved as a 3v3 draw");
                yield return CheckOutcomeSilence(3f, "3v3 draw stayed silent through the result music window");
            }
            game.ReturnToMenu();
            yield return WaitFor(MenuMusicOnly, "leaving the 3v3 draw restored only menu music");
            yield return CheckV2FleetResult(true);
            yield return CheckV2FleetResult(false);
        }

        FleetBattle ActiveFleet() => game.GetComponents<FleetBattle>().Single(battle => battle.enabled);

        void ExhaustFleetTickets(FleetBattle battle, NavalShip vessel)
        {
            var casualty = vessel.Company.Mates[0];
            int tickets = vessel.IsPirate ? game.FriendlyTickets : game.EnemyTickets;
            for (int i = 0; i < tickets; i++) battle.RecordDeath(casualty);
        }

        IEnumerator CheckV2FleetResult(bool won)
        {
            game.StartFleetBattle(1, false);
            game.Crew.ReadDeviceInput = false;
            string expected = won ? VictoryMusic : DefeatMusic;
            using (new AcceptanceCompanyFixture(game.Ships.ToArray()))
            {
                ExhaustFleetTickets(ActiveFleet(), won ? game.Navy : game.Pirate);
                Require(!game.IsGameOver && (won ? game.EnemyTickets : game.FriendlyTickets) == 0 &&
                    (won ? game.FriendlyTickets : game.EnemyTickets) > 0,
                    $"3v3 {expected} fixture depleted only the losing team's tickets before late update");
                yield return WaitFor(() => game.IsGameOver, $"3v3 {expected} resolved through fleet late update");
                Require(game.WonVoyage == won && !game.IsDraw && Time.timeScale == 0f &&
                    game.Ships.All(vessel => !vessel.Flooding.IsSunk),
                    $"3v3 {expected} resolved by tickets with all six ships afloat");
                // The window is shorter than either sinking cue, so an unconditional cue delay fails.
                yield return WaitFor(() => MusicHasStarted(expected), $"3v3 {expected} began without a sinking cue delay", .75f);
                Require(Sources().Count(source => source.isPlaying) == 1 && PlayingCount(expected) == 1,
                    $"3v3 {expected} was the sole playing track");
            }
            game.ReturnToMenu();
            yield return WaitFor(MenuMusicOnly, $"leaving 3v3 {expected} restored only menu music");
        }

        IEnumerator CheckHookAudio(NavalShip player, NavalShip enemy, NavalShip ally, NavalShip otherEnemy)
        {
            var openSea = new Vector3(920f, 0f, -280f);
            player.PlaceAtSea(openSea, 0f);
            Physics.SyncTransforms();
            int starboard = Array.FindIndex(player.Rig.SwivelGuns,
                gun => Vector3.Dot(gun.RestForward, player.transform.right) > .7f);
            Require(starboard >= 0, "the fleet sloop has a starboard swivel for the hook audio check");

            float previousCapture = Time.captureDeltaTime;
            try
            {
                // Advance only the initial reload so the real empty-sea shot does not add ten wall-clock seconds.
                Time.captureDeltaTime = .25f;
                yield return WaitFor(() => player.GrappleReady, "the production hook finished loading", 8f);
            }
            finally { Time.captureDeltaTime = previousCapture; }

            Require(player.TryFireGrapple(starboard, player.Rig.SwivelGuns[starboard].RestForward, game.Crew) &&
                player.GrappleInFlight && !Playing(HookImpact), "an actual open-sea launch starts without a hook impact");
            bool playedOnMiss = false;
            float timeout = Time.realtimeSinceStartup + 4f;
            while (player.GrappleInFlight && Time.realtimeSinceStartup < timeout)
            {
                yield return null;
                if (Playing(HookImpact)) playedOnMiss = true;
            }
            Require(!player.GrappleInFlight && !player.IsBoarding && !playedOnMiss,
                "the empty-sea hook resolved as a miss without an impact clip");

            enemy.PlaceAtSea(openSea + Vector3.right * 15f, 0f);
            Physics.SyncTransforms();
            var mark = enemy.Rig.LeakOutside[1];
            Require(!player.TryAttachGrapple(enemy, starboard, mark.position + Vector3.right * 60f, mark.forward) &&
                !Playing(HookImpact), "a rejected out-of-range contact did not play the impact");

            Require(player.TryAttachGrapple(enemy, starboard, mark.position, mark.forward) &&
                player.BoardingOpponent == enemy, "the player's hook attached to the real enemy vessel");
            var hook = Playing(HookImpact);
            Require(hook && PlayingCount(HookImpact) == 1 && hook.spatialBlend > .9f && !hook.loop &&
                Vector3.Distance(hook.transform.position, mark.position) < .1f,
                "successful attachment played one positional hook impact at the contact");
            CheckV2Gain(hook, "hook impact");
            yield return WaitFor(() => hook.timeSamples > 1024, "hook impact advanced before attempted duplicate");
            int sampleBefore = hook.timeSamples;
            Require(!player.TryAttachGrapple(enemy, starboard, mark.position, mark.forward) &&
                PlayingCount(HookImpact) == 1 && Playing(HookImpact) == hook && hook.timeSamples >= sampleBefore,
                "an already attached hook did not double or restart its impact");

            game.SetPaused(true);
            yield return new WaitForSecondsRealtime(.05f);
            int pausedSample = hook.timeSamples;
            yield return new WaitForSecondsRealtime(.15f);
            Require(!hook.isPlaying && pausedSample > 0 && Mathf.Abs(hook.timeSamples - pausedSample) <= 512,
                "pause halted the positional impact at its playhead");
            game.SetPaused(false);
            yield return WaitFor(() => Playing(HookImpact) == hook && hook.timeSamples > pausedSample,
                "resume continued the same positional impact");
            yield return WaitFor(() => !Playing(HookImpact), "the first impact finished", 3f);
            Require(player.TryDetachGrapple(), "detached the first real hook before testing the reverse direction");

            mark = player.Rig.LeakOutside[1];
            Require(enemy.TryAttachGrapple(player, 0, mark.position, mark.forward) &&
                player.BoardingOpponent == enemy && PlayingCount(HookImpact) == 1,
                "an enemy hook caught the player's ship and played its impact once");
            Require(player.TryDetachGrapple(), "detached the incoming hook before testing other ships");
            yield return WaitFor(() => !Playing(HookImpact), "the incoming impact finished", 3f);

            ally.PlaceAtSea(openSea + Vector3.forward * 100f, 0f);
            otherEnemy.PlaceAtSea(openSea + Vector3.forward * 100f + Vector3.right * 15f, 0f);
            Physics.SyncTransforms();
            mark = otherEnemy.Rig.LeakOutside[1];
            Require(ally.TryAttachGrapple(otherEnemy, 0, mark.position, mark.forward) && !Playing(HookImpact),
                "an actual hook between two other ships did not reach the player");
            Require(ally.TryDetachGrapple(), "detached the other ships before checking sinking");
        }

        IEnumerator CheckSinkingAudio(NavalShip ship, string expected, string opposite, string label)
        {
            ship.Flooding.SinkFromBoarding();
            var cue = Playing(expected);
            Require(ship.Flooding.IsSunk && !game.IsGameOver && cue && PlayingCount(expected) == 1 &&
                !cue.loop && cue.spatialBlend == 0f && !Playing(opposite),
                $"{label} sank and played one fleet-wide sinking cue for its allegiance");
            CheckV2Gain(cue, $"{label} sinking");
            yield return WaitFor(() => cue.timeSamples > 1024, $"{label} sinking cue advanced");
            int sampleBefore = cue.timeSamples;
            ship.Flooding.SinkFromBoarding();
            Require(PlayingCount(expected) == 1 && Playing(expected) == cue && cue.timeSamples >= sampleBefore,
                $"the already-sunk {label} did not double or restart its cue");
            yield return WaitFor(() => !Playing(expected), $"{label} sinking cue finished", cue.clip.length + 1f);
        }

        IEnumerator CheckV2Result(bool won)
        {
            game.SelectShip(ShipType.Sloop);
            game.StartVoyage();
            game.Crew.ReadDeviceInput = false;
            using (new AcceptanceCompanyFixture(game.Pirate, game.Navy))
            {
                (won ? game.Navy : game.Pirate).Flooding.SinkFromBoarding();
                string sinking = won ? EnemySinking : FriendlySinking;
                string expected = won ? VictoryMusic : DefeatMusic;
                var cue = Playing(sinking);
                Require(game.IsGameOver && game.WonVoyage == won && Time.timeScale == 0f &&
                    cue && !OutcomeMusicPlaying() && !Playing(MenuMusic) && !Playing(Sea),
                    $"{expected} result kept its real sinking cue and stopped the rest of voyage audio");

                yield return WaitFor(() => MusicHasStarted(expected), $"{expected} began after the sinking cue", cue.clip.length + 2f);
                var music = Playing(expected);
                Require(music.spatialBlend == 0f && !music.loop && !Playing(sinking) &&
                    !Playing(won ? DefeatMusic : VictoryMusic) &&
                    Sources().Count(source => source.isPlaying) == 1,
                    $"{expected} played alone as a non-looping 2D result track");
                CheckV2Gain(music, expected);
                yield return WaitFor(() => music.timeSamples > 1024 && HasOutput(music),
                    $"{expected} advanced and produced audio despite frozen gameplay");
                int sampleBefore = music.timeSamples;
                game.FinishVoyage(won);
                Require(PlayingCount(expected) == 1 && Playing(expected) == music && music.timeSamples >= sampleBefore,
                    $"{expected} did not double or restart on a duplicate finish request");
            }
            game.ReturnToMenu();
            yield return WaitFor(MenuMusicOnly, "leaving results stopped result audio and restored only menu music");
        }

        IEnumerator CheckAbandonedResultAudio()
        {
            game.StartVoyage();
            game.Crew.ReadDeviceInput = false;
            game.Navy.Flooding.SinkFromBoarding();
            var cue = Playing(EnemySinking);
            Require(game.IsGameOver && cue && !OutcomeMusicPlaying(), "quick exit began with result music pending");
            float canceledWindow = cue.clip.length + .5f;
            game.ReturnToMenu();
            yield return WaitFor(MenuMusicOnly, "leaving during a sinking cue stopped it and restored only menu music");
            game.StartVoyage();
            game.Crew.ReadDeviceInput = false;
            yield return CheckOutcomeSilence(canceledWindow, "the abandoned result did not leak into a new voyage");
            Require(Playing(Sea) && !Playing(MenuMusic) && !Playing(EnemySinking),
                "the fresh voyage retained its audio without the prior encounter's music or cue");
            game.SetPaused(true);
            var oldSea = Sources().Single(source => source.clip && source.clip.name == Sea);
            Require(!oldSea.isPlaying && game.IsPaused, "the new voyage was paused before returning");
            game.ReturnToMenu();
            yield return WaitFor(MenuMusicOnly, "returning directly from pause left only menu music");
        }

        IEnumerator CheckOutcomeSilence(float seconds, string description)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!OutcomeMusicPlaying() && Time.realtimeSinceStartup < deadline) yield return null;
            Require(!OutcomeMusicPlaying(), description);
        }
    }
}
