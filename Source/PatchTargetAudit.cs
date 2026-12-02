using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimWorldCoop;

/// <summary>Pins the IL body of the vanilla methods this mod's behaviour depends on, and says which ones moved.
///
/// <para><b>Why not a version check.</b> A game update can keep every signature we patch and still change what the
/// method does - 1.7.5014 to 1.7.5026 changed 52 members across 21 types, and a version string would have called that
/// "the same 1.7". ColonyTogether reached the same conclusion and hashes the IL of the methods it reflects into
/// (`0.53:L437439`); its own `ReviewedIlTable.Version` is the counter-example, still reading `1.7.4985_rev1269` two
/// releases later.</para>
///
/// <para><b>What this is not.</b> Not a gate: a mismatch logs one WARN and the mod keeps running, because a body
/// change is a question ("did this break our assumption?"), not a proven break. The table lives beside the mod so a
/// new game build can be re-pinned with `patch-targets-write` after the diff is read.</para>
/// </summary>
internal static class PatchTargetAudit
{
    /// <summary>Methods whose body we reason about. Not every patch target: Harmony will tell us when a *target* is
    /// missing, but only a body hash tells us when a target that still exists now behaves differently.</summary>
    private static readonly (string Label, Type Owner, string Name)[] Targets =
    [
        ("TickManager.DoSingleTick", typeof(TickManager), "DoSingleTick"),
        ("TickManager.TickManagerUpdate", typeof(TickManager), "TickManagerUpdate"),
        ("TickManager.DebugSetTicksGame", typeof(TickManager), "DebugSetTicksGame"),
        ("Pawn_JobTracker.StartJob", typeof(Pawn_JobTracker), "StartJob"),
        ("Pawn_JobTracker.EndCurrentJob", typeof(Pawn_JobTracker), "EndCurrentJob"),
        ("Pawn_JobTracker.JobTrackerTick", typeof(Pawn_JobTracker), "JobTrackerTick"),
        ("Pawn_WorkSettings.SetPriority", typeof(Pawn_WorkSettings), "SetPriority"),
        ("Pawn_WorkSettings.GetPriority", typeof(Pawn_WorkSettings), "GetPriority"),
        ("Pawn_WorkSettings.ExposeData", typeof(Pawn_WorkSettings), "ExposeData"),
        ("Pawn_WorkSettings.Notify_UseWorkPrioritiesChanged", typeof(Pawn_WorkSettings), "Notify_UseWorkPrioritiesChanged"),
        ("Designator.DesignateSingleCell", typeof(Designator), "DesignateSingleCell"),
        ("Designator.DesignateMultiCell", typeof(Designator), "DesignateMultiCell"),
        ("GenConstruct.PlaceBlueprintForBuild", typeof(GenConstruct), "PlaceBlueprintForBuild"),
        ("ScribeSaver.EnterNode", typeof(ScribeSaver), "EnterNode"),
        ("ScribeSaver.WriteElement", typeof(ScribeSaver), "WriteElement"),
        ("Thing.SpawnSetup", typeof(Thing), "SpawnSetup"),
        ("Thing.DeSpawn", typeof(Thing), "DeSpawn"),
        ("PawnGenerator.GeneratePawn", typeof(PawnGenerator), "GeneratePawn")
    ];

    private static readonly object Gate = new();
    private static Dictionary<string, string>? pinned;
    private static bool reported;

    internal static string FilePath
    {
        get
        {
            var mod = LoadedModManager.GetMod<RimWorldCoopMod>()?.Content?.RootDir;
            if (string.IsNullOrEmpty(mod)) return "";
            return Path.Combine(mod, "1.7", "patch-targets.sha256.json");
        }
    }

    /// <summary>Called once after patching. Reads the pinned table and logs every method whose body no longer matches.
    /// A missing table is not an error: it means this build has not been pinned yet, and the message says how.</summary>
    internal static void Verify()
    {
        lock (Gate)
        {
            if (reported) return;
            reported = true;
            try
            {
                var actual = Current();
                var path = FilePath;
                if (string.IsNullOrEmpty(path))
                {
                    Log.Warning("[RimWorldCoop] 补丁目标体检：找不到 mod 根目录，跳过");
                    return;
                }
                if (!File.Exists(path))
                {
                    Log.Message("[RimWorldCoop] 补丁目标体检：尚未固定（" + Targets.Length + " 个方法）；"
                        + "确认这版游戏行为无碍后执行 patch-targets-write 生成 " + path);
                    return;
                }
                var table = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                if (table is null) { Log.Warning("[RimWorldCoop] 补丁目标体检：表为空，跳过"); return; }
                var changed = new List<string>();
                var unknown = new List<string>();
                foreach (var pair in actual)
                {
                    if (!table.TryGetValue(pair.Key, out var expected)) { unknown.Add(pair.Key); continue; }
                    if (!string.Equals(expected, pair.Value, StringComparison.OrdinalIgnoreCase)) changed.Add(pair.Key);
                }
                if (changed.Count == 0 && unknown.Count == 0)
                {
                    Log.Message("[RimWorldCoop] 补丁目标体检：" + actual.Count + " 个方法体与固定表一致");
                    return;
                }
                if (changed.Count > 0)
                    Log.Warning("[RimWorldCoop] 补丁目标体检：以下方法体与固定表不同（游戏更新过？先看差异再决定是否重钉）："
                        + string.Join(", ", changed));
                if (unknown.Count > 0)
                    Log.Warning("[RimWorldCoop] 补丁目标体检：固定表里没有这些方法（新增目标？）：" + string.Join(", ", unknown));
            }
            catch (Exception error)
            {
                // A broken table must not take the server down; it is an audit, not a precondition.
                Log.Warning("[RimWorldCoop] 补丁目标体检失败：" + error.GetType().Name + ": " + error.Message);
            }
        }
    }

    /// <summary>The current hashes, computed from the loaded assembly. Unreadable bodies (dynamic, abstract) are
    /// reported as `unavailable` rather than silently skipped.</summary>
    private static Dictionary<string, string> Current()
    {
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (label, owner, name) in Targets)
        {
            try { rows[label] = Hash(owner, name); }
            catch (Exception error) { rows[label] = "error:" + error.GetType().Name; }
        }
        return rows;
    }

    /// <summary>Hashes every overload of the name, concatenated in a stable order.
    ///
    /// <para>Not `AccessTools.Method`: `PawnGenerator.GeneratePawn` has several overloads and that call throws
    /// `AmbiguousMatchException`, which the first run recorded as `error:AmbiguousM` - an audit that cannot read its
    /// own target is worse than no audit. Concatenating in parameter order also means *adding* an overload changes the
    /// hash, which is the correct signal: a new overload next to a patched name is worth looking at.</para></summary>
    private static string Hash(Type owner, string name)
    {
        var methods = owner
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance
                        | BindingFlags.DeclaredOnly)
            .Where(method => method.Name == name)
            .OrderBy(method => method.GetParameters().Length)
            .ThenBy(method => string.Join(",", method.GetParameters().Select(parameter => parameter.ParameterType.Name)),
                StringComparer.Ordinal)
            .ToArray();
        if (methods.Length == 0) return "missing";
        using var buffer = new MemoryStream();
        foreach (var method in methods)
        {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il is null || il.Length == 0) return "unavailable";
            buffer.Write(il, 0, il.Length);
        }
        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    /// <summary>Operator-facing report: every target, its hash, and whether it matches the pinned table.</summary>
    internal static string Report()
    {
        var actual = Current();
        Dictionary<string, string>? table = null;
        var path = FilePath;
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) table = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)); }
        catch (Exception) { }
        var text = new StringBuilder();
        text.Append("补丁目标体检 ").Append(actual.Count).Append(" 个方法");
        text.Append(table is null ? "（未固定）" : "（已固定 " + table.Count + " 条）");
        foreach (var pair in actual)
        {
            var state = table is null ? "未固定"
                : !table.TryGetValue(pair.Key, out var expected) ? "表内缺失"
                : string.Equals(expected, pair.Value, StringComparison.OrdinalIgnoreCase) ? "一致" : "**不一致**";
            text.Append(Environment.NewLine).Append("  ").Append(pair.Key.PadRight(48)).Append(state)
                .Append("  ").Append(pair.Value, 0, Math.Min(16, pair.Value.Length));
        }
        return text.ToString();
    }

    /// <summary>Re-pins the table from the running assembly. Only after the diff has been read: this is how a new game
    /// build becomes the new baseline, not a way to silence the warning.</summary>
    internal static string Write()
    {
        var path = FilePath;
        if (string.IsNullOrEmpty(path)) return "找不到 mod 根目录，无法写入固定表";
        var rows = Current();
        var json = JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json + Environment.NewLine, new UTF8Encoding(false));
        var missing = rows.Count(pair => pair.Value is "missing" or "unavailable" || pair.Value.StartsWith("error:", StringComparison.Ordinal));
        return "已写入 " + path + "（" + rows.Count + " 条" + (missing > 0 ? "，" + missing + " 条不可读" : "") + "）";
    }
}
