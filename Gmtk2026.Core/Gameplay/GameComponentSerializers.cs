using System.Text.Json;
using System.Text.Json.Serialization;
using DefaultEcs;
using Gmtk2026.Gameplay.Component;
using MonoDreams.LevelEditor.Serialization;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Registers the serializers for the game's scene-authored components (the CORE_TENETS §9
/// extension recipe: component + registered serializer buys file authoring, Inspector editing,
/// undo, and byte-stable diffs). Call on every registry that reads or writes our scenes — the
/// gameplay screen's own reader AND the editor overlay's registry (a scene referencing a
/// <c>gmtk.*</c> key fails loud on load if the serializer is missing).
///
/// <para>Runtime-only components (player state, health, loadout, clock, live enemies, chest
/// runtime state, dropped items, HUD tags) are deliberately NOT registered — they live on
/// code-built entities or are (re)derived from the authored spawn points each run.</para>
/// </summary>
public static class GameComponentSerializers
{
    public const string HazardKey = "gmtk.Hazard";
    public const string PlayerSpawnKey = "gmtk.PlayerSpawn";
    public const string GoalKey = "gmtk.Goal";
    public const string EnemySpawnKey = "gmtk.EnemySpawn";
    public const string ChestSpawnKey = "gmtk.ChestSpawn";
    public const string GateKey = "gmtk.Gate";

    public static void RegisterGameComponents(this ComponentSerializerRegistry registry)
    {
        registry.Register(HazardKey, typeof(HazardComponent), WriteEmpty, (e, _) => e.Set(new HazardComponent()));
        registry.Register(PlayerSpawnKey, typeof(PlayerSpawnComponent), WriteEmpty, (e, _) => e.Set(new PlayerSpawnComponent()));
        registry.Register(GoalKey, typeof(GoalComponent), WriteEmpty, (e, _) => e.Set(new GoalComponent()));
        registry.Register(EnemySpawnKey, typeof(EnemySpawnComponent), WriteEnemySpawn, ReadEnemySpawn);
        registry.Register(ChestSpawnKey, typeof(ChestSpawnComponent), WriteEmpty, (e, _) => e.Set(new ChestSpawnComponent()));
        registry.Register(GateKey, typeof(GateComponent), WriteEmpty, (e, _) => e.Set(new GateComponent()));
    }

    // ---- EnemySpawnComponent (kind) ----

    private sealed class EnemySpawnDto
    {
        [JsonPropertyName("kind")] public string Kind { get; set; } = "skeleton";
    }

    private static JsonElement WriteEnemySpawn(Entity e) =>
        CanonicalJson.SerializeToElement(new EnemySpawnDto { Kind = e.Get<EnemySpawnComponent>().Kind });

    private static void ReadEnemySpawn(Entity e, JsonElement json)
    {
        var dto = json.Deserialize<EnemySpawnDto>()!;
        e.Set(new EnemySpawnComponent { Kind = dto.Kind });
    }

    private static JsonElement WriteEmpty(Entity _) => CanonicalJson.SerializeToElement(new { });
}
