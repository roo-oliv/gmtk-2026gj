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
/// track should not take the game down. Silence plus a Warning is the right failure.</para>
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
