using SQLite;

namespace HoliestFluffiness;

// Links a character to their content id, which names their FFXIV_CHR settings folder. Kept out of the
// characters table so the login snapshot, which replaces whole character rows, can never wipe it.
[Table("character_folders")]
public class CharacterFolderRecord
{
    [PrimaryKey, Column("key")]
    public string Key { get; set; } = "";

    // ulong does not map cleanly in sqlite-net, so it is stored as the same 64 bits in a long
    [Column("content_id")]
    public long ContentId { get; set; }
}
