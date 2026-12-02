using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Common.Archetypes;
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
/// holds it, and every persistent ref of those areas as a resident of its cell. A dimension loaded from the save already
/// has them.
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
