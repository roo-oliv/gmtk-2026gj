namespace Gmtk2026.Gameplay;

/// <summary>
/// Every sound the game plays, with the volume it plays at — the ONE authoring surface for audio, in the
/// spirit of <c>GameplayLayers</c> and <c>Palette</c>. <c>SoundEffectsSystem</c> is the only reader.
///
/// <para><b>Provenance is recorded in <c>Content/ATTRIBUTION.md</c>, per file, and that is the file to
/// update when audio changes.</b> Three origins now: SYNTHESISED effects (<c>tools/build-sfx.py</c> —
/// origin is a script in this repo, nothing to attribute), LICENSED effects clipped from Epidemic Sound
/// stock (<c>tools/clip-sfx.py</c>), and LICENSED MUSIC (<c>tools/clip-music.py</c>, all four tracks by Jon
/// Björk). The distinction is not bookkeeping: a synthesised sound may be redistributed and a licensed
/// master may not, which is why the masters stay out of this public repo.</para>
///
/// <para><b>Volumes live here, not at the call sites.</b> Balance is a whole-game judgement — the landing
/// sound plays on every jump and the death sound a few times a minute, so they cannot be mixed
/// independently by whichever system happens to publish them.</para>
/// </summary>
public static class GameSounds
{
    public const string Coin = "Sounds/coin";
    public const string Chest = "Sounds/chest";

    /// <summary>Coins dropping into a purse — the sound of PAYING for a chest, layered under
    /// <see cref="Chest"/> at the same instant (both answer <c>ChestOpened</c>, which <c>ChestSystem</c>
    /// publishes the frame the wallet is debited). They stack rather than compete: the coins are bright
    /// metal and front-loaded (peak at 90-150ms, done by 230ms) while the chest's own clatter does not
    /// begin until ~140ms and runs to 600ms — so the pair reads as "coins land, then the lid" in that
    /// order, out of one message.</summary>
    public const string ChestPay = "Sounds/chest-pay";

    /// <summary>The lid coming off — a cold magic whoosh, started when the chest's sprite reaches
    /// <see cref="ChestSprites.OpenSoundFrame"/> (~170ms after the payment) rather than on the message, so
    /// the two beats of opening a chest are heard in the order they happen instead of on top of each
    /// other. Its swell takes another ~200ms to arrive, which lands it mid-lid-swing: right for something
    /// that opens rather than something that hits.</summary>
    public const string ChestOpen = "Sounds/chest-open";

    public const string Swing = "Sounds/swing";
    public const string Hit = "Sounds/hit";
    public const string Hurt = "Sounds/hurt";
    public const string Land = "Sounds/land";
    public const string EnemyDeath = "Sounds/enemy-death";

    // The FIRE trio, all one family so the heal reads as one continuous act: a fire is picked up, the
    // burn runs while the key is held, and each flame going out is punctuated.
    public const string FlameCollect = "Sounds/flame-collect";
    public const string FlameIgnite = "Sounds/flame-ignite";

    /// <summary>The burn that LOOPS while flames are actually being consumed. The only looping sound
    /// effect in the game, so it is the only one on an <c>AudioSourceComponent</c> rather than a
    /// fire-and-forget request — <c>SoundEffectsSystem</c> owns that entity and stops it the moment
    /// consuming stops, which includes the frame a heal is refused.</summary>
    public const string FlameBurn = "Sounds/flame-burn";

    /// <summary>The two-tone "denied" beep for a heal that cannot happen for want of flames. Answers
    /// <c>HealDenied</c>, which fires once per attempt rather than once per frame.</summary>
    public const string HealDenied = "Sounds/heal-denied";

    /// <summary>The shimmer for a heart actually bought back (<c>HeartRestored</c>). It layers over the
    /// fourth <c>FlameIgnite</c>, which is right: the ignite is the flame going out, this is the heart
    /// arriving.</summary>
    public const string HealSuccess = "Sounds/heal-success";

    /// <summary>
    /// Every SOUND EFFECT key, for warming the audio cache at load time
    /// (<c>ContentAudioPlayer.Preload</c>). A <c>SoundEffect</c> is decoded to PCM the first time it is
    /// requested, and <c>Play</c> is called mid-frame — so without this the FIRST coin, the FIRST swing
    /// and the FIRST chest each pay a disk read plus a decode inside a frame the player is watching. The
    /// hitch is real and it is a first-play-only hitch, which is exactly what makes it look like a bug in
    /// the game rather than in the loader.
    ///
    /// <para><b>The MUSIC keys are deliberately absent.</b> The tracks above are streamed <c>Song</c>s
    /// through <c>MediaPlayer</c> precisely so they never become resident PCM — force-loading them here
    /// would undo the whole reason they are Songs (82.6 MB of content against a 19 MB web build).</para>
    ///
    /// <para>It lives here because this is the ONE authoring surface for audio: a sound added above and
    /// forgotten below would silently reintroduce the stutter for exactly that sound.</para>
    /// </summary>
    public static readonly string[] SoundEffectKeys =
    [
        Coin, Chest, ChestPay, ChestOpen,
        Swing, Hit, Hurt, Land, EnemyDeath,
        FlameCollect, FlameIgnite, FlameBurn,
        HealDenied, HealSuccess,
    ];

    // ------------------------------------------------------------------------------------------- music
    //
    // These are Songs, not SoundEffects: compressed .ogg streamed through MediaPlayer
    // (Gameplay/IMusicPlayer.cs), because as PCM the four ambient beds ALONE would be 82.6 MB of content
    // against a 19 MB web build. They are NOT playable through PlaySoundRequest — AmbientMusicSystem
    // owns them, the battle track included.
    public const string AmbientCalm = "Music/ambient-calm";
    public const string AmbientStorm = "Music/ambient-storm";
    public const string AmbientChaos = "Music/ambient-chaos";
    public const string AmbientWar = "Music/ambient-war";

    /// <summary>
    /// The ambient bed per enemy tier, indexed by <c>WorldClockComponent.Cycle</c>: index 0 plays while no
    /// multiplier has been applied, index 1 once the first has, and so on. <c>AmbientMusicSystem</c> clamps
    /// to the last entry, so adding a fifth track is this array plus a key above it and nothing else.
    ///
    /// <para>All four are loudness-matched to the same target at bake time (see
    /// <c>Content/ATTRIBUTION.md</c>), which is what lets one volume below govern all of them — their
    /// masters were 5 LUFS apart, so peak-matching would have made the swaps a volume change as much as a
    /// music change.</para>
    /// </summary>
    public static readonly string[] AmbientTracks = [AmbientCalm, AmbientStorm, AmbientChaos, AmbientWar];

    /// <summary>
    /// The Necromancer fight, played INSTEAD of the biome bed for as long as his lifebar is up
    /// (<c>BossState.InRange</c> — one condition for both, so the music and the bar can never disagree
    /// about whether a fight is happening). <c>AmbientMusicSystem</c> owns the swap in both directions.
    ///
    /// <para><b>Deliberately NOT in <see cref="AmbientTracks"/>.</b> That table is indexed by the world's
    /// tier; this track is chosen by an event. Appending it would make the index mean two different things
    /// and would put the fight one cycle away from being the ambient bed.</para>
    ///
    /// <para>It plays at <see cref="AmbientVolume"/> like the beds, because it was baked to the same
    /// −18 LUFS target (see <c>Content/ATTRIBUTION.md</c>). A dial of its own here would be a MIX decision
    /// — "the fight is louder than the world" — rather than a correction for a hot master, and no such
    /// decision has been made.</para>
    /// </summary>
    public const string BattleNecromancer = "Music/battle-necromancer";

    // Mixed against how OFTEN each fires, not against how important it feels in isolation: the swing and
    // the landing happen constantly and sit low, the chest is rare and gets to be heard.
    public const float CoinVolume = 0.55f;
    public const float ChestVolume = 0.85f;
    // Subordinate to the chest it accompanies: the transaction is confirmation, the lid is the event. If
    // the two together jump out against the rest of the mix, ChestVolume is the dial — lowering this one
    // just makes the payment inaudible under the knock.
    public const float ChestPayVolume = 0.60f;
    // Its master was quiet enough to need normalising at bake time (see Content/ATTRIBUTION.md), so this
    // number is now an honest volume rather than a fight against the file.
    public const float ChestOpenVolume = 0.70f;
    // A BED, not an event: it plays continuously, so it has to sit far enough under the effects that a
    // coin or a swing still reads over it. One number for all four tracks, which only works because they
    // are loudness-matched to each other at bake time.
    public const float AmbientVolume = 0.35f;
    // Swing and land were both mixed DOWN hard because they are the two most frequent sounds in the game
    // — every jump lands, and the sword swings whether or not it connects — so the worry was fatigue. In
    // play they went the other way: the swing read as a whisper under its own hit, and landing was
    // inaudible, which costs the jump its weight. Raised until each is audible on its own without
    // crowding Hit (0.60), which must stay the louder of the swing pair: connecting has to sound like
    // more than missing.
    public const float SwingVolume = 0.46f;
    public const float HitVolume = 0.60f;
    public const float HurtVolume = 0.75f;
    public const float LandVolume = 0.38f;
    public const float EnemyDeathVolume = 0.50f;
    public const float FlameCollectVolume = 0.45f;   // fires often; a crackle, not an event
    public const float FlameIgniteVolume = 0.55f;
    // A BED under the other two while the key is held, so they punctuate it rather than fight it.
    public const float FlameBurnVolume = 0.40f;
    // A refusal the player may hear often, so it sits below the fire it is refusing to light.
    public const float HealDeniedVolume = 0.45f;
    // The pay-off of a 1.2s commitment, and rare — it gets to be heard.
    public const float HealSuccessVolume = 0.70f;
}
