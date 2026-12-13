using System;
using System.Collections.Generic;
using System.Text.Json;
using SQLite;

namespace HoliestFluffiness;

[Table("characters")]
public class CharacterRecord
{
    [PrimaryKey, Column("key")]
    public string Key { get; set; } = "";

    [Column("name")]
    public string Name { get; set; } = "";

    [Column("world")]
    public string World { get; set; } = "";

    [Column("data_center")]
    public string DataCenter { get; set; } = "";

    [Column("free_company")]
    public string? FreeCompany { get; set; }

    [Column("fc_leader")]
    public bool FcLeader { get; set; }

    [Column("search_info")]
    public string? SearchInfo { get; set; }

    [Column("private_house")]
    public string? PrivateHouse { get; set; }

    [Column("fc_house")]
    public string? FcHouse { get; set; }

    [Column("gil")]
    public long Gil { get; set; } = -1;

    [Column("mgp")]
    public long Mgp { get; set; } = -1;

    [Column("fc_points")]
    public long FcPoints { get; set; } = -1;

    [Column("last_seen")]
    public DateTime LastSeen { get; set; }

    [Column("slot")]
    public int Slot { get; set; }

    // "World/Slot" once the character select slot is known, else just the world. Not a column.
    [Ignore] public string WorldSlot => Slot > 0 ? $"{World}/{Slot}" : World;

    [Column("inventory")]
    public string? Inventory { get; set; }

    // Characters with a known slot first, in slot order; unknown slots (0) last. Not a column.
    [Ignore] public int SlotSortKey => Slot == 0 ? int.MaxValue : Slot;

    // Tracked item id -> count, parsed from the Inventory JSON. Empty when never collected.
    public Dictionary<uint, int> ParseInventory() =>
        Inventory != null ? JsonSerializer.Deserialize<Dictionary<uint, int>>(Inventory) ?? [] : [];
}
