using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

namespace Galleon
{
    public sealed class NavalGame : MonoBehaviour
    {
        public NavalShip Pirate { get; private set; }
        public NavalShip Navy { get; private set; }
        public CrewPlayer Crew { get; private set; }
        readonly List<NavalShip> ships = new(6);
        public IReadOnlyList<NavalShip> Ships => ships;
        FleetBattle fleet;
        public bool IsFleetBattle => fleet;
        public bool IsPlayerHelmsman { get; private set; }
        public int FriendlyTickets => fleet ? fleet.FriendlyTickets : 0;
        public int EnemyTickets => fleet ? fleet.EnemyTickets : 0;
        public bool IsDraw => IsFleetBattle && IsGameOver && FriendlyTickets == 0 && EnemyTickets == 0;
        readonly List<CombatDummy> testDummies = new();
        public IReadOnlyList<CombatDummy> TestDummies => testDummies;
        public bool IsCombatTest { get; private set; }
        public Camera MainCamera { get; private set; }
        public bool IsGameOver { get; private set; }
        public bool IsPaused { get; private set; }
        public bool WonVoyage { get; private set; }
        public bool IsInMenu => Menu && Menu.gameObject.activeSelf;
        public FleetMenu Menu { get; private set; }
        public ShipType SelectedType { get; private set; } = ShipType.Sloop;
        NavalWorld world;
        NavalAudio sound;
        VoyageHud hud;
        readonly Dictionary<CrewDamageTarget, bool> friendlyCrew = new();
        readonly List<SailorScore> scoreboard = new(48);
        internal IReadOnlyList<SailorScore> Scoreboard => scoreboard;
        bool verify;

        void Start()
        {
            Application.targetFrameRate = 60;
            Application.runInBackground = true;
            MainCamera = Camera.main;
            if (!MainCamera.TryGetComponent<AudioListener>(out _)) MainCamera.gameObject.AddComponent<AudioListener>();
            sound = gameObject.AddComponent<NavalAudio>();
            world = gameObject.AddComponent<NavalWorld>();
            world.Initialize(MainCamera, RenderSettings.sun);
            world.Ships = ships;
            if (!EventSystem.current)
            {
                var events = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.transform.SetParent(transform, false);
                events.GetComponent<InputSystemUIInputModule>().deselectOnBackgroundClick = false;
            }

            var menuObject = new GameObject("FleetMenu", typeof(RectTransform));
            menuObject.transform.SetParent(transform, false);
            Menu = menuObject.AddComponent<FleetMenu>();
            Menu.Initialize(this);
            hud = gameObject.AddComponent<VoyageHud>();
            hud.Initialize(this);
            string[] args = Environment.GetCommandLineArgs();
            int option = Array.IndexOf(args, "-naval-check");
            int waterCheck = Array.IndexOf(args, "-naval-water-check");
            int fleetCheck = Array.IndexOf(args, "-fleet-check");
            int battleCheck = Array.IndexOf(args, "-fleet-battle-check");
            int engagementCheck = Array.IndexOf(args, "-fleet-engagement-check");
            int rulesCheck = Array.IndexOf(args, "-fleet-rules-check");
            int scoreboardCheck = Array.IndexOf(args, "-scoreboard-ui-check");
            int sailorCheck = Array.IndexOf(args, "-sailor-check");
            int boardingCheck = Array.IndexOf(args, "-boarding-check");
            int grappleCheck = Array.IndexOf(args, "-grapple-check");
            int ammoCheck = Array.IndexOf(args, "-ammo-check");
            int lifeCheck = Array.IndexOf(args, "-life-check");
            int combatCheck = Array.IndexOf(args, "-combat-check");
            int medicineCheck = Array.IndexOf(args, "-medicine-check");
            int cannonImpactCheck = Array.IndexOf(args, "-cannon-impact-check");
            int floodedFireCheck = Array.IndexOf(args, "-flooded-fire-check");
            int killFeedCheck = Array.IndexOf(args, "-kill-feed-check");
            int helmSailCheck = Array.IndexOf(args, "-helm-sail-check");
            int companyCheck = Array.IndexOf(args, "-company-check");
            int contactCheck = Array.IndexOf(args, "-hull-contact-check");
            int audioCheck = Array.IndexOf(args, "-audio-check");
            int liningCheck = Array.IndexOf(args, "-lining-check");
            if (option >= 0 && option + 1 < args.Length)
            {
                verify = true;
                SelectedType = ShipType.Brigantine;
                StartVoyage();
                gameObject.AddComponent<VoyageCheck>().Begin(this, args[option + 1]);
            }
            else if (waterCheck >= 0 && waterCheck + 1 < args.Length)
            {
                verify = true;
                SelectedType = ShipType.Brigantine;
                StartVoyage();
                gameObject.AddComponent<HoldWaterViewCheck>().Begin(this, args[waterCheck + 1]);
            }
            else if (liningCheck >= 0 && liningCheck + 1 < args.Length)
            {
                verify = true;
                SelectedType = ShipType.Brigantine;
                StartVoyage();
                gameObject.AddComponent<HullLiningCheck>().Begin(this, args[liningCheck + 1]);
            }
            else
            {
                ReturnToMenu();
                if (fleetCheck >= 0 && fleetCheck + 1 < args.Length)
                    gameObject.AddComponent<FleetCheck>().Begin(this, args[fleetCheck + 1]);
                else if (battleCheck >= 0 && battleCheck + 1 < args.Length)
                    FleetCheck.BeginFleetBattle(this, args[battleCheck + 1]);
                else if (engagementCheck >= 0 && engagementCheck + 1 < args.Length)
                    FleetCheck.BeginFleetEngagement(this, args[engagementCheck + 1]);
                else if (rulesCheck >= 0 && rulesCheck + 1 < args.Length)
                    FleetCheck.BeginFleetRules(this, args[rulesCheck + 1]);
                else if (scoreboardCheck >= 0 && scoreboardCheck + 1 < args.Length)
                    FleetCheck.BeginScoreboardUi(this, args[scoreboardCheck + 1]);
                else if (sailorCheck >= 0 && sailorCheck + 1 < args.Length)
                    gameObject.AddComponent<FleetCheck>().Begin(this, args[sailorCheck + 1], sailorOnly: true);
                else if (boardingCheck >= 0 && boardingCheck + 1 < args.Length)
                    FleetCheck.BeginBoarding(this, args[boardingCheck + 1]);
                else if (grappleCheck >= 0 && grappleCheck + 1 < args.Length)
                    FleetCheck.BeginGrapple(this, args[grappleCheck + 1]);
                else if (ammoCheck >= 0 && ammoCheck + 1 < args.Length)
                    FleetCheck.BeginAmmunition(this, args[ammoCheck + 1]);
                else if (lifeCheck >= 0 && lifeCheck + 1 < args.Length)
                    FleetCheck.BeginLife(this, args[lifeCheck + 1]);
                else if (combatCheck >= 0 && combatCheck + 1 < args.Length)
                    FleetCheck.BeginCombat(this, args[combatCheck + 1]);
                else if (medicineCheck >= 0 && medicineCheck + 1 < args.Length)
                    FleetCheck.BeginMedicine(this, args[medicineCheck + 1]);
                else if (cannonImpactCheck >= 0 && cannonImpactCheck + 1 < args.Length)
                    FleetCheck.BeginCannonImpact(this, args[cannonImpactCheck + 1]);
                else if (floodedFireCheck >= 0 && floodedFireCheck + 1 < args.Length)
                    FleetCheck.BeginFloodedFire(this, args[floodedFireCheck + 1]);
                else if (killFeedCheck >= 0 && killFeedCheck + 1 < args.Length)
                    FleetCheck.BeginKillFeed(this, args[killFeedCheck + 1]);
                else if (helmSailCheck >= 0 && helmSailCheck + 1 < args.Length)
                    FleetCheck.BeginHelmSail(this, args[helmSailCheck + 1]);
                else if (companyCheck >= 0 && companyCheck + 1 < args.Length)
                    FleetCheck.BeginCompany(this, args[companyCheck + 1]);
                else if (contactCheck >= 0 && contactCheck + 1 < args.Length)
                    FleetCheck.BeginHullContact(this, args[contactCheck + 1]);
                else if (audioCheck >= 0 && audioCheck + 1 < args.Length)
                    gameObject.AddComponent<NavalAudioCheck>().Begin(this, args[audioCheck + 1]);
            }
        }

        internal void SelectShip(ShipType type)
        {
            SelectedType = type;
            Menu.ShowShip(type);
        }

        public void StartVoyage() => StartSession(false);
        public void StartCombatTest() => StartSession(true);

        public void StartFleetBattle(int slot, bool helm)
        {
            var berths = FleetBattle.Berths;
            if ((uint)slot >= berths.Length || !IsInMenu) return;
            ClearVoyage();
            Menu.Hide();
            world.SetFleetSea(true);
            IsPlayerHelmsman = helm;
            fleet = gameObject.AddComponent<FleetBattle>();
            for (int side = 0; side < 2; side++)
            for (int i = 0; i < berths.Length; i++)
            {
                var berth = berths[i];
                bool friendly = side == 0;
                var position = FleetBattle.BaseCentre(friendly) + Vector3.right * (friendly ? berth.Offset : -berth.Offset);
                var ship = CreateShip(berth.Name, friendly, position,
                    friendly ? 0f : 180f, berth.Type);
                ship.FleetShips = ships;
                ship.FleetNumber = i + 1;
            }
            world.Pirate = Pirate = ships[slot];
            world.Navy = Navy = ships[berths.Length];
            Crew = new GameObject(helm ? "玩家船长" : "玩家船员").AddComponent<CrewPlayer>();
            Crew.Initialize(Pirate, MainCamera, world);
            fleet.Initialize(this, hud);
            foreach (var ship in ships)
            {
                var company = ship.gameObject.AddComponent<ShipCompany>();
                var player = ship == Pirate ? Crew : null;
                company.Initialize(ship, ship.IsPirate ? Navy : Pirate, helm ? player : null, helm ? null : player);
                foreach (var mate in company.Mates) WatchCrew(mate, ship.IsPirate);
            }
            WatchCrew(Crew, true);
            scoreboard.Sort(SailorScore.Compare);
            if (helm) Crew.TryStartAtHelm();
            hud.BeginVoyage();
            sound.BeginVoyage(Pirate, ships);
        }

        void StartSession(bool combatTest)
        {
            ClearVoyage();
            Menu.Hide();
            IsCombatTest = combatTest;
            ShipType type = combatTest ? ShipType.Brigantine : SelectedType;
            Pirate = CreateShip("海盗船", true, new Vector3(0, 0, 15), 0, type);
            if (combatTest)
            {
                float deck = Pirate.Definition.Data.mainDeck;
                Pirate.Rig.Spawn.localPosition = new Vector3(0f, deck, 8.85f);
                testDummies.Add(CombatDummy.Create(Pirate.transform, "左侧假人", new Vector3(-1.80f, deck, 12.10f)));
                testDummies.Add(CombatDummy.Create(Pirate.transform, "右侧假人", new Vector3(1.80f, deck, 12.10f)));
            }
            else
                Navy = CreateShip("海军战舰", false, new Vector3(40, 0, 16), 180, type);
            world.Pirate = Pirate;
            world.Navy = Navy;
            Crew = new GameObject("玩家船长").AddComponent<CrewPlayer>();
            Crew.Initialize(Pirate, MainCamera, world);
            if (Navy)
            {
                Pirate.SetContactPartner(Navy);
                Pirate.Company = Pirate.gameObject.AddComponent<ShipCompany>();
                Navy.Company = Navy.gameObject.AddComponent<ShipCompany>();
                Pirate.Company.Initialize(Pirate, Navy, Crew);
                Navy.Company.Initialize(Navy, Pirate, null);
                foreach (var mate in Pirate.Company.Mates) WatchCrew(mate, true);
                foreach (var mate in Navy.Company.Mates) WatchCrew(mate, false);
                Navy.Flooding.Sunk += WinVoyage;
            }
            WatchCrew(Crew, true);
            scoreboard.Sort(SailorScore.Compare);
            foreach (var dummy in testDummies) WatchCrew(dummy, false);
            hud.BeginVoyage();
            Pirate.Flooding.Sunk += EndVoyage;
            sound.BeginVoyage(Pirate, ships);
        }

        internal string CrewDisplayName(CrewDamageTarget member)
        {
            bool player = member == Crew;
            bool captain = player ? !IsFleetBattle || IsPlayerHelmsman : member is CrewMate mate && mate.Duty == CrewDuty.Captain;
            string name = player ? "玩家" : member.name;
            return captain ? name + "（船长）" : name;
        }

        void WatchCrew(CrewDamageTarget member, bool friendly)
        {
            friendlyCrew.Add(member, friendly);
            member.Killed += RecordKill;
            if (IsCombatTest || !member.AllegianceShip) return;
            var score = new SailorScore(this, member);
            member.Score = score;
            member.AllegianceShip.RegisterSailor(score);
            scoreboard.Add(score);
            member.Died += RecordDeath;
        }

        void RecordDeath(CrewDamageTarget member)
        {
            member.Score.RecordDeath();
            if (fleet) fleet.RecordDeath(member);
        }

        void RecordKill(CrewKill kill)
        {
            if (IsGameOver || !friendlyCrew.TryGetValue(kill.Attacker, out bool attackerFriendly) ||
                !friendlyCrew.TryGetValue(kill.Victim, out bool victimFriendly)) return;
            var attackerShip = kill.Attacker.AllegianceShip;
            if (kill.Attacker == kill.Victim)
            {
                if (attackerShip == Pirate) hud.ShowSuicide(kill.Victim);
                return;
            }
            bool teamKill = attackerFriendly == victimFriendly;
            if (kill.Victim.Score != null) kill.Attacker.Score?.RecordKill(teamKill, kill.SuppressPoints);
            if (IsFleetBattle && !teamKill && ((attackerFriendly && attackerShip != Pirate) ||
                (victimFriendly && kill.Victim.AllegianceShip != Pirate))) return;
            hud.ShowKill(kill, attackerFriendly, victimFriendly);
        }

        void StopWatchingCrew()
        {
            foreach (var member in friendlyCrew.Keys)
                if (member)
                {
                    member.Killed -= RecordKill;
                    member.Died -= RecordDeath;
                    member.Score = null;
                }
            friendlyCrew.Clear();
            scoreboard.Clear();
        }

        public void ReturnToMenu()
        {
            ClearVoyage();
            hud.Hide();
            Menu.Show(SelectedType);
            sound.ShowMenu();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void ClearVoyage()
        {
            sound.EndVoyage();
            Time.timeScale = 1;
            IsPaused = false;
            IsGameOver = false;
            WonVoyage = false;
            IsPlayerHelmsman = false;
            IsCombatTest = false;
            StopWatchingCrew();
            if (fleet)
            {
                fleet.Stop();
                Destroy(fleet);
                fleet = null;
                world.SetFleetSea(false);
            }
            testDummies.Clear();
            world.Pirate = world.Navy = null;
            foreach (var ship in ships) ship.RetireGrapple();
            if (Crew) Retire(Crew.gameObject);
            if (ships.Count > 0)
            {
                if (Pirate) Pirate.Flooding.Sunk -= EndVoyage;
                if (Navy) Navy.Flooding.Sunk -= WinVoyage;
                foreach (var shot in FindObjectsByType<RoundShot>(FindObjectsSortMode.None))
                    Retire(shot.gameObject);
                foreach (var ship in ships) Retire(ship.gameObject);
                ships.Clear();
            }
            Crew = null;
            Pirate = Navy = null;
        }

        static void Retire(GameObject item)
        {
            item.SetActive(false);
            Destroy(item);
        }

        public void StartDamageDrill()
        {
            if (!Pirate || IsGameOver || IsFleetBattle) return;
            Pirate.Flooding.StartDrill();
        }

        NavalShip CreateShip(string label, bool pirate, Vector3 centre, float heading, ShipType type)
        {
            var ship = new GameObject(label).AddComponent<NavalShip>();
            ship.transform.SetParent(transform, false);
            ship.Initialize(pirate, centre, heading, type);
            ships.Add(ship);
            return ship;
        }

        void EndVoyage() => FinishVoyage(false);
        void WinVoyage() => FinishVoyage(true);

        internal void FinishVoyage(bool won)
        {
            if (IsGameOver) return;
            IsGameOver = true;
            WonVoyage = won;
            sound.PlayOutcome(won, IsDraw);
            if (!IsFleetBattle) Crew.EndVoyage(won ? Navy : Pirate);
            IsPaused = false;
            hud.ShowOutcome(won);
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void SetPaused(bool paused)
        {
            if (!Crew || IsGameOver) return;
            IsPaused = paused;
            if (paused && IsFleetBattle) Crew.CancelSuicideHold();
            sound.SetPaused(paused);
            Time.timeScale = paused ? 0 : 1;
            Cursor.lockState = paused ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = paused;
            hud.SetPauseMenu(paused);
        }

        void Update()
        {
            if (!Crew || verify) return;
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (!IsFleetBattle && keyboard.f8Key.wasPressedThisFrame)
            {
                StartSession(IsCombatTest);
                return;
            }
            if (IsGameOver) return;
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                if (hud.IsManualOpen) hud.CloseManual();
                else SetPaused(!IsPaused);
            }
            if (IsPaused) return;
            if (!IsFleetBattle && keyboard.f6Key.wasPressedThisFrame) StartDamageDrill();
        }

        void OnDestroy()
        {
            if (Pirate && Pirate.Flooding) Pirate.Flooding.Sunk -= EndVoyage;
            if (Navy && Navy.Flooding) Navy.Flooding.Sunk -= WinVoyage;
            StopWatchingCrew();
            if (fleet) fleet.Stop();
            Time.timeScale = 1;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
