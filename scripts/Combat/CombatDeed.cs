namespace Tracefinder.Combat
{
    public enum DeedKind { Strike, Shot, Spell }

    // Co jednostka właśnie robi; służy tylko do pokazania ruchu na mapie. DamageType i nazwa broni bywają puste.
    public sealed record CombatDeed(Combatant Unit, Combatant Target, GridPos At, DeedKind Kind, string DamageType, bool Hostile, string Weapon = null);
}
