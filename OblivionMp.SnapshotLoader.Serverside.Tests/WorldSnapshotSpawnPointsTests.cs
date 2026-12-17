using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using OblivionMp.SnapshotLoader.Serverside;
using ReadyM.Api.Idents;
using ReadyM.Relay.Common.Oblivion.ECS.Values;

namespace OblivionMp.SnapshotLoader.Serverside.Tests;

/// <summary>
/// The snapshot's spawn points are the refs whose base is a leveled creature list, each with the area and the cell the
/// seed places it in, and its leveled creature lists are found by id.
/// </summary>
public sealed class WorldSnapshotSpawnPointsTests : IDisposable
{
    private readonly string _contentFolder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public void Dispose() => Directory.Delete(_contentFolder, true);

    [Fact]
    public void Spawn_points_carry_their_area_cell_and_level_offset()
    {
        WriteSeed("""
            {"Lists":[]}
            """);

        var snapshot = new WorldSnapshot(NullLogger.Instance, new SeedSettings(_contentFolder));

        var spawnPoints = snapshot.SpawnPoints
            .Select(point => (point.Area, point.CellKind, point.CellX, point.CellY, point.Reference.RefId, point.Reference.BaseId, point.Reference.LevelOffset, point.Reference.InitiallyDisabled))
            .OrderBy(point => point.RefId);
        Assert.Equal(
            [
                (new AreaId("Cave"), ParentCellKind.Interior, 0, 0, 10u, 100u, (int?)3, (bool?)null),
                (new AreaId("Outside"), ParentCellKind.Exterior, -4, 7, 20u, 101u, (int?)-3, (bool?)true),
                (new AreaId("Outside"), ParentCellKind.Exterior, -4, 7, 21u, 100u, (int?)null, (bool?)null),
            ],
            spawnPoints);
    }

    [Fact]
    public void Leveled_creature_lists_are_found_by_id_with_their_entries_and_template()
    {
        WriteSeed("""
            {"Lists":[
                {"Id":100,"EditorId":"Wolves","ChanceNone":25,"CalcAllLevels":true,"CalcEachCount":false,"TemplateId":7,
                 "Entries":[{"Level":1,"Count":2,"CreatureId":500,"Kind":"Creature"},{"Level":5,"Count":1,"CreatureId":101,"Kind":"LeveledCreature"}]},
                {"Id":101,"ChanceNone":0,"CalcAllLevels":false,"CalcEachCount":true,
                 "Entries":[{"Level":3,"Count":1,"CreatureId":600,"Kind":"NPC"}]}]}
            """);

        var snapshot = new WorldSnapshot(NullLogger.Instance, new SeedSettings(_contentFolder));

        Assert.True(snapshot.TryGetLeveledCreatureList(100, out var wolves));
        Assert.Equal((100u, (byte)25, true, false, (uint?)7), (wolves.Id, wolves.ChanceNone, wolves.CalcAllLevels, wolves.CalcEachCount, wolves.TemplateId));
        Assert.Equal(
            [((ushort)1, (ushort)2, 500u, (FormType?)FormType.Creature), ((ushort)5, (ushort)1, 101u, (FormType?)FormType.LeveledCreature)],
            wolves.Entries.Select(entry => (entry.Level, entry.Count, entry.CreatureId, entry.Kind)));

        Assert.True(snapshot.TryGetLeveledCreatureList(101, out var nested));
        Assert.Equal(((uint?)null, true), (nested.TemplateId, nested.CalcEachCount));
        Assert.False(snapshot.TryGetLeveledCreatureList(102, out _));
    }

    private void WriteSeed(string leveledCreatures)
    {
        var files = new Dictionary<string, string>
        {
            ["index.json"] = $$"""
                {"SchemaVersion":{{WorldSnapshot.SchemaVersion}},"LoadOrder":[],"Areas":[
                    {"AreaId":"Cave","IsInterior":true,"Cells":[{"File":"Cave/interior.json"}]},
                    {"AreaId":"Outside","IsInterior":false,"Cells":[{"X":-4,"Y":7,"File":"Outside/-4,7.json"}]}]}
                """,
            ["Cave/interior.json"] = """
                {"References":[
                    {"RefId":10,"BaseId":100,"BaseType":"LeveledCreature","LevelOffset":3},
                    {"RefId":11,"BaseId":2,"BaseType":"Creature"}]}
                """,
            ["Outside/-4,7.json"] = """
                {"References":[
                    {"RefId":20,"BaseId":101,"BaseType":"LeveledCreature","LevelOffset":-3,"InitiallyDisabled":true},
                    {"RefId":21,"BaseId":100,"BaseType":"LeveledCreature"}]}
                """,
            ["leveled-items.json"] = """{"Lists":[]}""",
            ["leveled-creatures.json"] = leveledCreatures,
            ["item-values.json"] = """{"Items":[]}""",
            ["npc-templates.json"] = """{"Npcs":[]}""",
        };

        Directory.CreateDirectory(_contentFolder);
        using var seed = ZipFile.Open(Path.Combine(_contentFolder, "seed.zip"), ZipArchiveMode.Create);
        foreach (var (file, json) in files)
        {
            using var writer = new StreamWriter(seed.CreateEntry($"world/{file}").Open());
            writer.Write(json);
        }
    }
}
