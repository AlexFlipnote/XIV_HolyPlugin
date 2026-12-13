using System;
using SQLite;

namespace HoliestFluffiness;

// Last time a character walked into their own private estate. Kept out of the characters table so the
// login snapshot, which replaces whole character rows, can never wipe it.
[Table("house_visits")]
public class HouseVisitRecord
{
    [PrimaryKey, Column("key")]
    public string Key { get; set; } = "";

    // The estate label at the time of the visit, so a visit to an old house does not count for a new one
    [Column("house")]
    public string House { get; set; } = "";

    [Column("last_visit")]
    public DateTime LastVisit { get; set; }
}
