using System.Globalization;
using System.Text;

namespace RimWorldCoop;

/// <summary>How much the world moved between a peer's baseline and the moment it could receive frames.
///
/// <para><b>Why count instead of freeze.</b> The reference implementation freezes the simulation while a client
/// loads and asserts nothing changed (`JoinHold`, ColonyTogether 0.53 L157426/157476). Freezing makes every existing
/// player wait for the newcomer, which is the wrong trade for a server people join while playing. We keep simulating
/// and replay the gap (`FrameCatchUp`), so the useful question is not "did anything change" but "how much": a gap of
/// 30 things is routine, a gap of 5 000 is a symptom - and today both look identical in the log.</para>
///
/// <para><b>What is measured.</b> Tick span (how long the peer was loading), id span (how many object ids were
/// allocated meanwhile), and the three one-shot channels that must be replayed: created, removed and world-object
/// creations. A large id span with few replayed objects means ids were burned by something invisible; a large created
/// count means the peer really did miss that much.</para>
/// </summary>
internal static class JoinCatchUpAudit
{
    /// <summary>Above this many replayed objects a join is worth a warning in the log.</summary>
    internal const int TotalThreshold = 1000;

    /// <summary>Above this many ticks (60 s at 60 tick/s) the baseline took long enough to look like a stall.</summary>
    internal const int TickSpanThreshold = 3600;

    private const int Keep = 32;

    internal sealed record Sample(long PeerId, int FromTick, int ToTick, int TickSpan, int IdSpan,
        int Created, int Removed, int WorldObjects, bool OverThreshold, string AtUtc)
    {
        internal int Total => Created + Removed + WorldObjects;
        internal string Verdict => OverThreshold ? "超阈" : "正常";
    }

    private static readonly Queue<Sample> Recent = new();
    private static readonly object Gate = new();

    internal static void Reset()
    {
        lock (Gate) Recent.Clear();
    }

    /// <summary>Pure measurement: no logging, no queue. Split out so the contract probe can check the numbers without
    /// tripping the "production code logs nothing in a headless seam" guard, which exists for a reason - every line
    /// here lands in a log that already carries 40 000 lines per session.</summary>
    internal static Sample Measure(long peerId, int fromThingId, int fromTick, int currentTick, int highestThingId,
        int created, int removed, int worldObjects)
    {
        var tickSpan = Math.Max(0, currentTick - fromTick);
        // `highestThingId` is the highest replayed creation, not the allocator's counter: `GetNextThingID()` consumes
        // an id, so asking it here would itself desync the room. Documented as a lower bound in the summary.
        var idSpan = highestThingId > 0 && fromThingId > 0 ? Math.Max(0, highestThingId - fromThingId) : 0;
        var total = created + removed + worldObjects;
        var over = total > TotalThreshold || tickSpan > TickSpanThreshold;
        return new Sample(peerId, fromTick, currentTick, tickSpan, idSpan, created, removed, worldObjects, over,
            DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
    }

    /// <summary>Records one join's replay size and returns the sample. Called from the frame builder, where the three
    /// lists already exist - so the numbers cannot disagree with what was actually sent.</summary>
    internal static Sample Observe(long peerId, int fromThingId, int fromTick, int currentTick, int highestThingId,
        int created, int removed, int worldObjects)
    {
        var sample = Measure(peerId, fromThingId, fromTick, currentTick, highestThingId, created, removed, worldObjects);
        lock (Gate)
        {
            Recent.Enqueue(sample);
            while (Recent.Count > Keep) Recent.Dequeue();
        }
        Verse.Log.Message("[RimWorldCoop headless] " + Describe(sample));
        if (sample.OverThreshold)
            Verse.Log.Warning("[RimWorldCoop headless] 本次加入的间隙补发超过阈值（合计 " + sample.Total + " > " + TotalThreshold
                + " 或 tick 跨度 " + sample.TickSpan + " > " + TickSpanThreshold + "）：进服后若缺物件/建筑，先查这一段；"
                + "基线耗时和带宽见同一次 WorldReady 日志");
        return sample;
    }

    /// <summary>One line, the same text the log carries. Pure, so a test can assert the wording without logging.</summary>
    internal static string Describe(Sample sample) =>
        "加入补发 peer " + sample.PeerId + "：tick 跨度 " + sample.TickSpan
        + "（" + sample.FromTick + "→" + sample.ToTick + "）、id 跨度 " + sample.IdSpan + "（下限）、新建 "
        + sample.Created + "、销毁 " + sample.Removed + "、世界物件 " + sample.WorldObjects + "，合计 "
        + sample.Total + "（" + sample.Verdict + "）";

    /// <summary>The last joins, newest last. `join-audit` prints this; it is also what a post-join bug report needs.</summary>
    internal static string Summary()
    {
        Sample[] rows;
        lock (Gate) rows = Recent.ToArray();
        if (rows.Length == 0) return "加入补发审计：还没有人加入过（或本次进程尚未发生基线载入）";
        var text = new StringBuilder();
        text.Append("加入补发审计：最近 ").Append(rows.Length).Append(" 次（阈值 合计>").Append(TotalThreshold)
            .Append(" 或 tick 跨度>").Append(TickSpanThreshold).Append("）");
        foreach (var row in rows.Reverse().Take(8))
            text.Append(Environment.NewLine).Append("  ").Append(Describe(row));
        return text.ToString();
    }
}
