using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

// /ht: finds a saved address by (partial) name and sends Lifestream there
public sealed class AddressTravelHandler
{
    private readonly CharacterDb characterDb;
    private readonly IChatGui chatGui;
    private readonly Action<string> invokeLifestream;
    private readonly Func<bool> isLifestreamBusy;

    public AddressTravelHandler(CharacterDb characterDb, IChatGui chatGui,
        Action<string> invokeLifestream, Func<bool> isLifestreamBusy)
    {
        this.characterDb      = characterDb;
        this.chatGui          = chatGui;
        this.invokeLifestream = invokeLifestream;
        this.isLifestreamBusy = isLifestreamBusy;
    }

    // An exact name wins over partial hits, so "home" still works next to "home 2"
    public static List<AddressRecord> Find(IEnumerable<AddressRecord> all, string query)
    {
        var q = query.Trim().ToLowerInvariant();
        var list = all.ToList();
        var exact = list.Where(a => a.Name.Trim().ToLowerInvariant() == q).ToList();
        if (exact.Count > 0) return exact;
        return [.. list.Where(a => a.Name.ToLowerInvariant().Contains(q))];
    }

    public void TravelByName(string query)
    {
        var matches = Find(characterDb.GetAllAddresses(), query);
        if (matches.Count == 1)
            Travel(matches[0]);
        else if (matches.Count == 0)
            chatGui.PrintError($"[HF] No address matching '{query.Trim()}'.");
        else
            chatGui.PrintError($"[HF] Ambiguous: {string.Join(", ", matches.Select(a => a.Name))}");
    }

    public void Travel(AddressRecord address)
    {
        if (isLifestreamBusy())
        {
            chatGui.PrintError("[HF] Lifestream is busy, try again once it is done.");
            return;
        }

        invokeLifestream(address.LifestreamArgs);
        Common.ShowToast("Holy travel", $"Teleporting to {address.Name}\nDestination: {address.Label}");
    }
}
