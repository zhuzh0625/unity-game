namespace Galleon
{
    // Existing acceptance scenes that exercise impacts or flooding start with a prepared round.
    internal static class CannonFixture
    {
        internal static void Load(this NavalShip ship, int index, CrewDamageTarget worker = null)
        {
            ship.TryLoad(index, CannonAmmo.Powder, worker);
            ship.TryLoad(index, CannonAmmo.Round, worker);
        }
    }
}
