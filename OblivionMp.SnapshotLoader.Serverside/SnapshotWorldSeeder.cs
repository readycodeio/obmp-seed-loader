using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Serverside.Archetypes;
using ReadyM.Api.Idents;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.Relay.Common.Oblivion.ECS.Values;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Seeding;

namespace OblivionMp.SnapshotLoader.Serverside;

/// <summary>
/// Fills a new World from the world snapshot: the item values trade checks against, the npc templates inventories
/// are rolled from, and the leveled creature spawn points with their lists, all Global. A World loaded from the save
/// already has them. The low process and persistent refs are each dimension's (<see cref="SnapshotDimensionSeeder"/>).
/// </summary>
[Service]
public sealed partial class SnapshotWorldSeeder(WorldSnapshot snapshot, IEntities entities, ILogger logger)
    : IWorldSeeder
{
    public void Seed(World world)
    {
        SeedItemValues();
        SeedNpcTemplates();
        SeedSpawners();
    }

    private void SeedItemValues()
    {
        if (snapshot.ItemValues.Count == 0)
        {
            logger.LogWarning("The seed has no item values, trade prices are checked against the client's values");
            return;
        }

        var values = entities.Create<ItemValues>();
        foreach (var record in snapshot.ItemValues)
            values.SetValues(record.ItemId, new ItemValue(record.Value, record.HasComputedValue == true));

        logger.LogInformation("Seeded {Count} item values", values.ValuesCount);
    }

    private void SeedNpcTemplates()
    {
        foreach (var record in snapshot.NpcTemplates)
        {
            var template = entities.Create<NpcTemplate>();
            template.Id = new FormId(record.Id);
            template.Level = record.Level;
            template.PcLevelOffset = record.PcLevelOffset;
            template.CalcMin = record.CalcMin;
            template.CalcMax = record.CalcMax;
            foreach (var item in record.Items ?? [])
            {
                if (item.Kind is not { } kind)
                {
                    logger.LogError("Npc template {BaseId:X8}: item {ItemId:X8} has no kind in the seed, it is left out", record.Id, item.ItemId);
                    continue;
                }

                if (kind == FormType.LeveledItem)
                    LeveledListSeeding.Ensure(snapshot, entities, logger, item.ItemId);

                template.AddItems(new BaseContainerItem(new FormId(item.ItemId), item.Count, kind));
            }
        }

        logger.LogInformation("Seeded {Count} npc templates", snapshot.NpcTemplates.Count);
    }

    // A spawner is shared by every dimension, each cell copy keeps what it has spawned from it
    private void SeedSpawners()
    {
        var listIds = new HashSet<uint>();
        foreach (var (area, cellKind, cellX, cellY, reference) in snapshot.SpawnPoints)
        {
            var spawner = entities.Create<Spawner>();
            spawner.RefId = reference.RefId;
            spawner.BaseId = new FormId(reference.BaseId);
            spawner.Position = TesUnrealSpace.ToUnrealLocation(new(reference.Position.X, reference.Position.Y, reference.Position.Z));
            spawner.Rotation = TesUnrealSpace.ToUnrealYawDegrees(reference.Rotation.Z);
            spawner.Area = area;
            spawner.ParentCellKind = cellKind;
            spawner.ParentCellX = cellX;
            spawner.ParentCellY = cellY;
            spawner.LevelOffset = reference.LevelOffset ?? 0;
            spawner.IsDisabled = reference.InitiallyDisabled == true;
            if (listIds.Add(reference.BaseId))
                LeveledListSeeding.EnsureCreatureList(snapshot, entities, logger, reference.BaseId);
        }

        logger.LogInformation("Seeded {Count} spawn points with {Lists} leveled creature lists", snapshot.SpawnPoints.Count, listIds.Count);
    }
}
