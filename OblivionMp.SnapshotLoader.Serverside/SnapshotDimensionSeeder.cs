using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Serverside.Archetypes;
using ReadyM.Api.Idents;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Seeding;

namespace OblivionMp.SnapshotLoader.Serverside;

/// <summary>
/// Fills a new dimension that seeds, the main one included, from the world snapshot: a low process entity for every ref
/// the game keeps running in the areas the dimension covers, in the dimension's scope so every player of the dimension
/// holds it, every persistent ref of those areas as a resident of its cell, and their leveled creature spawn points. A
/// dimension loaded from the save already has them.
/// </summary>
[Service]
public sealed partial class SnapshotDimensionSeeder(
    WorldSnapshot snapshot,
    SnapshotEntitySeeder entitySeeder,
    IEntities entities,
    IDimensions dimensions,
    ILogger logger)
    : IDimensionSeeder
{
    public void Seed(Dimension dimension)
    {
        SeedLowProcesses(dimension);
        SeedPersistentRefs(dimension.Id);
        SeedSpawners(dimension);
    }

    // A script enables and disables a spawn point in one dimension, so each dimension holds its own
    private void SeedSpawners(Dimension dimension)
    {
        var scope = Scope.Of(dimension);
        var seeded = 0;
        foreach (var (area, cellKind, cellX, cellY, reference) in snapshot.SpawnPoints)
        {
            if (dimensions.ResolveArea(dimension.Id, area).Dimension != dimension.Id)
                continue;

            var spawner = entities.Create<Spawner>(scope);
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
            seeded++;
        }

        logger.LogInformation("Seeded {Count} of {Total} spawn points in {Dimension}", seeded, snapshot.SpawnPoints.Count, dimension.Id);
    }

    // Those the seed places in an area the dimension covers. The doors, containers and variables one acts on in another
    // area are another dimension's, so its changes there would have nothing to land on.
    private void SeedLowProcesses(Dimension dimension)
    {
        var scope = Scope.Of(dimension);
        var seeded = 0;
        foreach (var (refId, baseId, area) in snapshot.LowProcessRefs)
        {
            if (dimensions.ResolveArea(dimension.Id, area).Dimension != dimension.Id)
                continue;

            var lowProcess = entities.Create<NpcLowProcess>(scope);
            lowProcess.RefId = refId;
            lowProcess.BaseId = new FormId(baseId);
            seeded++;
        }

        logger.LogInformation("Seeded {Count} of {Total} low process refs in {Dimension}", seeded, snapshot.LowProcessRefs.Count, dimension.Id);
    }

    // A script or another cell can name a persistent ref whether or not anyone has been to its cell. An area the
    // dimension does not cover is another dimension's, and so are its refs.
    private void SeedPersistentRefs(DimensionId dimension)
    {
        var seeded = 0;
        foreach (var (area, cell, reference) in snapshot.PersistentRefsByCell)
        {
            if (dimensions.ResolveArea(dimension, area).Dimension != dimension || !SnapshotEntitySeeder.IsSeeded(reference))
                continue;

            var cellId = new FullCellId(dimension, area, cell);
            if (!entitySeeder.TrySeed(reference, cellId, null, out var entity))
                continue;

            entities.MakeResident(entity, cellId);
            seeded++;
        }

        logger.LogInformation("Seeded {Count} persistent refs in {Dimension} as residents of their cells", seeded, dimension);
    }
}
