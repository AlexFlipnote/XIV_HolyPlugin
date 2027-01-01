using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using SQLite;

namespace HoliestFluffiness;

public readonly record struct CharacterDbStats(
    int Count,
    long TotalGil,
    long TotalMgp,
    int WithFc,
    int UniqueFc,
    int WithPrivateHouse,
    int UniqueFcHouse,
    int WithSearchInfo,
    CharacterRecord? Richest,
    long AverageGil,
    Dictionary<uint, long> InventoryTotals,
    long TotalFcPoints
);

public sealed class CharacterDb : IDisposable
{
    private readonly SQLiteConnection db;

    // SQLiteConnection is not thread-safe and draw, framework and pool threads all use it,
    // so every db.* access goes through this lock.
    private readonly object dbLock = new();

    public CharacterDb(string path)
    {
        // SQLite-net caches TableMappings statically by type name, so after a hot-reload the stale
        // entry points at the old load context's type and throws InvalidCastException.
        ClearStaleMapping<CharacterRecord>();
        ClearStaleMapping<HousingBidRecord>();
        ClearStaleMapping<NoteRecord>();
        ClearStaleMapping<AddressRecord>();
        ClearStaleMapping<HouseVisitRecord>();
        ClearStaleMapping<CharacterFolderRecord>();
        ClearStaleMapping<EmoteCountRecord>();
        ClearStaleMapping<EmoteGivenRecord>();
        db = new SQLiteConnection(path);
        db.CreateTable<CharacterRecord>();
        db.CreateTable<HousingBidRecord>();
        db.CreateTable<NoteRecord>();
        db.CreateTable<AddressRecord>();
        db.CreateTable<HouseVisitRecord>();
        db.CreateTable<CharacterFolderRecord>();
        db.CreateTable<EmoteCountRecord>();
        db.CreateTable<EmoteGivenRecord>();
        AddColumnIfMissing("characters", "slot", "INTEGER");
        AddColumnIfMissing("characters", "inventory", "TEXT");
        AddColumnIfMissing("characters", "mgp", "INTEGER");
        AddColumnIfMissing("characters", "fc_points", "INTEGER");
        AddColumnIfMissing("characters", "fc_leader", "INTEGER");
        AddColumnIfMissing("notes", "hide_on_combat", "INTEGER");
        // Counts from before we stored the id, most of our own are known from the character list
        db.Execute("UPDATE emote_counts SET content_id = (SELECT f.content_id FROM character_folders f WHERE f.key = emote_counts.key) " +
                   "WHERE IFNULL(content_id, 0) = 0");
        FixDataCenters();
    }

    // Rows captured before DataCenters existed hold the stale World sheet DC; rewrite them from the table.
    private void FixDataCenters()
    {
        foreach (var rec in db.Table<CharacterRecord>().ToList())
        {
            if (DataCenters.NameFor(rec.World) is not { } dc || dc == rec.DataCenter) continue;
            rec.DataCenter = dc;
            db.Update(rec);
        }
    }

    // Every table read takes the lock and copies the rows out, so callers never hold a live query
    private List<T> All<T>() where T : new()
    {
        lock (dbLock) return [.. db.Table<T>()];
    }

    private void AddColumnIfMissing(string table, string column, string type)
    {
        try { db.Execute($"ALTER TABLE {table} ADD COLUMN {column} {type}"); }
        catch { /* column already exists */ }
    }

    private static void ClearStaleMapping<T>()
    {
        try
        {
            var field = typeof(SQLiteConnection).GetField(
                "_mappings", BindingFlags.Static | BindingFlags.NonPublic);
            if (field?.GetValue(null) is IDictionary cache && typeof(T).FullName is { } key)
                cache.Remove(key);
        }
        catch { /* reflection may fail on trimmed/obfuscated builds */ }
    }

    private sealed class StatsCache { public CharacterDbStats Value; }
    private volatile StatsCache? statsCache;

    // One pass over the table rather than ~9 separate full-table reads
    public CharacterDbStats GetStats()
    {
        var cache = statsCache;
        if (cache != null) return cache.Value;
        cache = new StatsCache { Value = ComputeStats() };
        statsCache = cache;
        return cache.Value;
    }

    private CharacterDbStats ComputeStats()
    {
        List<CharacterRecord> all;
        lock (dbLock) all = db.Table<CharacterRecord>().ToList();

        var uniqueFc      = new HashSet<string>();
        var uniqueFcHouse = new HashSet<string>();
        var invTotals     = new Dictionary<uint, long>();
        var fcPointsByFc  = new Dictionary<string, (long Points, DateTime LastSeen)>();

        int withFc = 0, withHouse = 0, withSearch = 0, gilCount = 0;
        long gilSum = 0, mgpSum = 0;
        CharacterRecord? richest = null;

        foreach (var r in all)
        {
            if (!string.IsNullOrEmpty(r.FreeCompany))  { withFc++; uniqueFc.Add(r.FreeCompany); }
            if (!string.IsNullOrEmpty(r.PrivateHouse)) withHouse++;
            if (!string.IsNullOrEmpty(r.FcHouse))      uniqueFcHouse.Add(r.FcHouse);
            if (!string.IsNullOrEmpty(r.SearchInfo))   withSearch++;

            if (r.Gil >= 0)
            {
                gilSum += r.Gil;
                gilCount++;
                if (richest == null || r.Gil > richest.Gil) richest = r;
            }
            if (r.Mgp >= 0) mgpSum += r.Mgp;

            // FC points are company-wide, so keep one reading per FC or members get summed twice
            if (!string.IsNullOrEmpty(r.FreeCompany) && r.FcPoints >= 0 &&
                (!fcPointsByFc.TryGetValue(r.FreeCompany, out var seen) || r.LastSeen > seen.LastSeen))
                fcPointsByFc[r.FreeCompany] = (r.FcPoints, r.LastSeen);

            if (r.Inventory != null &&
                JsonSerializer.Deserialize<Dictionary<uint, int>>(r.Inventory) is { } items)
            {
                foreach (var (id, qty) in items)
                    invTotals[id] = invTotals.GetValueOrDefault(id) + qty;
            }
        }

        return new CharacterDbStats(
            all.Count, gilSum, mgpSum,
            withFc, uniqueFc.Count, withHouse, uniqueFcHouse.Count, withSearch,
            richest, gilCount == 0 ? 0 : gilSum / gilCount, invTotals,
            fcPointsByFc.Values.Sum(v => v.Points));
    }

    // Every character-table write goes through here so the cached stats drop in lockstep
    private void RaiseChanged()
    {
        statsCache = null;
        allCache   = null;
    }

    public void Upsert(CharacterRecord record)
    {
        lock (dbLock) db.InsertOrReplace(record);
        RaiseChanged();
    }

    public void UpsertPreservingSlot(CharacterRecord record)
    {
        lock (dbLock)
        {
            if (record.Slot == 0)
                record.Slot = db.Find<CharacterRecord>(record.Key)?.Slot ?? 0;
            db.InsertOrReplace(record);
        }
        RaiseChanged();
    }

    public void UpsertSlot(string key, string name, string world, string dc, int slot)
    {
        lock (dbLock)
        {
            var existing = db.Find<CharacterRecord>(key);
            if (existing != null)
            {
                existing.Slot = slot;
                if (!string.IsNullOrEmpty(dc)) existing.DataCenter = dc;
                db.Update(existing);
            }
            else
            {
                db.Insert(new CharacterRecord
                {
                    Key        = key,
                    Name       = name,
                    World      = world,
                    DataCenter = dc,
                    Slot       = slot,
                    LastSeen   = DateTime.UtcNow,
                });
            }
        }
        RaiseChanged();
    }

    public CharacterRecord? GetByKey(string key)
    {
        lock (dbLock) return db.Find<CharacterRecord>(key);
    }

    // Read-only lookups over the shared cache (see GetAllCached)
    public CharacterRecord? GetByWorldAndSlot(string world, int slot) =>
        GetAllCached().FirstOrDefault(r => string.Equals(r.World, world, StringComparison.OrdinalIgnoreCase) && r.Slot == slot);

    public List<CharacterRecord> GetByWorld(string world) =>
        [.. GetAllCached()
            .Where(r => string.Equals(r.World, world, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.SlotSortKey)];

    public List<CharacterRecord> GetAll() => All<CharacterRecord>();

    // For UI that redraws every frame: one table read per change instead of per frame. Shared and
    // read-only; anything that edits a record must use GetAll/GetByKey and Upsert.
    private volatile IReadOnlyList<CharacterRecord>? allCache;

    public IReadOnlyList<CharacterRecord> GetAllCached() => allCache ??= GetAll();

    public void Delete(string key)
    {
        lock (dbLock)
        {
            db.Delete<CharacterRecord>(key);
            db.Delete<HouseVisitRecord>(key);
            db.Delete<CharacterFolderRecord>(key);
            db.Delete<EmoteCountRecord>(key);
            db.Table<EmoteGivenRecord>().Delete(r => r.Giver == key);
            db.Table<HousingBidRecord>().Delete(b => b.CharacterKey == key);
        }
        houseVisitsVersion.Bump();
        contentIdsVersion.Bump();
        RaiseChanged();
    }

    public void Reset(string key)
    {
        lock (dbLock)
        {
            var rec = db.Find<CharacterRecord>(key);
            if (rec == null) return;
            rec.FreeCompany  = null;
            rec.SearchInfo   = null;
            rec.PrivateHouse = null;
            rec.FcHouse      = null;
            rec.Gil          = -1;
            rec.Mgp          = -1;
            rec.FcPoints     = -1;
            rec.Inventory    = null;
            db.Update(rec);
        }
        RaiseChanged();
    }

    public List<HousingBidRecord> GetAllBids() => All<HousingBidRecord>();

    public List<HousingBidRecord> GetBidsByCharacter(string key)
    {
        lock (dbLock) return [.. db.Table<HousingBidRecord>().Where(b => b.CharacterKey == key)];
    }

    public void AddBid(HousingBidRecord bid)
    {
        lock (dbLock) db.Insert(bid);
    }

    public void DeleteBid(int id)
    {
        lock (dbLock) db.Delete<HousingBidRecord>(id);
    }

    public List<NoteRecord> GetAllNotes() => All<NoteRecord>();

    // Notes applicable to a given character: global notes plus notes authored under that character
    public List<NoteRecord> GetNotesForCharacter(string characterKey)
    {
        lock (dbLock) return [.. db.Table<NoteRecord>().Where(n => n.IsGlobal || n.Author == characterKey)];
    }

    // InsertOrReplace includes the autoincrement Id (0) and collides new rows,
    // so Insert creates and Update edits.
    public void AddNote(NoteRecord note)
    {
        lock (dbLock) db.Insert(note);
        notesVersion.Bump();
    }

    public void UpdateNote(NoteRecord note)
    {
        lock (dbLock) db.Update(note);
        notesVersion.Bump();
    }

    public void DeleteNote(int id)
    {
        lock (dbLock) db.Delete<NoteRecord>(id);
        notesVersion.Bump();
    }

    // Bumped on every note write, so per-frame UI can cache query results until it changes
    private readonly ChangeCounter notesVersion = new();
    public int NotesVersion => notesVersion.Value;

    public List<AddressRecord> GetAllAddresses() => All<AddressRecord>();

    public void AddAddress(AddressRecord address)
    {
        lock (dbLock) db.Insert(address);
        addressesVersion.Bump();
    }

    public void UpdateAddress(AddressRecord address)
    {
        lock (dbLock) db.Update(address);
        addressesVersion.Bump();
    }

    public void DeleteAddress(int id)
    {
        lock (dbLock) db.Delete<AddressRecord>(id);
        addressesVersion.Bump();
    }

    // Bumped on every address write, so the estate quick-add can recheck without polling the table
    private readonly ChangeCounter addressesVersion = new();
    public int AddressesVersion => addressesVersion.Value;

    public List<HouseVisitRecord> GetAllHouseVisits() => All<HouseVisitRecord>();

    // Keyed by character, no autoincrement id, so InsertOrReplace is safe here
    public void SetHouseVisit(string key, string house, DateTime visitUtc)
    {
        lock (dbLock) db.InsertOrReplace(new HouseVisitRecord { Key = key, House = house, LastVisit = visitUtc });
        houseVisitsVersion.Bump();
    }

    // Bumped on every visit write, so the reminder only rebuilds its list when something changed
    private readonly ChangeCounter houseVisitsVersion = new();
    public int HouseVisitsVersion => houseVisitsVersion.Value;

    // Finds the counts by content id and brings them over to the current name, along with what was given
    public EmoteCountRecord ClaimEmoteCounts(string key, long contentId)
    {
        lock (dbLock)
        {
            if (contentId != 0) db.RunInTransaction(() =>
            {
                // Another of ours had this name before, theirs waits under the id until they log in
                if (db.Find<EmoteCountRecord>(key) is { } other && other.ContentId != 0 && other.ContentId != contentId)
                    MoveEmotes(other, $"{key}#{other.ContentId}");
                foreach (var old in db.Table<EmoteCountRecord>().Where(r => r.ContentId == contentId && r.Key != key).ToList())
                    MoveEmotes(old, key);
            });

            var counts = db.Find<EmoteCountRecord>(key) ?? new EmoteCountRecord { Key = key };
            if (contentId == 0 || counts.ContentId == contentId) return counts;
            counts.ContentId = contentId;
            db.Update(counts); // does nothing for a new one, that gets saved with the first pat
            return counts;
        }
    }

    // The name only matches counts that have no id yet. Miss those and they'd be added on top at the next login
    public string? FindEmoteKey(long contentId, string name)
    {
        var all = All<EmoteCountRecord>();
        if (all.Find(r => r.ContentId == contentId) is { } known) return known.Key;
        var named = all.FindAll(r => r.ContentId == 0 && r.Key.StartsWith($"{name}@", StringComparison.Ordinal));
        return named.Count == 1 ? named[0].Key : null;
    }

    private void MoveEmotes(EmoteCountRecord counts, string to)
    {
        var from = counts.Key;
        if (db.Find<EmoteCountRecord>(to) is { } already) counts.Add(already);
        db.Delete<EmoteCountRecord>(from);
        counts.Key = to;
        db.InsertOrReplace(counts);

        foreach (var rec in db.Table<EmoteGivenRecord>().Where(r => r.Giver == from).ToList())
        {
            db.Delete<EmoteGivenRecord>(rec.Key);
            rec.Giver = to;
            rec.Key   = to + rec.Key[from.Length..];
            if (db.Find<EmoteGivenRecord>(rec.Key) is { } same) rec.Add(same);
            db.InsertOrReplace(rec);
        }
    }

    // Keyed by character, no autoincrement id, so InsertOrReplace is safe here
    public void SetEmoteCounts(EmoteCountRecord counts)
    {
        lock (dbLock) db.InsertOrReplace(counts);
    }

    public List<EmoteGivenRecord> GetEmotesGiven(string giver)
    {
        lock (dbLock) return [.. db.Table<EmoteGivenRecord>().Where(r => r.Giver == giver)];
    }

    // Keyed by giver and target, so InsertOrReplace is safe here too
    public void SetEmotesGiven(IEnumerable<EmoteGivenRecord> records)
    {
        lock (dbLock)
            foreach (var rec in records) db.InsertOrReplace(rec);
    }

    // Character key -> content id, for every character seen at login or on the character select list
    public Dictionary<string, ulong> GetAllContentIds()
    {
        lock (dbLock) return db.Table<CharacterFolderRecord>().ToList().ToDictionary(r => r.Key, r => (ulong)r.ContentId);
    }

    // Keyed by character, no autoincrement id, so InsertOrReplace is safe here. Only changed rows are written.
    public void SetContentIds(IEnumerable<(string Key, ulong ContentId)> entries)
    {
        var changed = false;
        lock (dbLock)
        {
            var known = db.Table<CharacterFolderRecord>().ToList().ToDictionary(r => r.Key, r => r.ContentId);
            foreach (var (key, cid) in entries)
            {
                if (cid == 0 || (known.TryGetValue(key, out var old) && old == (long)cid)) continue;
                db.InsertOrReplace(new CharacterFolderRecord { Key = key, ContentId = (long)cid });
                known[key] = (long)cid;
                changed    = true;
            }
        }
        if (changed) contentIdsVersion.Bump();
    }

    private readonly ChangeCounter contentIdsVersion = new();
    public int ContentIdsVersion => contentIdsVersion.Value;

    public void Dispose()
    {
        lock (dbLock) db.Close();
    }

    // Bumped on every write to one table, so per-frame UI can cache query results until it changes.
    // Thread-safe: writes happen on pool threads while the UI reads on the framework thread.
    private sealed class ChangeCounter
    {
        private int value;
        public int Value => Volatile.Read(ref value);
        public void Bump() => Interlocked.Increment(ref value);
    }
}
