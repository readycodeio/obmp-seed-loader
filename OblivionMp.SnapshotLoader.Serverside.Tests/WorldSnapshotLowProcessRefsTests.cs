using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using OblivionMp.SnapshotLoader.Serverside;

namespace OblivionMp.SnapshotLoader.Serverside.Tests;

/// <summary>
/// The snapshot's low process refs are the ones the seed marks, and none without a seed.
/// </summary>
public sealed class WorldSnapshotLowProcessRefsTests : IDisposable
{
    private readonly string _contentFolder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public void Dispose() => Directory.Delete(_contentFolder, true);

    [Fact]
    public void Low_process_refs_are_the_ones_the_seed_marks()
    {
        WriteSeed(new()
        {
            ["index.json"] = $$"""
                {"SchemaVersion":{{WorldSnapshot.SchemaVersion}},"LoadOrder":[],"Areas":[
                    {"AreaId":"Tavern","IsInterior":true,"Cells":[{"File":"Tavern/interior.json"}]}]}
                """,
            ["Tavern/interior.json"] = """
                {"References":[
                    {"RefId":10,"BaseId":1,"BaseType":"NPC","Persistent":true,"LowProcess":true},
                    {"RefId":11,"BaseId":1,"BaseType":"NPC","Persistent":true},
                    {"RefId":12,"BaseId":3,"BaseType":"Creature","Persistent":true,"LowProcess":true},
                    {"RefId":13,"BaseId":2,"BaseType":"Door","Persistent":true}]}
                """,
            ["leveled-items.json"] = """{"Lists":[]}""",
            ["leveled-creatures.json"] = """{"Lists":[]}""",
            ["item-values.json"] = """{"Items":[]}""",
            ["npc-templates.json"] = """{"Npcs":[]}""",
        });

        var snapshot = new WorldSnapshot(NullLogger.Instance, new SeedSettings(_contentFolder));

        Assert.Equal([(10u, 1u), (12u, 3u)], snapshot.LowProcessRefs.Select(lowProcess => (lowProcess.RefId, lowProcess.BaseId)).Order());
    }

    [Fact]
    public void No_seed_lists_no_low_process_refs()
    {
        Directory.CreateDirectory(_contentFolder);

        var snapshot = new WorldSnapshot(NullLogger.Instance, new SeedSettings(_contentFolder));

        Assert.Empty(snapshot.LowProcessRefs);
    }

    private void WriteSeed(Dictionary<string, string> files)
    {
        Directory.CreateDirectory(_contentFolder);
        using var seed = ZipFile.Open(Path.Combine(_contentFolder, "seed.zip"), ZipArchiveMode.Create);
        foreach (var (file, json) in files)
        {
            using var writer = new StreamWriter(seed.CreateEntry($"world/{file}").Open());
            writer.Write(json);
        }
    }
}
