using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// Something a hit knocked loose: a coin, or the body an enemy leaves behind. It keeps the momentum of
/// the blow, arcs under gravity, lands on the first surface under it — and then <b>stops being physics
/// entirely</b>.
///
/// <para><b>No collider, ever.</b> Landing is a tile-grid lookup (<c>TerrainProbe.TryGroundBelow</c>),
/// not a body in the broadphase. Hundreds of coins and corpses tumbling through collision detection
/// would be real work for things that are decoration the moment they stop, and the swept solve has
/// nothing to offer a 6px coin that only ever needs to know where the floor is.</para>
///
/// <para>The transform position is the piece's BOTTOM-CENTRE (both sprite contracts put their origin
/// on the art's bottom edge), so <see cref="Landed"/> means "this position is the surface" and the
/// resting sprite sits on it exactly.</para>
/// </summary>
public sealed class DebrisComponent(Vector2 velocity)
{
    public Vector2 Velocity = velocity;

    /// <summary>Down: gravity and the ground probe are done, and nothing moves this again.</summary>
    public bool Landed;

    /// <summary>Seconds spent falling — the guard for a piece thrown down a pit with no floor under it
    /// (see <c>PlayerTuning.DebrisMaxAirSeconds</c>); it is removed rather than falling forever.</summary>
    public float Airtime;
}

/// <summary>A coin lying around: what it is worth, and where it stacked.
///
/// <para><see cref="StackKey"/> is the (8px column, surface) slot the coin came to rest in. Coins land
/// ON each other — the second coin in a slot rests a few pixels higher than the first — so the slot
/// counts its occupants, and a collected coin gives its place back.</para>
/// </summary>
public sealed class CoinComponent(int value)
{
    public int Value = value;
    public (int Column, int Surface) StackKey;
    public bool Stacked;
}

/// <summary>An enemy's remains: cosmetic from the moment they land. Kept as its own component (rather
/// than just a sprite) so a run reset can sweep the floor.</summary>
public sealed class CorpseComponent;
