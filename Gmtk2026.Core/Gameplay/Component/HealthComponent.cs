namespace Gmtk2026.Gameplay.Component;

/// <summary>Hit points for anything that can take sword or contact damage (player and enemies).
/// Runtime-only, never serialized.</summary>
public sealed class HealthComponent(float max)
{
    public float Max = max;
    public float Current = max;
}
