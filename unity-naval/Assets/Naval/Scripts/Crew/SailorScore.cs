using System;
using System.Globalization;

namespace Galleon
{
    internal sealed class SailorScore
    {
        static readonly StringComparer NameOrder = StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"), false);
        readonly NavalGame match;
        double pumpSeconds;

        internal CrewDamageTarget Member { get; }
        internal NavalShip Ship { get; }
        internal string Name { get; }
        internal string ShipName { get; }
        internal int Kills { get; private set; }
        internal int Deaths { get; private set; }
        internal int Points { get; private set; }

        internal SailorScore(NavalGame match, CrewDamageTarget member)
        {
            this.match = match;
            Member = member;
            Ship = member.AllegianceShip;
            Name = match.CrewDisplayName(member);
            ShipName = Ship.IsFleetShip ? Ship.FleetNumber + "号·" + Ship.Definition.DisplayName : Ship.name;
        }

        bool CanScore => match && !match.IsGameOver && !match.IsPaused && Member && Member.Score == this;

        internal void AddPoints(int delta)
        {
            if (CanScore) Points += delta;
        }

        internal void AddPumpingTime(double effectiveSeconds)
        {
            if (!CanScore || effectiveSeconds <= 0d) return;
            pumpSeconds += effectiveSeconds;
            // Fixed timesteps can sum to just short of a full second.
            int seconds = (int)Math.Floor(pumpSeconds + .000001d);
            pumpSeconds = Math.Max(0d, pumpSeconds - seconds);
            Points += 10 * seconds;
        }

        internal void RecordKill(bool friendlyFire, bool suppressPoints = false)
        {
            if (!CanScore) return;
            if (!friendlyFire) Kills++;
            if (!suppressPoints) Points += friendlyFire ? -100 : 100;
        }

        internal void RecordDeath()
        {
            if (CanScore) Deaths++;
        }

        internal static int Compare(SailorScore a, SailorScore b)
        {
            int side = b.Ship.IsPirate.CompareTo(a.Ship.IsPirate);
            if (side != 0) return side;
            int ship = a.Ship.FleetNumber.CompareTo(b.Ship.FleetNumber);
            return ship != 0 ? ship : NameOrder.Compare(a.Name, b.Name);
        }
    }
}
