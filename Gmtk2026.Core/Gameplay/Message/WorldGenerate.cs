namespace Gmtk2026.Gameplay.Message;

/// <summary>
/// Build a world. Published with an explicit <paramref name="Seed"/> so a run is reproducible
/// (<c>MONODREAMS_SEED</c> pins it for replays); <c>WorldGenSystem</c> handles it SYNCHRONOUSLY, the
/// way the scene reader handles a load — the publisher can place the player the moment it returns.
/// </summary>
public readonly record struct WorldGenerate(int Seed);
