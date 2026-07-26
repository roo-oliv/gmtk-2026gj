using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Plays the ambient track that belongs to the world's current enemy tier, crosses between tracks when the
/// countdown steps the multiplier, and hands the world over to the Necromancer's battle track while his
/// fight is on.
///
/// <para><b>The tier is the cycle count</b>, and <see cref="GameSounds.AmbientTracks"/> is indexed by it:
/// no multiplier yet -> calm, first -> storm, second -> chaos, third and beyond -> war. Past the end of the
/// table the last track holds, because a run can outlast the music and silence would read as a bug.</para>
///
/// <para><b>The battle track is an OVERRIDE, not a fifth tier.</b> While the fight is on,
/// <see cref="GameSounds.BattleNecromancer"/> replaces whatever bed the tier asked for; when it ends the bed
/// is re-derived from the clock, so a fight won in cycle 3 returns to war and never to calm — the tier is
/// state this system reads, never state it holds. The condition is <see cref="BossState.InRange"/>, the same
/// flag that raises his lifebar: one condition, so the music and the bar cannot disagree about whether a
/// fight is happening.</para>
///
/// <para><b>That flag is DEBOUNCED, asymmetrically, and that is what stops the boundary thrashing.</b> The
/// range edge is a line in the world, so walking along it flips <c>InRange</c> as fast as she can step, and
/// each flip would otherwise cost a full dip plus a track restarting from bar one. The music therefore keeps
/// its own belief about the fight, and only adopts the flag once the flag has HELD:
/// <see cref="BattleEnterSeconds"/> to start believing (near-immediate — the lifebar is already up, and the
/// fade is longer than this delay anyway) and <see cref="BattleLeaveSeconds"/> to stop (lazy — stepping out
/// of range and back is the single most common thing a player does mid-fight, and it should cost nothing).
/// A second guard covers the slower flap: a dip already in progress is RE-AIMED every frame, and abandoned
/// outright if the destination has become the track that is still playing, so a swap that changed its mind
/// mid-fade ramps the same stream back up instead of restarting it.</para>
///
/// <para><b>Swaps are a dip, not a cut.</b> MediaPlayer plays one song at a time, so a true crossfade would
/// need two streams; instead the outgoing track ramps down over <see cref="FadeSeconds"/>, the new one
/// starts, and it ramps up. That lands well here because the swap happens ON the cycle boundary — the
/// moment half the world dies and the status line announces the multiplier — so a breath before new music
/// is the shape the event already has. The same dip carries the fight, where it reads as the room changing.
/// Its one real cost is that a swap the debounce did not absorb restarts the incoming track from the
/// beginning: MediaPlayer has no resume, and there is only one stream to resume into.</para>
///
/// <para><b>It runs outside the pause gate</b> (like <c>SoundEffectsSystem</c>), so the bed continues under
/// the menu. It also keeps its own clock off <c>GameState.Time</c> rather than counting frames, so a fade
/// takes the same wall time whatever the frame rate.</para>
/// </summary>
public sealed class AmbientMusicSystem : ISystem<GameState>
{
    /// <summary>Each half of a swap: down, then up. Short enough not to feel like a pause in the music,
    /// long enough that neither end is a click.</summary>
    public const float FadeSeconds = 0.9f;

    /// <summary>How long <see cref="BossState.InRange"/> must hold before the music believes the fight has
    /// STARTED. Barely more than a frame: it exists to swallow a single-frame flicker as she crosses the
    /// line, not to delay the music, and it disappears under the fade that follows it.</summary>
    public const float BattleEnterSeconds = 0.1f;

    /// <summary>And before it believes the fight has ENDED. Deliberately far longer, and longer than a whole
    /// dip: backing out of his range for a moment is part of fighting him, and dropping the battle track
    /// every time she retreats would narrate a fight that is still going on. It also means a full
    /// out-and-back inside this window costs nothing at all — the belief never changes, so no fade starts.
    /// The visible consequence is that the bed takes about this long to return after he dies, which is the
    /// right side to err on.</summary>
    public const float BattleLeaveSeconds = 1.5f;

    private readonly EntitySet _clocks;
    private readonly IMusicPlayer _player;
    private readonly BossState _boss;

    // Nullable on purpose, both of them: null is a VALUE here — "no track", which is what boot and the gap
    // between runs sound like — not an unset field.
    private string? _current;
    private string? _pending;
    private float _fade = 1f;
    private bool _fadingOut;

    /// <summary>What the MUSIC believes about the fight — <see cref="BossState.InRange"/> after the dwell,
    /// never the raw flag. Every decision below reads this one.</summary>
    private bool _battle;

    /// <summary>How long the raw flag has disagreed with <see cref="_battle"/>. Reset the moment they
    /// agree again, which is what makes a flicker free rather than cumulative.</summary>
    private float _dwell;

    public bool IsEnabled { get; set; } = true;

    public AmbientMusicSystem(World world, IMusicPlayer player, BossState? boss = null)
    {
        _clocks = world.GetEntities().With<WorldClockComponent>().AsSet();
        _player = player;
        // A screen with no Necromancer in it (the authored proto arena, a test host) gets a state nobody
        // ever writes, so InRange stays false and the beds behave exactly as they did before he existed.
        _boss = boss ?? new BossState();
    }

    public void Update(GameState state)
    {
        Debounce(state.Time);
        var wanted = WantedTrack();

        if (_fadingOut)
        {
            // The destination is decided when the dip LANDS, not when it starts, so a fight that began and
            // ended inside one fade is free: the track that is still playing is the track we want again,
            // and abandoning the dip ramps it back up rather than restarting it from the beginning.
            if (wanted == _current)
            {
                _fadingOut = false;
                _pending = null;
            }
            else
            {
                _pending = wanted;
            }
        }
        else if (wanted != _current)
        {
            if (_current == null)
            {
                Start(wanted);       // nothing playing: no reason to fade out of silence
            }
            else
            {
                _pending = wanted;
                _fadingOut = true;
            }
        }

        if (_fadingOut)
        {
            _fade -= state.Time / FadeSeconds;
            if (_fade <= 0f)
            {
                _fade = 0f;
                _fadingOut = false;
                Start(_pending);     // null is legitimate: it means "no track for this tier"
                _pending = null;
            }
        }
        else if (_fade < 1f)
        {
            _fade = System.Math.Min(1f, _fade + state.Time / FadeSeconds);
        }

        _player.Volume = GameSounds.AmbientVolume * _fade;
    }

    /// <summary>Adopts <see cref="BossState.InRange"/> once it has held for the dwell that direction asks
    /// for. Nothing downstream sees the raw flag, so a player straddling the range edge cannot reach the
    /// track swap at all.</summary>
    private void Debounce(float dt)
    {
        if (_boss.InRange == _battle)
        {
            _dwell = 0f;
            return;
        }
        _dwell += dt;
        if (_dwell < (_boss.InRange ? BattleEnterSeconds : BattleLeaveSeconds)) return;
        _battle = _boss.InRange;
        _dwell = 0f;
    }

    /// <summary>The fight's track while the fight is on, otherwise the track for the world's tier — or null
    /// when there is no world (boot, or between runs).</summary>
    private string? WantedTrack()
    {
        // Ahead of the clock lookup, not folded into it: the fight outranks the tier rather than being one
        // of its entries, and it has to win even on the frames when the world is being torn down around it.
        if (_battle) return GameSounds.BattleNecromancer;

        foreach (var entity in _clocks.GetEntities())
        {
            var cycle = entity.Get<WorldClockComponent>().Cycle;
            var tracks = GameSounds.AmbientTracks;
            // Clamp rather than wrap: a long run should keep the most intense bed, not loop back to calm.
            return tracks[System.Math.Clamp(cycle, 0, tracks.Length - 1)];
        }
        return null;
    }

    private void Start(string? track)
    {
        _current = track;
        if (track == null)
        {
            _player.Stop();
            _fade = 1f;              // nothing to fade in; keep the level ready for the next start
            return;
        }
        _player.Play(track);
    }

    public void Dispose()
    {
        _player.Stop();
        _clocks.Dispose();
    }
}
