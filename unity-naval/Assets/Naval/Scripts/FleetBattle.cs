using UnityEngine;

namespace Galleon
{
    // Flooding and crew deaths can occur in LateUpdate. Resolve both scores after those events.
    [DefaultExecutionOrder(9000)]
    internal sealed class FleetBattle : MonoBehaviour
    {
        internal static readonly (ShipType Type, string Name, float Offset)[] Berths =
        {
            (ShipType.Brigantine, "中型双桅船", 0f),
            (ShipType.Sloop, "小型单桅船一号", -110f),
            (ShipType.Sloop, "小型单桅船二号", 110f)
        };
        internal const float BaseDistance = 1000f;
        internal static Vector3 BaseCentre(bool pirate) => Vector3.forward * (pirate ? -.5f : .5f) * BaseDistance;
        const int StartingTickets = 150;
        internal int FriendlyTickets { get; private set; } = StartingTickets;
        internal int EnemyTickets { get; private set; } = StartingTickets;
        NavalGame game;
        VoyageHud hud;

        internal void Initialize(NavalGame owner, VoyageHud display)
        {
            game = owner;
            hud = display;
            foreach (var ship in game.Ships) ship.FleetSunk += OnShipSunk;
        }

        internal void Stop()
        {
            enabled = false;
            foreach (var ship in game.Ships)
                if (ship) ship.FleetSunk -= OnShipSunk;
        }

        internal void RecordDeath(CrewDamageTarget member)
        {
            if (game.IsGameOver) return;
            if (member.AllegianceShip.IsPirate) FriendlyTickets = Mathf.Max(0, FriendlyTickets - 1);
            else EnemyTickets = Mathf.Max(0, EnemyTickets - 1);
        }

        void OnShipSunk(NavalShip ship)
        {
            if (game.IsGameOver) return;
            game.Crew.HandleFleetSinking(ship);
            foreach (var mate in ship.Company.Mates) mate.HandleFleetSinking();
            if (ship.Flooding.SunkByBoarding)
                ship.Company.LimitDefeatedCrewRespawns(ship.FleetRespawnAt);
            hud.ShowShipSunk(ship);
        }

        void Update()
        {
            if (game.IsGameOver || Time.deltaTime <= 0f) return;
            foreach (var ship in game.Ships)
                if (ship.Flooding.IsSunk && ship.RespawnSecondsRemaining <= 0f)
                    ship.RespawnAtBerth();
        }

        void LateUpdate()
        {
            if (!game.IsGameOver && (FriendlyTickets == 0 || EnemyTickets == 0))
                game.FinishVoyage(EnemyTickets == 0 && FriendlyTickets > 0);
        }
    }
}
