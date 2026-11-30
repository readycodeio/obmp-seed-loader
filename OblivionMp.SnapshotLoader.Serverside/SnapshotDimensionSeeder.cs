using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Common.Archetypes;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Seeding;

namespace OblivionMp.SnapshotLoader.Serverside;

/// <summary>
/// Fills a new dimension that seeds, the main one included, from the world snapshot: a low process entity for every ref
/// the game keeps running, in the dimension's scope so every player of the dimension holds it, and every persistent ref
/// of the areas the dimension covers as a resident of its cell. A dimension loaded from the save already has them.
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
    }

    // Every one, also for a dimension that covers a few areas: the game runs them wherever its player stands
    private void SeedLowProcesses(Dimension dimension)
    {
        var scope = Scope.Of(dimension);
        foreach (var refId in snapshot.LowProcessRefs)
            entities.Create<NpcLowProcess>(scope).RefId = refId;

        logger.LogInformation("Seeded {Count} low process refs in {Dimension}", snapshot.LowProcessRefs.Count, dimension.Id);
    }

    // A script or another cell can name a persistent ref whether or not anyone has been to its cell. An area the
    // dimension does not cover is another dimension's, and so are its refs.
    private void SeedPersistentRefs(DimensionId dimension)
    {
        var seeded = 0;
        foreach (var (area, cell) in snapshot.Cells)
        {
            if (dimensions.ResolveArea(dimension, area).Dimension != dimension)
                continue;

            var cellId = new FullCellId(dimension, area, cell);
            if (!snapshot.TryLoadCell(cellId, out var file))
                throw new InvalidOperationException($"The seed lists cell {cellId} and has no file for it.");

            foreach (var reference in file.References)
            {
                if (reference.Persistent != true || !SnapshotEntitySeeder.IsSeeded(reference) || !entitySeeder.TrySeed(reference, cellId, null, out var entity))
                    continue;

                entities.MakeResident(entity, cellId);
                seeded++;
            }
        }

        logger.LogInformation("Seeded {Count} persistent refs in {Dimension} as residents of their cells", seeded, dimension);
    }
}
