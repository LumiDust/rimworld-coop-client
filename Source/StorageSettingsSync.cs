using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using HarmonyLib;
using RimWorld;
using RimWorldCoop.Networking;
using RimWorldCoop.Simulation;
using Verse;

namespace RimWorldCoop;

/// <summary>The storage tab edits ThingFilter directly; its controls are not Command gizmos.
/// Capture the owner's actual change notification, coalesce bulk edits, and replay settings without
/// deserialising a Zone (which would also replace its cell list and break the slot/zone grids).</summary>
internal static class StorageSettingsSync
{
    internal const string CommandKind = "storage-settings";
    private const int MaxPayloadBytes = 60 * 1024;
    // Keep the user's value, not the live zone: a queued old authority frame may overwrite the zone before Flush.
    // Reuse one detached settings object per gesture so category edits do not serialise growing def lists per item.
    private static readonly Dictionary<Zone_Stockpile, StorageSettings> pending = [];
    internal static int Sent { get; private set; }
    internal static int Applied { get; private set; }
    internal static int Rejected { get; private set; }

    private sealed record Edit(int Map, int Zone, ReplicaStorageSettings Settings);

    internal static ReplicaStorageSettings Describe(StorageSettings settings)
    {
        var filter = settings.filter;
        var allowed = filter.AllowedThingDefs.Select(d => d.defName).OrderBy(n => n, StringComparer.Ordinal);
        var special = DefDatabase<SpecialThingFilterDef>.AllDefs
            .Where(d => !filter.Allows(d)).Select(d => d.defName).OrderBy(n => n, StringComparer.Ordinal);
        var hp = filter.AllowedHitPointsPercents;
        var quality = filter.AllowedQualityLevels;
        var mental = filter.AllowedMentalBreakChance;
        return new ReplicaStorageSettings((int)settings.Priority, string.Join("|", allowed), string.Join("|", special),
            hp.min, hp.max, (int)quality.min, (int)quality.max, mental.min, mental.max);
    }

    /// <summary>A stable digest input including settings that leave AllowedThingDefs unchanged.</summary>
    internal static string Fingerprint(ReplicaStorageSettings state) => string.Join("\n",
        state.DisallowedSpecial, state.HitPointsMin.ToString("R", CultureInfo.InvariantCulture),
        state.HitPointsMax.ToString("R", CultureInfo.InvariantCulture), state.QualityMin, state.QualityMax,
        state.MentalBreakMin.ToString("R", CultureInfo.InvariantCulture),
        state.MentalBreakMax.ToString("R", CultureInfo.InvariantCulture));

    internal static bool Apply(StorageSettings settings, ReplicaStorageSettings state)
    {
        if (state is null || state.Allowed is null || state.DisallowedSpecial is null
            || state.Priority is < 0 or > 5 || state.QualityMin < 0 || state.QualityMax > 6
            || state.QualityMin > state.QualityMax || !Range(state.HitPointsMin, state.HitPointsMax)
            || !Range(state.MentalBreakMin, state.MentalBreakMax)) return false;
        // Resolve everything before touching the live filter. Unknown defs must not silently empty a stockpile.
        var allowed = new List<ThingDef>();
        foreach (var name in Names(state.Allowed))
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
            if (def is null) return false;
            allowed.Add(def);
        }
        var disallowed = new HashSet<SpecialThingFilterDef>();
        foreach (var name in Names(state.DisallowedSpecial))
        {
            var def = DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail(name);
            if (def is null) return false;
            disallowed.Add(def);
        }
        using var writing = SharedActions.StateWrite();
        var prepared = new StorageSettings();
        prepared.Priority = (StoragePriority)state.Priority;
        // A new filter starts empty: an empty Allowed string deliberately means Clear All, not missing data.
        foreach (var def in allowed) prepared.filter.SetAllow(def, true);
        foreach (var def in DefDatabase<SpecialThingFilterDef>.AllDefs)
            prepared.filter.SetAllow(def, !disallowed.Contains(def));
        prepared.filter.AllowedHitPointsPercents = new FloatRange(state.HitPointsMin, state.HitPointsMax);
        prepared.filter.AllowedQualityLevels = new QualityRange((QualityCategory)state.QualityMin, (QualityCategory)state.QualityMax);
        prepared.filter.AllowedMentalBreakChance = new FloatRange(state.MentalBreakMin, state.MentalBreakMax);
        // Vanilla's in-place whole-settings operation preserves the live filter's owner callback.
        settings.CopyFrom(prepared);
        return true;
    }

    private static bool Range(float min, float max) => float.IsFinite(min) && float.IsFinite(max)
        && min >= 0f && max <= 1f && min <= max;

    private static IEnumerable<string> Names(string names) => names.Split('|', StringSplitOptions.RemoveEmptyEntries);

    internal static void Queue(StorageSettings settings)
    {
        if (!SharedActions.PlayerActing || settings.owner is not Zone_Stockpile zone
            || !ReferenceEquals(zone.settings, settings) || zone.Map is not { } map
            || map.zoneManager?.AllZones.Contains(zone) != true) return;
        if (!pending.TryGetValue(zone, out var snapshot))
            pending[zone] = snapshot = new StorageSettings();
        snapshot.CopyFrom(settings);
    }

    /// <summary>Paste is also a Command gizmo. Suppress its legacy whole-Zone state only when storage settings
    /// are the entire change; leave rename/colour/third-party gizmo state on the existing generic path.</summary>
    internal static bool HandlesSettingsOnlyChange(Zone_Stockpile zone, string? before, string after)
    {
        if (!pending.ContainsKey(zone) || before is null) return false;
        try
        {
            var a = XElement.Parse(before);
            var b = XElement.Parse(after);
            var sa = a.Element("settings") ?? a.Elements().FirstOrDefault()?.Element("settings");
            var sb = b.Element("settings") ?? b.Elements().FirstOrDefault()?.Element("settings");
            if (sa is null || sb is null) return false;
            sa.Remove();
            sb.Remove();
            return XNode.DeepEquals(a, b);
        }
        catch (XmlException) { return false; }
    }

    /// <summary>One Allow All click invokes hundreds of filter callbacks; it is still one room command.</summary>
    internal static void Flush()
    {
        if (pending.Count == 0) return;
        var zones = pending.ToArray();
        pending.Clear();
        if (!SharedActions.PlayerActing) return;
        foreach (var entry in zones)
        {
            var zone = entry.Key;
            if (zone.Map is not { } map || !Find.Maps.Contains(map)
                || map.zoneManager?.AllZones.Contains(zone) != true || zone.settings?.filter is null) continue;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new Edit(map.uniqueID, zone.ID, Describe(entry.Value)));
            if (bytes.Length > MaxPayloadBytes)
            {
                Reject("配置过大：z#" + zone.ID);
                continue;
            }
            SharedColony.Send(new GameCommand(SharedColony.NextSequence(), 0, CommandKind, bytes));
            SharedColony.HoldAfterLocalAction();
            Sent++;
        }
    }

    internal static void ApplyCommand(byte[] payload)
    {
        if (payload.Length == 0 || payload.Length > MaxPayloadBytes) { Reject("载荷长度无效"); return; }
        Edit? edit;
        try { edit = JsonSerializer.Deserialize<Edit>(payload); }
        catch (JsonException) { Reject("配置格式无效"); return; }
        if (edit?.Settings is null) { Reject("配置缺失"); return; }
        var map = Find.Maps.FirstOrDefault(m => m.uniqueID == edit.Map);
        var zone = map?.zoneManager?.AllZones.OfType<Zone_Stockpile>().FirstOrDefault(z => z.ID == edit.Zone);
        if (zone?.settings is null || !Apply(zone.settings, edit.Settings))
        {
            Reject("储藏区或定义未匹配：map=" + edit.Map + " z#" + edit.Zone);
            return;
        }
        Applied++;
    }

    private static void Reject(string detail)
    {
        if (Rejected++ < 8) Log.Warning("[RimWorldCoop] 储藏区设置同步失败：" + detail);
    }

    internal static string Summary() => $"储存设置 发送={Sent} 应用={Applied} 失败={Rejected}";

    internal static void ResetForNewWorld()
    {
        pending.Clear();
        Sent = Applied = Rejected = 0;
    }
}

/// <summary>Every normal storage-filter edit (including both sliders and paste) invokes TryNotifyChanged.
/// Priority has its own setter and does not invoke that callback. Neither capture cancels the vanilla UI write.</summary>
[HarmonyPatch]
internal static class StorageSettingsCapturePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(StorageSettings), "TryNotifyChanged");
        yield return AccessTools.PropertySetter(typeof(StorageSettings), nameof(StorageSettings.Priority));
    }

    private static void Postfix(StorageSettings __instance) => StorageSettingsSync.Queue(__instance);
}
