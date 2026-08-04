using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Media;
using MonoDreams.State;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The music backend, behind an interface for the same reason the engine's audio module puts
/// <c>IAudioPlayer</c> behind one: it makes <see cref="Systems.AmbientMusicSystem"/>'s decisions — which
/// track belongs to which cycle, when to swap, how the crossing sounds — testable without an audio device.
/// </summary>
public interface IMusicPlayer
{
    /// <summary>Start <paramref name="trackKey"/> from the beginning, looping, replacing whatever plays.</summary>
    void Play(string trackKey);

    /// <summary>Silence, and forget the track. The next <see cref="Play"/> starts from the beginning.</summary>
    void Stop();

    /// <summary>Live output level in [0, 1]; the system ramps this to cross between tracks.</summary>
    float Volume { get; set; }
}

/// <summary>
/// <see cref="IMusicPlayer"/> over XNA's <see cref="MediaPlayer"/> — the streaming, one-song-at-a-time
/// music path, which is what a <c>Song</c> is played through.
///
/// <para><b>Why MediaPlayer and not the SoundEffect mixer this game's SFX use.</b> A <c>SoundEffect</c> is
/// decoded PCM held in memory: 5.76 MB per stereo minute, so the four ambient tracks would be 82.6 MB of
/// content. A <c>Song</c> is a compressed .ogg the platform streams — ~6.6 MB for the same four. That is
/// also why this lives beside the game rather than inside the engine's audio module: the module's contract
/// is <c>SoundEffect</c> playback with per-instance mixing, and music is a different mechanism (global,
/// single-track, streamed) rather than a missing feature of that one.</para>
///
/// <para>A failed load is swallowed with a log line, deliberately: music is atmosphere, and a missing
/// track should not take the game down. Silence plus a Warning is the right failure — and it is a case
/// that really happens: the licensed <c>.ogg</c> masters are gitignored (Content/ATTRIBUTION.md), so a
/// clone without them builds against silent placeholders, and a build predating that guard has no music
/// <c>.xnb</c> at all. Verified by deleting <c>Content/Music</c> from a build's output: one Warning per
/// track, no crash, and no retry storm — <see cref="Systems.AmbientMusicSystem"/> records the track as
/// current whether or not it started, so a failure costs one line and not one per frame.</para>
///
/// <para><b>A failed Play STOPS, which is not the same as doing nothing.</b> MediaPlayer holds one
/// stream, so if a swap's new track cannot load and we simply return, the OUTGOING track — which the
/// fade had only turned down, never stopped — ramps back up while the system believes the new one is
/// playing. Silence is what a missing track must sound like, so the catch stops the stream.</para>
/// </summary>
public sealed class MediaPlayerMusicPlayer(ContentManager content) : IMusicPlayer
{
    private string _loaded;

    public float Volume
    {
        get => MediaPlayer.Volume;
        set => MediaPlayer.Volume = value;
    }

    public void Play(string trackKey)
    {
        try
        {
            var song = content.Load<Song>(trackKey);
            MediaPlayer.IsRepeating = true;
            MediaPlayer.Play(song);
            _loaded = trackKey;
        }
        catch (System.Exception exception)
        {
            Logger.Warning($"Music track '{trackKey}' failed to play: {exception.Message}");
            _loaded = null;
            // Whatever was playing before this swap is still on the one stream, turned down rather than
            // stopped. Leave it and the fade ramps the OLD track back up under a system that thinks the
            // new one is on.
            try { MediaPlayer.Stop(); } catch { /* nothing to stop, or no audio device at all */ }
        }
    }

    public void Stop()
    {
        if (_loaded == null) return;
        try
        {
            MediaPlayer.Stop();
        }
        catch (System.Exception exception)
        {
            Logger.Warning($"Music stop failed: {exception.Message}");
        }
        _loaded = null;
    }
}
