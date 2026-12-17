using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.Relay.Common.Oblivion.ECS.Values;

namespace OblivionMp.SnapshotLoader.Serverside;

public sealed class WorldSnapshot
{
    public const int SchemaVersion = 12;

    private const string SeedFileName = "seed.zip";
    private const string WorldFolder = "world";
    private const string IndexFileName = "index.json";
    private const string LeveledItemsFileName = "leveled-items.json";
    private const string LeveledCreaturesFileName = "leveled-creatures.json";
    private const string ItemValuesFileName = "item-values.json";
    private const string NpcTemplatesFileName = "npc-templates.json";

    // Not thread-safe, which is fine: the seeders run on the game thread.
    private readonly ZipArchive? _seed;
    // Seed data has no dimension: a cell's file is the same in every one
    private readonly Dictionary<(AreaId Area, CellId Cell), string> _fileByCell = [];
    private readonly Dictionary<uint, LeveledItemRecord> _leveledItemListById = [];
    private readonly Dictionary<uint, LeveledCreatureRecord> _leveledCreatureListById = [];
    private readonly List<ItemValueRecord> _itemValues = [];
    private readonly List<NpcTemplateRecord> _npcTemplates = [];
    private readonly HashSet<uint> _persistentActors = [];
    private readonly List<(uint RefId, uint BaseId, AreaId Area)> _lowProcessRefs = [];
    private readonly List<(AreaId Area, CellId Cell, RefRecord Reference)> _persistentRefsByCell = [];
    private readonly List<(AreaId Area, ParentCellKind CellKind, int CellX, int CellY, RefRecord Reference)> _spawnPoints = [];
    private readonly List<string> _loadOrder = [];

    public WorldSnapshot(ILogger logger, SeedSettings settings)
    {
        var seedPath = Path.Combine(settings.ContentFolder, SeedFileName);
        if (!File.Exists(seedPath))
        {
            logger.LogWarning("No seed at {Path}, cells are not seeded", seedPath);
            return;
        }

        // Keep in RAM so we don't lock the file
        _seed = new ZipArchive(new MemoryStream(File.ReadAllBytes(seedPath)), ZipArchiveMode.Read);
        if (_seed.GetEntry(EntryName(IndexFileName)) is null)
        {
            logger.LogWarning("Seed at {Path} has no {Entry}, cells are not seeded", seedPath, EntryName(IndexFileName));
            return;
        }

        var index = Read(IndexFileName, WorldSnapshotJsonContext.Default.SnapshotIndex);
        if (index.SchemaVersion != SchemaVersion)
        {
            logger.LogWarning("Seed at {Path} has schema {Found}, expected {Expected}, cells are not seeded", seedPath, index.SchemaVersion, SchemaVersion);
            return;
        }

        foreach (var area in index.Areas)
        {
            var areaId = new AreaId(area.AreaId);
            foreach (var cell in area.Cells)
            {
                var cellId = area.IsInterior ? OblivionCellIds.Interior : OblivionCellIds.Exterior(cell.X!.Value, cell.Y!.Value);
                _fileByCell.Add((areaId, cellId), cell.File);
            }
        }

        foreach (var list in Read(LeveledItemsFileName, WorldSnapshotJsonContext.Default.LeveledItemsFileRecord).Lists)
            _leveledItemListById.Add(list.Id, list);

        foreach (var list in Read(LeveledCreaturesFileName, WorldSnapshotJsonContext.Default.LeveledCreaturesFileRecord).Lists)
            _leveledCreatureListById.Add(list.Id, list);

        _itemValues.AddRange(Read(ItemValuesFileName, WorldSnapshotJsonContext.Default.ItemValuesFileRecord).Items);
        _npcTemplates.AddRange(Read(NpcTemplatesFileName, WorldSnapshotJsonContext.Default.NpcTemplatesFileRecord).Npcs);
        _loadOrder.AddRange(index.LoadOrder);

        foreach (var area in index.Areas)
        {
            var areaId = new AreaId(area.AreaId);
            foreach (var cell in area.Cells)
                ReadCell(areaId, area.IsInterior, cell);
        }

        logger.LogInformation("Seed with {Areas} areas, {Cells} cells, {Actors} persistent actors, {SpawnPoints} spawn points, {Lists} leveled item lists, {CreatureLists} leveled creature lists, {Values} item values and {Npcs} npc templates, load order {LoadOrder}", index.Areas.Count, _fileByCell.Count, _persistentActors.Count, _spawnPoints.Count, _leveledItemListById.Count, _leveledCreatureListById.Count, _itemValues.Count, _npcTemplates.Count, string.Join(", ", index.LoadOrder));
    }

    // An actor walks, so the cell that reports it need not be the cell the seed places it in
    private void ReadCell(AreaId areaId, bool isInterior, CellIndexRecord cell)
    {
        var cellId = isInterior ? OblivionCellIds.Interior : OblivionCellIds.Exterior(cell.X!.Value, cell.Y!.Value);
        var cellKind = isInterior ? ParentCellKind.Interior : ParentCellKind.Exterior;
        foreach (var reference in Read(cell.File, WorldSnapshotJsonContext.Default.CellFileRecord).References)
        {
            // Kept with its cell, so a dimension seeds it without reading the cells again
            if (reference.Persistent == true)
                _persistentRefsByCell.Add((areaId, cellId, reference));

            if (reference.Persistent == true && reference.BaseType is FormType.NPC or FormType.Creature)
                _persistentActors.Add(reference.RefId);

            if (reference.LowProcess == true)
                _lowProcessRefs.Add((reference.RefId, reference.BaseId, areaId));

            if (reference.BaseType == FormType.LeveledCreature)
                _spawnPoints.Add((areaId, cellKind, cell.X ?? 0, cell.Y ?? 0, reference));
        }
    }

    /// <summary>The ref ids of the npcs and creatures the game keeps in memory wherever they are, or none without a seed.</summary>
    public IReadOnlySet<uint> PersistentActors => _persistentActors;

    /// <summary>
    /// The ref ids the game keeps running while the player is elsewhere, with their base forms and the area of the cell
    /// the seed places each in, or none without a seed.
    /// </summary>
    public IReadOnlyList<(uint RefId, uint BaseId, AreaId Area)> LowProcessRefs => _lowProcessRefs;

    /// <summary>Every persistent reference with the cell the seed places it in, in no dimension, or none without a seed.</summary>
    public IReadOnlyList<(AreaId Area, CellId Cell, RefRecord Reference)> PersistentRefsByCell => _persistentRefsByCell;

    /// <summary>
    /// Every leveled creature spawn point with the area and the cell the seed places it in, an interior being a cell
    /// at 0, 0, or none without a seed.
    /// </summary>
    public IReadOnlyList<(AreaId Area, ParentCellKind CellKind, int CellX, int CellY, RefRecord Reference)> SpawnPoints => _spawnPoints;

    public IReadOnlyList<ItemValueRecord> ItemValues => _itemValues;

    public IReadOnlyList<NpcTemplateRecord> NpcTemplates => _npcTemplates;

    /// <summary>The plugins the snapshot was exported from, in load order, or none without a seed.</summary>
    public IReadOnlyList<string> LoadOrder => _loadOrder;

    public bool TryGetLeveledItemList(uint id, out LeveledItemRecord list) => _leveledItemListById.TryGetValue(id, out list);

    public bool TryGetLeveledCreatureList(uint id, out LeveledCreatureRecord list) => _leveledCreatureListById.TryGetValue(id, out list);

    public bool TryLoadCell(FullCellId cellId, out CellFileRecord cell)
    {
        if (!_fileByCell.TryGetValue((cellId.AreaId, cellId.CellId), out var file))
        {
            cell = default;
            return false;
        }

        cell = Read(file, WorldSnapshotJsonContext.Default.CellFileRecord);
        return true;
    }

    // Seed files are under world/ in the zip, and the index names cell files relative to it
    private static string EntryName(string file) => $"{WorldFolder}/{file}";

    private T Read<T>(string file, JsonTypeInfo<T> typeInfo) where T : struct
    {
        var entry = _seed!.GetEntry(EntryName(file)) ?? throw new InvalidDataException($"The seed has no {EntryName(file)}");
        using var stream = entry.Open();
        return JsonSerializer.Deserialize(stream, typeInfo);
    }
}