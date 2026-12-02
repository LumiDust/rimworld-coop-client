// Runtime regression: actual game mutators -> production capture -> wire recorder ->
// actual SharedActions.Apply -> actual ZoneSync.Publish/Apply -> native getters.
// No game logic is copied; csproj source-links the unmodified production implementation.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json.Nodes;
using HarmonyLib;
using RimWorld;
using RimWorldCoop;
using RimWorldCoop.Networking;
using Verse;

internal static class Program
{
    private const string GameDir = "C:/SteamLibrary/steamapps/common/RimWorld";
    private static readonly List<string> Logs = [];
    private static readonly List<GameCommand> Sent = [];
    private static Selector Selector = null!;
    private static ThingDef Component = null!, Spacer = null!;
    private static SpecialThingFilterDef Rotten = null!;
    private static int Passed, Failed, SettingsNotifications;
    private static bool ConnectionAvailable = true;

    public static int Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            foreach (var dir in new[] { GameDir, GameDir + "/Mods/Harmony/1.7/Assemblies" })
            {
                var path = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(path)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
            }
            return null;
        };
        try { return Run(args); }
        catch (Exception error) { Console.WriteLine(error); return 2; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string[] args)
    {
        var clock = Stopwatch.StartNew();
        var harmony = new Harmony("rimworld-coop.storage.runtime.tests");
        var game = Bootstrap(harmony);
        Console.WriteLine($"RUNTIME game={typeof(ThingFilter).Assembly.Location} version={File.ReadAllText(GameDir + "/Version.txt").Trim()}");
        Console.WriteLine("RUNTIME production=Source/*.cs + Networking/*.cs + Simulation/*.cs (unchanged source-linked)");
        Console.WriteLine("BOUNDARIES network=recorder canDeliver=fixture haulingInvalidation=record-only graphics=not-started");
        ZoneReadback(game);
        if (!args.Contains("--zones-only"))
        {
            var omitHooks = args.Contains("--without-storage-hooks");
            CapturePath(game, harmony, omitHooks);
            if (!omitHooks)
            {
                CombinedAndBulkEdits(game);
                PasteGizmoUsesOneChannel(game);
                InvalidStateIsAtomic(game);
                StateAndLifecycleGates(game);
                PendingEditSurvivesReadback(game);
            }
        }
        foreach (var line in Logs) Console.WriteLine("GAME " + line);
        Console.WriteLine($"SUMMARY passed={Passed} failed={Failed} zoneFailures={ZoneSync.ZoneApplyFailures} notifications={SettingsNotifications} elapsedMs={clock.ElapsedMilliseconds}");
        Console.WriteLine(Failed == 0 ? "RESULT PASS" : "RESULT FAIL");
        return Failed == 0 ? 0 : 1;
    }

    private static Game Bootstrap(Harmony harmony)
    {
        foreach (var name in new[] { "Message", "Warning", "Error" })
            foreach (var method in typeof(Log).GetMethods(BindingFlags.Public | BindingFlags.Static)
                         .Where(m => m.Name == name && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string)))
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(Program), nameof(CaptureLog)));
        Patch(AccessTools.Method(typeof(Zone_Stockpile), nameof(Zone_Stockpile.Notify_SettingsChanged)), nameof(RecordSettingsNotification));
        Patch(AccessTools.PropertyGetter(typeof(Find), nameof(Find.Selector)), nameof(GetSelector));
        Patch(AccessTools.PropertyGetter(typeof(RoomConnection), nameof(RoomConnection.CanDeliver)), nameof(Deliverable));
        Patch(AccessTools.Method(typeof(RoomConnection), nameof(RoomConnection.SendCommand)), nameof(RecordCommand));
        Patch(AccessTools.PropertyGetter(typeof(Prefs), nameof(Prefs.DevMode)), nameof(NotDevMode));
        Selector = new Selector();
        var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
        Set(game, "maps", new List<Map>()); Set(game, "components", new List<GameComponent>());
        Current.Game = game;
        Component = new ThingDef { defName = "ComponentIndustrial", label = "component", category = ThingCategory.Item, thingClass = typeof(Thing) };
        Spacer = new ThingDef { defName = "ComponentSpacer", label = "advanced component", category = ThingCategory.Item, thingClass = typeof(Thing) };
        DefDatabase<ThingDef>.Add(Component); DefDatabase<ThingDef>.Add(Spacer);
        Rotten = new SpecialThingFilterDef { defName = "AllowRotten", label = "rotten" };
        DefDatabase<SpecialThingFilterDef>.Add(Rotten);
        // The finite catalog replaces asset loading, not filter/storage code. StorageSettings(owner) stays real.
        var storable = new StorageSettings(null);
        storable.filter.SetAllow(Component, true); storable.filter.SetAllow(Spacer, true);
        AccessTools.Field(typeof(StorageSettings), "cachedEverStorableFixedSettings").SetValue(null, storable);
        return game;
        void Patch(MethodInfo method, string prefix) => harmony.Patch(method, prefix: new HarmonyMethod(typeof(Program), prefix));
    }

    private static void ZoneReadback(Game game)
    {
        var host = Stockpile(game, 31, 42);
        host.settings.filter.SetAllow(Component, true);
        host.settings.Priority = StoragePriority.Important;
        host.settings.filter.SetAllow(Rotten, false);
        host.settings.filter.AllowedHitPointsPercents = new FloatRange(.45f, .8f);
        host.settings.filter.AllowedQualityLevels = new QualityRange(QualityCategory.Good, QualityCategory.Excellent);
        var initial = ZoneSync.Publish().Zones;
        Check("publish:169-cells-component-and-priority", initial is { Count: 1 } && initial[0].Allowed == Component.defName && initial[0].Priority == (int)StoragePriority.Important && initial[0].Cells.Split(';').Length == 169,
            $"rows={initial?.Count ?? 0} allowed={initial?[0].Allowed} priority={initial?[0].Priority} cells={initial?[0].Cells.Split(';').Length}");
        if (initial is not { Count: 1 }) return;
        var replica = Stockpile(game, 31, 42);
        ZoneSync.Apply(initial[0]);
        Check("apply:component-remains-allowed", replica.settings.filter.Allows(Component), $"allowed={replica.settings.filter.Allows(Component)}");
        Check("apply:priority-remains-important", replica.settings.Priority == StoragePriority.Important, $"priority={replica.settings.Priority}");
        Check("apply:special-rotten-denial-preserved", !replica.settings.filter.Allows(Rotten), $"allowsRotten={replica.settings.filter.Allows(Rotten)} expected=False");
        Check("apply:hitpoint-range-preserved", replica.settings.filter.AllowedHitPointsPercents == host.settings.filter.AllowedHitPointsPercents,
            $"actual={replica.settings.filter.AllowedHitPointsPercents} expected={host.settings.filter.AllowedHitPointsPercents}");
        Check("apply:quality-range-preserved", replica.settings.filter.AllowedQualityLevels == host.settings.filter.AllowedQualityLevels,
            $"actual={replica.settings.filter.AllowedQualityLevels} expected={host.settings.filter.AllowedQualityLevels}");
        Activate(game, host);
        host.settings.filter.AllowedHitPointsPercents = new FloatRange(.6f, .9f);
        var changed = ZoneSync.Publish().Zones;
        Check("publish:settings-only-range-edit-emits-row", changed is { Count: 1 }, $"rows={changed?.Count ?? 0} expected=1 hp={host.settings.filter.AllowedHitPointsPercents}");
    }

    private static void CapturePath(Game game, Harmony harmony, bool omitHooks)
    {
        var client = Stockpile(game, 41, 88);
        Selector.SelectedObjects.Clear(); Selector.SelectedObjects.Add(client);
        SharedColony.Session.Playing();
        Check("capture:actual-player-gate-open", SharedActions.PlayerActing, SharedActions.GateDescription());
        var snapshots = SharedActions.CaptureGizmoTargets();
        Check("control:gizmo-captured-real-zone", snapshots is { Count: 1 }, $"snapshots={snapshots?.Count ?? 0}");
        client.settings.filter.SetAllow(Component, true);
        SharedActions.FlushGizmoTargets(snapshots);
        Check("control:gizmo-state-published", Sent.Count == 1, $"sent={Sent.Count} kind={(Sent.Count > 0 ? Sent[^1].Kind : "-")}");
        Sent.Clear();
        // Actual production Harmony classes only; omission is an explicit negative control for the missing hook.
        var patches = typeof(SharedActions).Assembly.GetTypes().Where(t => t.Namespace == "RimWorldCoop" && t.Name.Contains("Storage", StringComparison.Ordinal) && t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0).ToList();
        if (!omitHooks) foreach (var patch in patches) harmony.CreateClassProcessor(patch).Patch();
        Console.WriteLine($"CAPTURE productionStoragePatches={(omitHooks ? 0 : patches.Count)} omittedForNegativeControl={omitHooks}");
        using (SharedActions.StateWrite()) client.settings.filter.SetAllow(Component, false);
        client.settings.filter.SetAllow(Component, true);
        StorageSettingsSync.Flush();
        Check("capture:filter-edit-publishes-command", Sent.Count == 1, $"sent={Sent.Count} expected=1 clientAllows={client.settings.filter.Allows(Component)}");
        var authority = Stockpile(game, 41, 88);
        foreach (var command in Sent.ToArray()) SharedActions.Apply(command);
        Check("authority:captured-component-edit-applied", authority.settings.filter.Allows(Component),
            $"authorityAllows={authority.settings.filter.Allows(Component)} clientAllows={client.settings.filter.Allows(Component)} commands={Sent.Count}");
        ZoneSync.ResetForNewWorld();
        var authoritative = ZoneSync.Publish().Zones;
        Activate(game, client);
        if (authoritative is not null) foreach (var row in authoritative) ZoneSync.Apply(row);
        Check("readback:component-edit-survives-authoritative-frame", client.settings.filter.Allows(Component),
            $"clientAllows={client.settings.filter.Allows(Component)} expected=True rows={authoritative?.Count ?? 0}");
        SharedColony.Session.Leave(); Sent.Clear();
    }

    private static void CombinedAndBulkEdits(Game game)
    {
        var client = Stockpile(game, 71, 128);
        SharedColony.Session.Playing();
        RoundTrip("combined", () =>
        {
            for (var i = 0; i < 20; i++) { client.settings.filter.SetAllow(Component, i % 2 == 0); client.settings.filter.SetAllow(Spacer, i % 2 == 0); }
            client.settings.filter.SetAllow(Component, true);
            client.settings.filter.SetAllow(Rotten, false);
            client.settings.Priority = StoragePriority.Critical;
            client.settings.filter.AllowedHitPointsPercents = new FloatRange(.3f, .85f);
            client.settings.filter.AllowedQualityLevels = new QualityRange(QualityCategory.Normal, QualityCategory.Masterwork);
            client.settings.filter.AllowedMentalBreakChance = new FloatRange(.1f, .35f);
        }, z => z.settings.filter.Allows(Component) && !z.settings.filter.Allows(Spacer) && !z.settings.filter.Allows(Rotten)
                && z.settings.Priority == StoragePriority.Critical && z.settings.filter.AllowedHitPointsPercents == new FloatRange(.3f, .85f)
                && z.settings.filter.AllowedQualityLevels == new QualityRange(QualityCategory.Normal, QualityCategory.Masterwork)
                && z.settings.filter.AllowedMentalBreakChance == new FloatRange(.1f, .35f));
        RoundTrip("clear-all", () => client.settings.filter.SetDisallowAll(null, null),
            z => !z.settings.filter.Allows(Component) && !z.settings.filter.Allows(Spacer));
        RoundTrip("allow-all", () => client.settings.filter.SetAllowAll(null, includeNonStorable: true),
            z => z.settings.filter.Allows(Component) && z.settings.filter.Allows(Spacer));
        var paste = new StorageSettings(null);
        paste.filter.SetAllow(Spacer, true); paste.Priority = StoragePriority.Low;
        paste.filter.AllowedHitPointsPercents = new FloatRange(.2f, .4f);
        RoundTrip("copy-from-paste", () => client.settings.CopyFrom(paste),
            z => !z.settings.filter.Allows(Component) && z.settings.filter.Allows(Spacer) && z.settings.Priority == StoragePriority.Low
                && z.settings.filter.AllowedHitPointsPercents == new FloatRange(.2f, .4f));
        RoundTrip("priority-only", () => client.settings.Priority = StoragePriority.Important,
            z => z.settings.Priority == StoragePriority.Important);
        SharedColony.Session.Leave(); Sent.Clear();
        void RoundTrip(string name, Action edit, Func<Zone_Stockpile, bool> expected)
        {
            Activate(game, client); Sent.Clear(); edit();
            Check(name + ":native-local-outcome", expected(client), "native getters meet requested settings");
            StorageSettingsSync.Flush();
            Check(name + ":coalesced-one-command", Sent.Count == 1, $"sent={Sent.Count} expected=1");
            var commands = Sent.ToArray();
            var authority = Stockpile(game, 71, 128);
            var filter = authority.settings.filter; var cells = authority.cells;
            foreach (var command in commands) SharedActions.Apply(command);
            Check(name + ":authority-settings", expected(authority), $"priority={authority.settings.Priority} comp={authority.settings.filter.Allows(Component)} spacer={authority.settings.filter.Allows(Spacer)}");
            Check(name + ":live-filter-and-cells-preserved", ReferenceEquals(filter, authority.settings.filter) && ReferenceEquals(cells, authority.cells) && authority.CellCount == 169, $"sameFilter={ReferenceEquals(filter, authority.settings.filter)} sameCells={ReferenceEquals(cells, authority.cells)} cells={authority.CellCount}");
            StorageSettingsSync.Flush();
            Check(name + ":apply-does-not-echo", Sent.Count == commands.Length, $"sent={Sent.Count} original={commands.Length}");
            ZoneSync.ResetForNewWorld();
            var rows = ZoneSync.Publish().Zones;
            Activate(game, client);
            if (rows is not null) foreach (var row in rows) ZoneSync.Apply(row);
            Check(name + ":authoritative-readback", expected(client), $"rows={rows?.Count ?? 0}");
            StorageSettingsSync.Flush();
            Check(name + ":frame-does-not-echo", Sent.Count == commands.Length, $"sent={Sent.Count} original={commands.Length}");
        }
    }

    private static void PasteGizmoUsesOneChannel(Game game)
    {
        var client = Stockpile(game, 76, 138);
        Selector.SelectedObjects.Clear(); Selector.SelectedObjects.Add(client);
        SharedColony.Session.Playing(); Sent.Clear();
        var paste = new StorageSettings(null);
        paste.filter.SetAllow(Spacer, true); paste.Priority = StoragePriority.Critical;
        var before = SharedActions.CaptureGizmoTargets();
        client.settings.CopyFrom(paste);
        SharedActions.FlushGizmoTargets(before);
        StorageSettingsSync.Flush();
        Check("paste-gizmo:one-command-for-one-paste", Sent.Count == 1 && Sent[0].Kind == StorageSettingsSync.CommandKind,
            $"sent={Sent.Count} kinds={string.Join(',', Sent.Select(c => c.Kind))} expected=storage-settings");
        var authority = Stockpile(game, 76, 138);
        // Replay the dedicated command only. The duplicate whole-zone fragment needs the full haul graph;
        // it is already a failure above, and is not an excuse to stub Zone.ExposeData/PostRegister.
        foreach (var command in Sent.Where(c => c.Kind == StorageSettingsSync.CommandKind).ToArray()) SharedActions.Apply(command);
        Check("paste-gizmo:authority-settings", authority.settings.filter.Allows(Spacer) && !authority.settings.filter.Allows(Component)
              && authority.settings.Priority == StoragePriority.Critical,
            $"spacer={authority.settings.filter.Allows(Spacer)} component={authority.settings.filter.Allows(Component)} priority={authority.settings.Priority}");
        Activate(game, client); Sent.Clear();
        before = SharedActions.CaptureGizmoTargets();
        client.settings.filter.SetAllow(Component, true);
        client.label = "renamed alongside settings";
        SharedActions.FlushGizmoTargets(before);
        StorageSettingsSync.Flush();
        Check("paste-gizmo:mixed-nonsettings-change-keeps-generic-channel", Sent.Count(c => c.Kind == "thing-state") == 1
              && Sent.Count(c => c.Kind == StorageSettingsSync.CommandKind) == 1,
            $"sent={Sent.Count} kinds={string.Join(',', Sent.Select(c => c.Kind))} label={client.label}");
        SharedColony.Session.Leave(); Sent.Clear();
    }
    private static void InvalidStateIsAtomic(Game game)
    {
        var zone = Stockpile(game, 81, 148);
        using (SharedActions.StateWrite()) { zone.settings.filter.SetAllow(Component, true); zone.settings.Priority = StoragePriority.Normal; }
        var valid = StorageSettingsSync.Describe(zone.settings);
        var invalid = valid with { Allowed = "ComponentSpacer|MissingThingDef", Priority = (int)StoragePriority.Critical };
        var applied = StorageSettingsSync.Apply(zone.settings, invalid);
        Check("invalid:unknown-def-is-rejected-atomically", !applied && zone.settings.Priority == StoragePriority.Normal && zone.settings.filter.Allows(Component) && !zone.settings.filter.Allows(Spacer), $"applied={applied} priority={zone.settings.Priority} comp={zone.settings.filter.Allows(Component)} spacer={zone.settings.filter.Allows(Spacer)}");
        applied = StorageSettingsSync.Apply(zone.settings, valid with { HitPointsMin = float.NaN });
        Check("invalid:nonfinite-range-rejected", !applied && zone.settings.filter.AllowedHitPointsPercents == new FloatRange(0, 1), $"applied={applied} hp={zone.settings.filter.AllowedHitPointsPercents}");
        var badCommand = new GameCommand(1, 10, StorageSettingsSync.CommandKind, Encoding.UTF8.GetBytes("{"));
        var before = StorageSettingsSync.Rejected;
        SharedActions.Apply(badCommand);
        Check("invalid:malformed-command-rejected", StorageSettingsSync.Rejected == before + 1 && zone.settings.filter.Allows(Component), $"rejectedDelta={StorageSettingsSync.Rejected - before}");
        SharedColony.Session.Playing(); Sent.Clear();
        zone.settings.Priority = StoragePriority.Critical; StorageSettingsSync.Flush();
        if (Sent.Count == 1)
        {
            var command = Sent[0];
            using (SharedActions.StateWrite()) zone.settings.Priority = StoragePriority.Normal;
            foreach (var key in new[] { "Map", "Zone" })
            {
                var json = JsonNode.Parse(command.Payload)!;
                json[key] = 999999;
                before = StorageSettingsSync.Rejected;
                SharedActions.Apply(command with { Payload = Encoding.UTF8.GetBytes(json.ToJsonString()) });
                Check("invalid:wrong-" + key.ToLowerInvariant() + "-does-not-modify", StorageSettingsSync.Rejected == before + 1 && zone.settings.Priority == StoragePriority.Normal,
                    $"rejectedDelta={StorageSettingsSync.Rejected - before} priority={zone.settings.Priority}");
            }
        }
        else Check("invalid:misaddress-fixture-command-exists", false, $"sent={Sent.Count}");
        SharedColony.Session.Leave(); Sent.Clear();
    }

    private static void StateAndLifecycleGates(Game game)
    {
        var zone = Stockpile(game, 91, 168);
        SharedColony.Session.Playing(); Sent.Clear();
        using (SharedActions.StateWrite()) { zone.settings.filter.SetAllow(Component, true); zone.settings.Priority = StoragePriority.Critical; }
        StorageSettingsSync.Flush();
        Check("gate:state-write-not-captured", Sent.Count == 0, $"sent={Sent.Count}");
        SharedActions.Applying = true;
        try { zone.settings.filter.SetAllow(Component, false); } finally { SharedActions.Applying = false; }
        StorageSettingsSync.Flush();
        Check("gate:command-replay-not-captured", Sent.Count == 0, $"sent={Sent.Count}");
        zone.settings.filter.SetAllow(Component, true);
        ConnectionAvailable = false;
        StorageSettingsSync.Flush();
        SharedColony.Session.Leave();
        ConnectionAvailable = true; SharedColony.Session.Playing();
        StorageSettingsSync.Flush();
        Check("lifecycle:disconnect-and-reconnect-no-pending-leak", Sent.Count == 0, $"sent={Sent.Count}");
        zone.settings.filter.SetAllow(Component, false);
        SharedColony.Reset();
        SharedColony.Session.Playing();
        StorageSettingsSync.Flush();
        Check("lifecycle:session-reset-clears-pending-without-intermediate-flush", Sent.Count == 0, $"sent={Sent.Count} expected=0");
        Sent.Clear();
        zone.settings.filter.SetAllow(Component, true);
        StorageSettingsSync.ResetForNewWorld(); StorageSettingsSync.Flush();
        Check("lifecycle:world-reset-clears-pending", Sent.Count == 0, $"sent={Sent.Count}");
        SharedColony.Session.Leave();
    }

    private static void PendingEditSurvivesReadback(Game game)
    {
        // Production Update: AuthoritativeReplica.Update (ZoneSync.Apply) runs before storage Flush.
        // Recreate only those actual storage operations, without unrelated pawn/terrain/frame bootstrap.
        var authority = Stockpile(game, 61, 108);
        ZoneSync.ResetForNewWorld();
        var oldRow = ZoneSync.Publish().Zones![0];
        var client = Stockpile(game, 61, 108);
        SharedColony.Session.Playing(); Sent.Clear();
        client.settings.filter.SetAllow(Component, true);
        Check("pending:local-checkbox-now-allowed", client.settings.filter.Allows(Component), "clientAllows=True");
        ZoneSync.Apply(oldRow);
        StorageSettingsSync.Flush();
        Check("pending:one-command-after-old-frame", Sent.Count == 1, $"sent={Sent.Count}");
        Activate(game, authority);
        foreach (var command in Sent.ToArray()) SharedActions.Apply(command);
        Check("pending:queued-user-intent-survives-old-frame", authority.settings.filter.Allows(Component),
            $"authorityAllows={authority.settings.filter.Allows(Component)} expected=True clientAfterOldFrame={client.settings.filter.Allows(Component)}");
        SharedColony.Session.Leave(); Sent.Clear();
    }

    private static Zone_Stockpile Stockpile(Game game, int mapId, int zoneId)
    {
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map)); Set(map, "uniqueID", mapId);
        var manager = (ZoneManager)RuntimeHelpers.GetUninitializedObject(typeof(ZoneManager));
        Set(manager, "map", map); Set(manager, "allZones", new List<Zone>()); Set(map, "zoneManager", manager);
        var zone = new Zone_Stockpile { ID = zoneId, label = "storage 169" };
        Set(zone, "zoneManager", manager);
        zone.cells = (from x in Enumerable.Range(10, 13) from z in Enumerable.Range(10, 13) select new IntVec3(x, 0, z)).ToList();
        using (SharedActions.StateWrite())
        {
            zone.settings = new StorageSettings(zone);
            foreach (var def in zone.settings.filter.AllowedThingDefs.ToArray()) zone.settings.filter.SetAllow(def, false);
        }
        manager.AllZones.Add(zone); Activate(game, zone);
        return zone;
    }
    private static void Activate(Game game, Zone_Stockpile zone) { game.Maps.Clear(); game.Maps.Add(zone.Map); }
    private static void Check(string name, bool ok, string detail)
    {
        if (ok) Passed++; else Failed++;
        Console.WriteLine($"CHECK {(ok ? "PASS" : "FAIL")} {name} {detail}");
    }
    private static void Set(object obj, string field, object? value) => AccessTools.Field(obj.GetType(), field).SetValue(obj, value);
    private static bool CaptureLog(string text) { Logs.Add(text); return false; }
    private static bool GetSelector(ref Selector __result) { __result = Selector; return false; }
    private static bool Deliverable(ref bool __result) { __result = ConnectionAvailable; return false; }
    private static bool NotDevMode(ref bool __result) { __result = false; return false; }
    private static bool RecordSettingsNotification() { SettingsNotifications++; return false; }
    private static bool RecordCommand(string kind, byte[] payload, long sequence, ref Task __result)
    {
        Sent.Add(new GameCommand(sequence, 10, kind, payload)); __result = Task.CompletedTask; return false;
    }
}
