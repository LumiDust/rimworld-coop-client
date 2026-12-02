// Actual RimWorld 1.7 seams, source-linked production unchanged:
//   1) Pawn_WorkSettings.SetPriority -> PriorityCapturePatch -> wire -> SharedActions.Apply -> native getters
//   2) Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork (the vanilla outer call the work UI uses)
//      -> OrderCapturePatch + PrioritizedOrderCapturePatch -> wire envelope -> SharedActions.ApplyOrder
//      -> what the authority actually asks vanilla to do (tag / queueing / giver / priorityWork).
// No production behavior is copied. Every environment seam is printed in BOUNDARIES.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorldCoop;
using RimWorldCoop.Networking;
using RimWorldCoop.Simulation;
using Verse;
using Verse.AI;

internal static class Program
{
    private const string GameDir = "C:/SteamLibrary/steamapps/common/RimWorld";
    private static readonly List<string> Logs = [];
    private static readonly List<GameCommand> Sent = [];
    private static readonly List<Pawn> EmptyUnspawned = [];
    private static readonly List<(Job Job, JobTag? Tag, bool Queueing)> AuthorityTakes = [];
    private static bool ConnectionAvailable = true;
    private static int Passed, Failed, LogTotal, printed;
    private static WorkTypeDef Construction = null!, Mining = null!;
    private static ThingDef Human = null!;
    private static JobDef MineJob = null!;
    private static WorkGiverDef MineGiver = null!;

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
        var harmony = new Harmony("rimworld-coop.work.runtime.tests");
        var game = Bootstrap(harmony);
        var expectFix = args.Contains("--expect-fix");
        var omitHook = args.Contains("--without-priority-hook");
        Console.WriteLine($"RUNTIME game={typeof(Pawn_WorkSettings).Assembly.Location} version={File.ReadAllText(GameDir + "/Version.txt").Trim()}");
        Console.WriteLine("RUNTIME production=Source/*.cs + Networking/*.cs + Simulation/*.cs (unchanged source-linked)");
        Console.WriteLine("BOUNDARIES transport=recorder canDeliver=fixture disabledWorkTypes=finite-empty-cache map=finite-pawn-list unspawned=empty graphics=not-started ui=SetPriority-and-outer-order-called-directly authority-vanilla-body=recorder-stub");
        // Production installer path, not a harness copy: the same private Try(harness, name, type) PatchInstaller uses.
        InstallPatch(harmony, "priority", typeof(PriorityCapturePatch), install: !omitHook);
        InstallPatch(harmony, "order", typeof(OrderCapturePatch), install: true);
        InstallPatch(harmony, "order-priority-context", typeof(PrioritizedOrderCapturePatch), install: true);
        Console.WriteLine($"CAPTURE priorityHookInstalled={!omitHook} orderHook=installed status={string.Join(',', PatchInstaller.Status.Select(kv => kv.Key + "=" + kv.Value))}");
        Check("install:order-priority-context-registered-and-bound",
            PatchInstaller.Status.TryGetValue("order-priority-context", out var bound) && bound,
            $"status={PatchInstaller.Status.GetValueOrDefault("order-priority-context")} target={nameof(Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork)}");
        Check("install:order-hook-bound", PatchInstaller.Status.GetValueOrDefault("order"), $"status={PatchInstaller.Status.GetValueOrDefault("order")}");
        Check("install:priority-hook-state", PatchInstaller.Status.GetValueOrDefault("priority") == !omitHook, $"status={PatchInstaller.Status.GetValueOrDefault("priority")} installed={!omitHook}");
        var client = PawnFixture(876);
        var authority = PawnFixture(876);
        var unrelated = PawnFixture(877);
        SharedColony.Session.Playing();
        Check("capture:actual-player-gate-open", SharedActions.PlayerActing, SharedActions.GateDescription());
        PriorityProbe(game, client, authority, unrelated);
        FlushLogs("after-priority");
        OrderedJobProbe(game, client, authority);
        FlushLogs("after-order");
        GateProbe(game, client);
        FlushLogs("after-gates");
        if (expectFix) ContractProbe(game, client, authority);
        var productionErrors = Logs.Where(line => !IsEngineInitNoise(line)).ToList();
        Console.WriteLine($"BOUNDARY engineInitLogLines={Logs.Count - productionErrors.Count} productionLogLines={productionErrors.Count}");
        Check("runtime:no-production-log-lines", productionErrors.Count == 0, string.Join(" | ", productionErrors.Take(3)));
        Console.WriteLine($"SUMMARY passed={Passed} failed={Failed} elapsedMs={clock.ElapsedMilliseconds} expectFix={expectFix}");
        Console.WriteLine(Failed == 0 ? "RESULT PASS" : "RESULT FAIL");
        Console.WriteLine("LIMITATION this seam does not reproduce the reported idle symptom and does not run actual job scanning, pathfinding, target availability, work UI drawing, transport delivery or authoritative frame readback.");
        return Failed == 0 ? 0 : 1;
    }

    private static void PriorityProbe(Game game, Pawn client, Pawn authority, Pawn unrelated)
    {
        foreach (var requested in new[] { 1, 0, 4, 2 })
        {
            Activate(game, client); Sent.Clear();
            var before = client.workSettings.GetPriority(Construction);
            client.workSettings.SetPriority(Construction, requested);
            Check($"priority-{requested}:captured-once", Sent.Count == 1 && Sent[0].Kind == CommandCodec.Priority, $"sent={Sent.Count} kind={Sent.LastOrDefault()?.Kind}");
            Check($"priority-{requested}:local-write-lands-immediately", client.workSettings.GetPriority(Construction) == requested,
                $"before={before} local={client.workSettings.GetPriority(Construction)} requested={requested}");
            var decoded = Sent.Count == 1 && CommandCodec.TryDecodePriority(Sent[0].Payload, out var id, out var def, out var priority) && id == 876 && def == "Construction" && priority == requested;
            Check($"priority-{requested}:wire-preserves-intent", decoded, $"requested={requested}");
            Activate(game, authority, unrelated);
            var otherBefore = unrelated.workSettings.GetPriority(Construction);
            foreach (var command in Sent.ToArray()) SharedActions.Apply(command);
            Check($"priority-{requested}:authority-native-getter", authority.workSettings.GetPriority(Construction) == requested, $"actual={authority.workSettings.GetPriority(Construction)} expected={requested}");
            Check($"priority-{requested}:other-pawn-untouched", unrelated.workSettings.GetPriority(Construction) == otherBefore, $"actual={unrelated.workSettings.GetPriority(Construction)}");
            Check($"priority-{requested}:replay-does-not-echo", Sent.Count == 1, $"sent={Sent.Count}");
            var constructionListed = authority.workSettings.WorkGiversInOrderNormal.Any(w => w.def.workType == Construction);
            Check($"priority-{requested}:native-workgiver-cache-gate", constructionListed == (requested > 0), $"listed={constructionListed} requested={requested}");
        }
    }

    /// <summary>
    /// The ordered-work seam the work UI uses: vanilla <c>TryTakeOrderedJobPrioritizedWork</c>
    /// (Assembly-CSharp:256796-256808) calls <c>TryTakeOrderedJob(job, giver.def.tagToGive)</c>, then sets
    /// <c>job.workGiverDef</c> and, when the giver has <c>prioritizeSustains</c>, <c>pawn.mindState.priorityWork.Set</c>.
    /// The UI assigns <c>job.workGiverDef</c> before the call (Assembly-CSharp:659062), so the captured XML carries it.
    /// </summary>
    private static void OrderedJobProbe(Game game, Pawn client, Pawn authority)
    {
        var cell = new IntVec3(100, 0, 100);
        SharedColony.Session.Playing();
        Activate(game, client); Sent.Clear(); AuthorityTakes.Clear();
        var job = new Job(MineJob) { targetA = new LocalTargetInfo(cell), workGiverDef = MineGiver };
        var took = client.jobs.TryTakeOrderedJobPrioritizedWork(job, MineGiver.Worker, cell);
        Check("order:outer-call-succeeds", took, $"took={took}");
        Check("order:captured-once", Sent.Count == 1 && Sent[0].Kind == CommandCodec.Order, $"sent={Sent.Count} kind={Sent.LastOrDefault()?.Kind}");
        var xml = "";
        string? orderContext = null;
        if (Sent.Count == 1 && CommandCodec.TryDecodeOrder(Sent[0].Payload, out var id, out var body, out var decoded))
        {
            xml = id == 876 ? body : "";
            orderContext = decoded;
        }
        Check("order:xml-carries-workgiverdef", xml.Contains("<workGiverDef>Mine</workGiverDef>"), $"xmlHasGiver={xml.Contains("<workGiverDef>")}");
        Check("order:context-carries-giver-and-cell", orderContext is not null && orderContext.Contains(";Mine;100;100"),
            $"context={orderContext}");
        Check("order:origin-keeps-sustained-priority-context", client.mindState.priorityWork.IsPrioritized
              && ReferenceEquals(client.mindState.priorityWork.WorkGiver, MineGiver) && client.mindState.priorityWork.Cell == cell,
            $"isPrioritized={client.mindState.priorityWork.IsPrioritized} giver={client.mindState.priorityWork.WorkGiver?.defName} cell={client.mindState.priorityWork.Cell}");
        Check("order:origin-job-keeps-giver", ReferenceEquals(job.workGiverDef, MineGiver), $"giver={job.workGiverDef?.defName}");
        var capturedOrder = Sent.ToArray();
        // Positive control for the same assertion: the vanilla outer call is what sets the context, and it does so on
        // this fixture. Without this, a red below could be blamed on the fixture instead of on ApplyOrder's replay.
        var control = PawnFixture(878);
        var controlJob = new Job(MineJob) { targetA = new LocalTargetInfo(cell), workGiverDef = MineGiver };
        Activate(game, control); Sent.Clear();
        control.jobs.TryTakeOrderedJobPrioritizedWork(controlJob, MineGiver.Worker, cell);
        Check("control:vanilla-outer-call-sets-sustained-context", control.mindState.priorityWork.IsPrioritized
              && ReferenceEquals(control.mindState.priorityWork.WorkGiver, MineGiver) && control.mindState.priorityWork.Cell == cell,
            $"isPrioritized={control.mindState.priorityWork.IsPrioritized} giver={control.mindState.priorityWork.WorkGiver?.defName}");
        Sent.Clear();
        Activate(game, authority); AuthorityTakes.Clear();
        ApplyCommands(capturedOrder, "order:authority-apply");
        Check("order:authority-takes-the-job", AuthorityTakes.Count == 1, $"takes={AuthorityTakes.Count}");
        Check("order:authority-replay-tag", AuthorityTakes.Count == 1 && AuthorityTakes[0].Tag == MineGiver.tagToGive,
            $"actual={AuthorityTakes.FirstOrDefault().Tag} expected={MineGiver.tagToGive}");
        Check("order:authority-keeps-sustained-priority-context", authority.mindState.priorityWork.IsPrioritized
              && ReferenceEquals(authority.mindState.priorityWork.WorkGiver, MineGiver) && authority.mindState.priorityWork.Cell == cell,
            $"isPrioritized={authority.mindState.priorityWork.IsPrioritized} giver={authority.mindState.priorityWork.WorkGiver?.defName} cell={authority.mindState.priorityWork.Cell}");
        Check("order:authority-job-keeps-giver", AuthorityTakes.Count == 1 && ReferenceEquals(AuthorityTakes[0].Job.workGiverDef, MineGiver),
            $"giver={AuthorityTakes.FirstOrDefault().Job?.workGiverDef?.defName}");
        Check("order:replay-does-not-echo", Sent.Count == 0, $"sent={Sent.Count}");
    }

    private static void GateProbe(Game game, Pawn client)
    {
        Activate(game, client); Sent.Clear();
        using (SharedActions.StateWrite()) client.workSettings.SetPriority(Mining, 1);
        Check("gate:state-write-is-native-without-capture", Sent.Count == 0 && client.workSettings.GetPriority(Mining) == 1, $"sent={Sent.Count} priority={client.workSettings.GetPriority(Mining)}");
        ConnectionAvailable = false;
        client.workSettings.SetPriority(Mining, 2);
        // With the local write no longer cancelled, a refused transport leaves the click visible on this peer only.
        // That is a deliberate display trade-off, and this check pins it rather than hiding it.
        Check("gate:no-connection-local-write-no-command", Sent.Count == 0 && client.workSettings.GetPriority(Mining) == 2, $"sent={Sent.Count} priority={client.workSettings.GetPriority(Mining)}");
        ConnectionAvailable = true; SharedColony.Session.Leave();
        client.workSettings.SetPriority(Mining, 4);
        Check("gate:offline-local-write-no-command", Sent.Count == 0 && client.workSettings.GetPriority(Mining) == 4, $"sent={Sent.Count} priority={client.workSettings.GetPriority(Mining)}");
    }

    /// <summary>
    /// Contract for the landed order envelope (run with <c>--expect-fix</c>):
    /// <c>OrderCommand(pawnId, jobXml, sequence, context?)</c> / <c>TryDecodeOrder(..., out context)</c>,
    /// context = <c>tag;queue;giver;cellX;cellZ</c> with -1 for unknown, two-segment payloads still accepted,
    /// <c>ApplyOrder</c> restoring tag/queueing/giver/priorityWork, and the installer exposing
    /// "order-priority-context".
    /// </summary>
    private static void ContractProbe(Game game, Pawn client, Pawn authority)
    {
        Console.WriteLine("CONTRACT expectFix=true");
        var cell = new IntVec3(100, 0, 100);
        var xml = "<job/>";
        // 1) Every real JobTag, both queueing states, through the production codec.
        var tagFailures = new List<string>();
        foreach (var tag in Enum.GetValues<JobTag>())
            foreach (var queueing in new[] { false, true })
            {
                SharedActions.BeginPrioritizedOrder(null, IntVec3.Invalid);
                var context = SharedActions.CaptureOrderContext(tag, queueing);
                var command = CommandCodec.OrderCommand(876, xml, 7, context);
                var ok = CommandCodec.TryDecodeOrder(command.Payload, out var pawnId, out var jobXml, out var back)
                         && pawnId == 876 && jobXml == xml && back == context
                         && context == $"{(int)tag};{(queueing ? 1 : 0)};;-1;-1";
                if (!ok) tagFailures.Add($"{tag}/{queueing}");
            }
        Check("contract:tag-and-queue-roundtrip", tagFailures.Count == 0,
            $"tags={Enum.GetValues<JobTag>().Length} failed={string.Join(',', tagFailures)}");
        // 2) Real giver with prioritizeSustains: the authority must end with the same (giver, cell) context.
        SharedColony.Session.Playing();
        Activate(game, client); Sent.Clear(); AuthorityTakes.Clear();
        var prioritized = new Job(MineJob) { targetA = new LocalTargetInfo(cell), workGiverDef = MineGiver };
        client.jobs.TryTakeOrderedJobPrioritizedWork(prioritized, MineGiver.Worker, cell);
        var prioritizedOrder = Sent.ToArray(); Sent.Clear();
        Activate(game, authority); AuthorityTakes.Clear();
        ApplyCommands(prioritizedOrder, "contract:authority-apply");
        Check("contract:authority-restores-prioritized-context", authority.mindState.priorityWork.IsPrioritized
              && ReferenceEquals(authority.mindState.priorityWork.WorkGiver, MineGiver) && authority.mindState.priorityWork.Cell == cell,
            $"isPrioritized={authority.mindState.priorityWork.IsPrioritized} giver={authority.mindState.priorityWork.WorkGiver?.defName} cell={authority.mindState.priorityWork.Cell}");
        Check("contract:authority-restores-workgiverdef", AuthorityTakes.Count == 1 && ReferenceEquals(AuthorityTakes[0].Job.workGiverDef, MineGiver),
            $"giver={AuthorityTakes.FirstOrDefault().Job?.workGiverDef?.defName}");
        // 3) Shift-click queue: the real capture must carry tag+queueing and the replay must forward both.
        var queueClient = PawnFixture(880);
        Activate(game, queueClient); Sent.Clear();
        queueClient.jobs.TryTakeOrderedJob(new Job(MineJob) { targetA = new LocalTargetInfo(cell) }, JobTag.Fieldwork, requestQueueing: true);
        var queueContext = Sent.Count == 1 && CommandCodec.TryDecodeOrder(Sent[0].Payload, out _, out _, out var qctx) ? qctx : null;
        Check("contract:capture-keeps-tag-and-queueing", queueContext == $"{(int)JobTag.Fieldwork};1;;-1;-1", $"context={queueContext}");
        var queued = Sent.ToArray(); Sent.Clear();
        var queueAuthority = PawnFixture(880);
        Activate(game, queueAuthority); AuthorityTakes.Clear();
        ApplyCommands(queued, "contract:queue-apply");
        Check("contract:apply-forwards-tag-and-queueing", AuthorityTakes.Count == 1
              && AuthorityTakes[0].Tag == JobTag.Fieldwork && AuthorityTakes[0].Queueing,
            $"takes={AuthorityTakes.Count} tag={AuthorityTakes.FirstOrDefault().Tag} queueing={AuthorityTakes.FirstOrDefault().Queueing}");
        // 4) A payload from a build without the envelope (two segments) must still decode and default to Misc.
        var legacyXml = CommandCodec.TryDecodeOrder(capturedOrderXml(prioritizedOrder), out _, out var lx, out _) ? lx : "";
        var legacy = Encoding.UTF8.GetBytes($"876|{Convert.ToBase64String(Encoding.UTF8.GetBytes(legacyXml))}");
        var legacyOk = CommandCodec.TryDecodeOrder(legacy, out var legacyPawn, out var legacyJob, out var legacyContext)
                       && legacyPawn == 876 && legacyJob == legacyXml && legacyContext is null;
        Check("contract:legacy-two-segment-decodes", legacyOk, $"ok={legacyOk} context={legacyContext}");
        var legacyAuthority = PawnFixture(876);
        Activate(game, legacyAuthority); AuthorityTakes.Clear();
        ApplyCommands([new GameCommand(9, 10, CommandCodec.Order, legacy)], "contract:legacy-apply");
        Check("contract:legacy-defaults-to-misc", AuthorityTakes.Count == 1 && AuthorityTakes[0].Tag == JobTag.Misc && !AuthorityTakes[0].Queueing
              && !legacyAuthority.mindState.priorityWork.IsPrioritized,
            $"tag={AuthorityTakes.FirstOrDefault().Tag} queueing={AuthorityTakes.FirstOrDefault().Queueing} prioritized={legacyAuthority.mindState.priorityWork.IsPrioritized}");
        // 5) Installer registration (name + type) and the portal command surface.
        // Portal lives in the server repo since the 2026-12-02 split, so this half is only checkable from a checkout that
        // has both trees side by side. Saying so beats either failing on a missing file or silently passing.
        if (File.Exists(Path.Combine(RepoRoot(), "Portal", "AdminPage.cs")))
        {
            var missingNames = new[] { "\"job-report\"", "\"pawn-report\"", "\"pawn-report-again\"", "\"construct-report\"" }
                .Where(n => !SourceContains("Portal/AdminPage.cs", n)).ToList();
            Check("contract:portal-exposes-job-commands", missingNames.Count == 0, $"missing={string.Join(',', missingNames)}");
        }
        else Console.WriteLine("LIMITATION contract:portal-exposes-job-commands 跳过：Portal 在服务端仓库");
        var reportFields = new[] { "EverWork", "useWorkPriorities", "priorityWork" }
            .Where(n => !SourceContains("Source/PortalCommands.cs", n) && !SourceContains("Source/WorkAvailabilityProbe.cs", n)).ToList();
        Check("contract:job-report-work-context-fields", reportFields.Count == 0, $"missing={string.Join(',', reportFields)}");
        var installerWired = SourceContains("Source/PatchInstaller.cs", "\"order-priority-context\"")
                             && SourceContains("Source/PatchInstaller.cs", "typeof(PrioritizedOrderCapturePatch)");
        Check("contract:installer-source-registers-order-priority-context", installerWired, $"wired={installerWired}");
        // Join audit: the numbers a "joined and things were missing" report needs. Measured through the pure path,
        // because `Observe` deliberately logs and the seam guard below asserts production code stays quiet here.
        var routine = JoinCatchUpAudit.Measure(7, 1000, 100, 160, 1200, created: 12, removed: 3, worldObjects: 4);
        var routineText = JoinCatchUpAudit.Describe(routine);
        Check("contract:join-audit-records",
            routine.TickSpan == 60 && routine.IdSpan == 200 && routine.Total == 19 && !routine.OverThreshold
            && routineText.Contains("peer 7") && routineText.Contains("正常"),
            $"tick={routine.TickSpan} id={routine.IdSpan} total={routine.Total} over={routine.OverThreshold}");
        var flood = JoinCatchUpAudit.Measure(8, 1000, 100, 20000, 9000, created: 900, removed: 400, worldObjects: 50);
        var floodText = JoinCatchUpAudit.Describe(flood);
        Check("contract:join-audit-warns",
            flood.OverThreshold && flood.Verdict == "超阈" && floodText.Contains("超阈")
            && floodText.Contains("合计 1350"),
            $"total={flood.Total} tickSpan={flood.TickSpan} text={floodText}");
        return;
        static byte[] capturedOrderXml(GameCommand[] commands) => commands.Length == 1 ? commands[0].Payload : [];
    }

    private static string RepoRoot()
    {
        for (var dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
            if (File.Exists(Path.Combine(dir, "Source", "SharedActions.cs"))) return dir;
        throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
    }
    private static bool SourceContains(string relative, string needle) =>
        File.ReadAllText(Path.Combine(RepoRoot(), relative)).Contains(needle, StringComparison.Ordinal);

    private static Game Bootstrap(Harmony harmony)
    {
        foreach (var name in new[] { "Message", "Warning", "Error" })
            foreach (var method in typeof(Log).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string)))
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(Program), nameof(CaptureLog)));
        Patch(AccessTools.PropertyGetter(typeof(RoomConnection), nameof(RoomConnection.CanDeliver)), nameof(Deliverable));
        Patch(AccessTools.Method(typeof(RoomConnection), nameof(RoomConnection.SendCommand)), nameof(RecordCommand));
        Patch(AccessTools.PropertyGetter(typeof(Prefs), nameof(Prefs.DevMode)), nameof(NotDevMode));
        Patch(AccessTools.PropertyGetter(typeof(MapPawns), nameof(MapPawns.AllPawnsUnspawned)), nameof(NoUnspawned));
        // Authority-side vanilla body recorder: ApplyOrder must be judged by what it asks vanilla to do.
        // Priority.Last keeps it behind OrderCapturePatch, so the player path is still production's own prefix.
        harmony.Patch(AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob)),
            prefix: new HarmonyMethod(typeof(Program), nameof(RecordAuthorityTakeOrderedJob)) { priority = Priority.Last });
        var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
        Set(game, "maps", new List<Map>()); Set(game, "components", new List<GameComponent>());
        game.playSettings = new PlaySettings { useWorkPriorities = true };
        game.tickManager = new TickManager();
        game.uniqueIDsManager = new UniqueIDsManager();
        Current.Game = game;
        Construction = new WorkTypeDef { defName = "Construction", label = "construction", gerundLabel = "constructing", naturalPriority = 90 };
        Mining = new WorkTypeDef { defName = "Mining", label = "mining", gerundLabel = "mining", naturalPriority = 80 };
        DefDatabase<WorkTypeDef>.Add(Construction); DefDatabase<WorkTypeDef>.Add(Mining);
        Construction.workGiversByPriority.Add(new WorkGiverDef { defName = "ConstructFinishFrames", workType = Construction, giverClass = typeof(WorkGiver_ConstructFinishFrames) });
        MineJob = new JobDef { defName = "Mine", driverClass = typeof(JobDriver_Mine) };
        DefDatabase<JobDef>.Add(MineJob);
        MineGiver = new WorkGiverDef
        {
            defName = "Mine", workType = Mining, giverClass = typeof(WorkGiver_Miner),
            prioritizeSustains = true, tagToGive = JobTag.MiscWork, verb = "mine", gerund = "mining",
        };
        DefDatabase<WorkGiverDef>.Add(MineGiver);
        Mining.workGiversByPriority.Add(MineGiver);
        Human = new ThingDef { defName = "Human", label = "human", thingClass = typeof(Pawn), race = new RaceProperties { intelligence = Intelligence.Humanlike } };
        return game;
        void Patch(MethodInfo method, string prefix) => harmony.Patch(method, prefix: new HarmonyMethod(typeof(Program), prefix));
    }

    /// <summary>Runs PatchInstaller's own private <c>Try</c>, so <c>Status</c> is populated by production code,
    /// not by a harness-side Harmony call. A name the installer does not know would never reach here.</summary>
    private static void InstallPatch(Harmony harmony, string name, Type patchClass, bool install)
    {
        if (!install) { return; }
        var tryMethod = typeof(PatchInstaller).GetMethod("Try", BindingFlags.NonPublic | BindingFlags.Static)
                        ?? throw new InvalidOperationException("PatchInstaller.Try not found");
        tryMethod.Invoke(null, [harmony, name, patchClass]);
    }

    private static Pawn PawnFixture(int id)
    {
        // Uninitialised on purpose: `new Pawn()` starts Waylith graphic/UI resources on a non-main thread.
        var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        pawn.thingIDNumber = id;
        pawn.def = Human;
        var health = (Pawn_HealthTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_HealthTracker));
        Set(health, "healthState", PawnHealthState.Mobile);
        pawn.health = health;
        var jobs = new Pawn_JobTracker(pawn);
        Set(jobs, "jobQueue", new JobQueue()); pawn.jobs = jobs;
        var mind = (Pawn_MindState)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_MindState));
        Set(mind, "pawn", pawn);
        var priorityWork = new PriorityWork(pawn);
        Set(mind, "priorityWork", priorityWork); pawn.mindState = mind;
        // Fixture state, not a replacement for SetPriority/GetPriority: a real pawn's disability cache is
        // normally filled from backstory/health/genes/quests.
        Set(pawn, "cachedDisabledWorkTypes", new List<WorkTypeDef>());
        Set(pawn, "cachedDisabledWorkTypesPermanent", new List<WorkTypeDef>());
        pawn.workSettings = new Pawn_WorkSettings(pawn);
        Set(pawn.workSettings, "priorities", new DefMap<WorkTypeDef, int>());
        using (SharedActions.StateWrite())
        {
            pawn.workSettings.SetPriority(Construction, 3);
            pawn.workSettings.SetPriority(Mining, 3);
        }
        return pawn;
    }
    private static void Activate(Game game, params Pawn[] pawns)
    {
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map)); Set(map, "uniqueID", 42);
        var mapPawns = new MapPawns(map); Set(mapPawns, "pawnsSpawned", pawns.ToList()); Set(map, "mapPawns", mapPawns);
        game.Maps.Clear(); game.Maps.Add(map);
    }
    /// <summary>Production <c>SharedActions.Apply</c> must not throw for a command the wire produced. A throw here is a
    /// real defect, not a fixture problem, so it is reported as a failed check instead of aborting every later check.</summary>
    private static bool ApplyCommands(IReadOnlyList<GameCommand> commands, string label)
    {
        try
        {
            foreach (var command in commands) SharedActions.Apply(command);
            return true;
        }
        catch (Exception error)
        {
            Check(label + "-did-not-throw", false, error.GetType().Name + ": " + error.Message
                + " at " + (error.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("RimWorldCoop."))?.Trim() ?? "?"));
            return false;
        }
    }
    private static void Check(string name, bool ok, string detail)
    {
        if (ok) Passed++; else Failed++;
        Console.WriteLine($"CHECK {(ok ? "PASS" : "FAIL")} {name} {detail}");
    }
    private static void FlushLogs(string phase)
    {
        for (; printed < Logs.Count; printed++) Console.WriteLine($"GAME {phase} {Logs[printed]}");
    }
    /// <summary>Waylith's display stack is not started in this process; constructing defs/workers makes the engine ask
    /// for textures anyway. Those lines are a harness environment artifact, not production behaviour.</summary>
    private static bool IsEngineInitNoise(string line) =>
        line.Contains("Used UnityData before") || line.StartsWith("Tried to get a resource", StringComparison.Ordinal)
        || line.StartsWith("Tried to get a material", StringComparison.Ordinal) || line.StartsWith("Attempted to load a graphic", StringComparison.Ordinal)
        || line.StartsWith("Tried to create a texture", StringComparison.Ordinal) || line.StartsWith("Tried to create a material", StringComparison.Ordinal);
    private static void Set(object obj, string field, object? value) => AccessTools.Field(obj.GetType(), field).SetValue(obj, value);
    private static bool CaptureLog(string text) { Logs.Add(text); LogTotal++; return false; }
    private static bool Deliverable(ref bool __result) { __result = ConnectionAvailable; return false; }
    private static bool NotDevMode(ref bool __result) { __result = false; return false; }
    private static bool NoUnspawned(ref List<Pawn> __result) { __result = EmptyUnspawned; return false; }
    private static bool RecordCommand(string kind, byte[] payload, long sequence, ref Task __result)
    {
        Sent.Add(new GameCommand(sequence, 10, kind, payload)); __result = Task.CompletedTask; return false;
    }
    private static bool RecordAuthorityTakeOrderedJob(Job job, JobTag? tag, bool requestQueueing, ref bool __result)
    {
        if (!SharedActions.Applying) return true;
        AuthorityTakes.Add((job, tag, requestQueueing)); __result = true; return false;
    }
}
