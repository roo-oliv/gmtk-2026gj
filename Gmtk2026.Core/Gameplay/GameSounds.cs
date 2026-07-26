namespace Gmtk2026.Gameplay;

/// <summary>
/// Every sound the game plays, with the volume it plays at — the ONE authoring surface for audio, in the
/// spirit of <c>GameplayLayers</c> and <c>Palette</c>. <c>SoundEffectsSystem</c> is the only reader.
///
/// <para><b>Provenance: these are SYNTHESISED, by <c>tools/build-sfx.py</c>.</b> The brief was free sounds
/// with a known origin for the credits, and generating them settles that permanently — the origin is that
/// script, no attribution is required, no third-party licence can change under us, and every sound is a
/// number away from being retuned. Credit line, if one is wanted at all: "Sound effects generated
/// procedurally for this game (tools/build-sfx.py)."</para>
///
/// <para><b>Volumes live here, not at the call sites.</b> Balance is a whole-game judgement — the landing
/// sound plays on every jump and the death sound a few times a minute, so they cannot be mixed
/// independently by whichever system happens to publish them.</para>
/// </summary>
public static class GameSounds
{
    public const string Coin = "Sounds/coin";
    public const string Chest = "Sounds/chest";
    public const string Swing = "Sounds/swing";
    public const string Hit = "Sounds/hit";
    public const string Hurt = "Sounds/hurt";
    public const string Land = "Sounds/land";
    public const string EnemyDeath = "Sounds/enemy-death";

    // Mixed against how OFTEN each fires, not against how important it feels in isolation: the swing and
    // the landing happen constantly and sit low, the chest is rare and gets to be heard.
    public const float CoinVolume = 0.55f;
    public const float ChestVolume = 0.85f;
    public const float SwingVolume = 0.30f;
    public const float HitVolume = 0.60f;
    public const float HurtVolume = 0.75f;
    public const float LandVolume = 0.22f;
    public const float EnemyDeathVolume = 0.50f;
}
