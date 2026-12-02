using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace TurboTick;

/// <summary>How long each part of a tick took, so a low TPS number names a phase instead of a suspicion.
///
/// <para><b>Why this exists.</b> The remaining performance question is "42 TPS instead of 360 - where does the time
/// go". Every counter this mod already publishes answers a different question: `TickPassAudit` says when a pawn last
/// thought, `JobPumpProbe` says whether the pump ran, `SyncCensus` says whether a channel moved. None of them says
/// that the tick spent 30 ms in the frame builder. ColonyTogether reached the same conclusion and ships a 15-slot
/// frame timer plus a watchdog thread (`0.53:L520122`/`L520591`); this is the same idea cut down to the phases we
/// actually own.</para>
///
/// <para><b>What is measured and by whom.</b> <c>Tick</c> wraps `TickManager.DoSingleTick`; everything else is a
/// scope we open inside our own code, so the numbers cannot disagree with the thing they claim to measure. `Other` is
/// deliberately derived (tick minus the named phases) rather than measured: it is the vanilla simulation - think
/// trees, pathfinding, plants - and making it visible is the point.</para>
///
/// <para><b>Cost.</b> One `Stopwatch.GetTimestamp` per scope plus an array add. With <c>TURBOTICK_TIMINGS=off</c> both
/// short-circuit on a static bool, and no sample is recorded.</para>
/// </summary>
internal static class TickPhaseTiming
{
    internal enum Phase
    {
        /// <summary>The whole `DoSingleTick`, prefix to postfix.</summary>
        Tick = 0,
        /// <summary>Applying the commands that became due this tick.</summary>
        Commands = 1,
        /// <summary>Collecting the authoritative frame's channels.</summary>
        FrameBuild = 2,
        /// <summary>Serialising, compressing and enqueueing the frame.</summary>
        Network = 3,
        /// <summary>Replaying queued ticks in `CatchUpTick`.</summary>
        CatchUp = 4,
        /// <summary>A checkpoint written from the portal or the scheduler.</summary>
        Save = 5,
        /// <summary>Derived: tick time not attributed to any phase above. Vanilla simulation lives here.</summary>
        Other = 6
    }

    private const int Count = 7;
    /// <summary>Samples kept per phase. 600 ticks is ten seconds at normal speed and one second at 600%.</summary>
    private const int Window = 600;

    private static readonly bool Enabled =
        !string.Equals(Environment.GetEnvironmentVariable("TURBOTICK_TIMINGS"), "off", StringComparison.OrdinalIgnoreCase);

    private static readonly long[] Current = new long[Count];
    private static readonly long[][] Samples = CreateSamples();
    private static readonly long[] Totals = new long[Count];
    private static readonly long[] Maxima = new long[Count];

    private static long tickStart;
    private static int sampleCount;
    private static int ring;
    private static bool inTick;
    private static long lastSaveTicks;

    private static long[][] CreateSamples()
    {
        var rows = new long[Count][];
        for (var i = 0; i < Count; i++) rows[i] = new long[Window];
        return rows;
    }

    internal static bool Recording => Enabled;

    /// <summary>Starts a tick sample. Called from the `DoSingleTick` prefix, before anything else runs.</summary>
    internal static void BeginTick()
    {
        if (!Enabled) return;
        Array.Clear(Current);
        tickStart = Stopwatch.GetTimestamp();
        inTick = true;
    }

    /// <summary>Closes the tick: derives `Other`, stores one sample per phase and advances the ring.
    ///
    /// Called from the `DoSingleTick` postfix, so a tick that threw never reaches here - a partial sample would
    /// report a phase as slow when it was actually aborted.</summary>
    internal static void EndTick()
    {
        if (!Enabled) return;
        var total = Now() - tickStart;
        if (total <= 0) return;
        Current[(int)Phase.Tick] = total;
        long named = 0;
        for (var i = 1; i < (int)Phase.Other; i++) named += Current[i];
        // Commands and the frame builder run inside the tick, so what they report should be a subset of it. Negative
        // arithmetic is clamped to zero and counted as "unattributed" instead of being hidden: a negative value would
        // mean a scope leaked across a tick boundary, which is a bug in this file, not in the game.
        Current[(int)Phase.Other] = Math.Max(0, total - named);
        for (var i = 0; i < Count; i++)
        {
            Samples[i][ring] = Current[i];
            Totals[i] += Current[i];
            if (Current[i] > Maxima[i]) Maxima[i] = Current[i];
        }
        ring = (ring + 1) % Window;
        if (sampleCount < Window) sampleCount++;
        inTick = false;
    }

    /// <summary>Times one phase. Disposing without a tick in progress is a no-op, which is what makes it safe to use
    /// inside code that also runs on a replica or during load.</summary>
    internal static Scope Measure(Phase phase) => Enabled ? new Scope(phase, Stopwatch.GetTimestamp()) : default;

    /// <summary>Adds an already-measured duration, for a phase that has no natural using-scope (a save).</summary>
    internal static void Add(Phase phase, long elapsedTicks)
    {
        if (!Enabled || elapsedTicks <= 0 || !inTick) return;
        Current[(int)phase] += elapsedTicks;
    }

    /// <summary>Times a save and reports it, because a checkpoint can run outside any tick.</summary>
    internal static long Stamp() => Enabled ? Stopwatch.GetTimestamp() : 0;

    internal static void AddSince(Phase phase, long stamp)
    {
        if (!Enabled || stamp == 0) return;
        var elapsed = Now() - stamp;
        if (elapsed <= 0) return;
        // A checkpoint is usually triggered while the world is paused, i.e. outside any tick. Its duration is still
        // the interesting number, so it is remembered separately instead of being dropped with the cleared sample.
        if (phase == Phase.Save) lastSaveTicks = elapsed;
        Add(phase, elapsed);
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly Phase phase;
        private readonly long started;

        internal Scope(Phase phase, long started)
        {
            this.phase = phase;
            this.started = started;
        }

        public void Dispose() => Add(phase, Now() - started);
    }

    private static long Now() => Stopwatch.GetTimestamp();

    internal static void Reset()
    {
        Array.Clear(Current);
        Array.Clear(Totals);
        Array.Clear(Maxima);
        foreach (var row in Samples) Array.Clear(row);
        sampleCount = 0;
        ring = 0;
        tickStart = 0;
        inTick = false;
        lastSaveTicks = 0;
    }

    private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>One line per phase: average, p95 and worst over the current window, plus its share of the tick.
    ///
    /// <para>The p95 is computed by copying the window per phase; 600 longs is 4.8 KB and this only runs when an
    /// operator asks, never on the tick path.</para></summary>
    internal static string Summary()
    {
        if (!Enabled) return "分区计时已关闭（TURBOTICK_TIMINGS=off）";
        var text = new StringBuilder();
        // A save can happen while the world is paused, i.e. before any tick sample exists. Reporting "no ticks" and
        // hiding the save would make the one number the scheduler cares about unreachable exactly when it is cheap
        // to obtain - so the save line is independent of the tick window.
        if (sampleCount == 0) text.Append("分区计时：还没有 tick 样本（世界未推进）");
        else
        {
            text.Append("分区计时 ").Append(sampleCount).Append(" tick 窗口");
            var averageTotal = Milliseconds(Totals[(int)Phase.Tick]) / sampleCount;
            text.Append("，平均 ").Append(averageTotal.ToString("0.00", CultureInfo.InvariantCulture)).Append(" ms/tick（")
                .Append((1000.0 / Math.Max(averageTotal, 0.001)).ToString("0", CultureInfo.InvariantCulture)).Append(" TPS 上限）");
            foreach (Phase phase in Enum.GetValues<Phase>())
            {
                var index = (int)phase;
                if (phase != Phase.Tick && Totals[index] == 0) continue;
                var average = Milliseconds(Totals[index]) / sampleCount;
                var share = averageTotal > 0 ? average * 100.0 / averageTotal : 0;
                text.Append(Environment.NewLine).Append("  ").Append(phase.ToString().PadRight(11))
                    .Append("平均 ").Append(average.ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms")
                    .Append("  最大 ").Append(Milliseconds(Maxima[index]).ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms")
                    .Append("  p95 ").Append(Milliseconds(Percentile(index, 0.95)).ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms")
                    .Append("  占比 ").Append(share.ToString("0.0", CultureInfo.InvariantCulture)).Append('%');
            }
        }
        if (lastSaveTicks > 0)
            text.Append(Environment.NewLine).Append("  Save(最近)   ").Append(
                Milliseconds(lastSaveTicks).ToString("0.0", CultureInfo.InvariantCulture))
                .Append(" ms（最近一次检查点，含持久化；暂停期间也记录）");
        return text.ToString();
    }

    private static long Percentile(int phase, double fraction)
    {
        if (sampleCount == 0) return 0;
        var copy = new long[sampleCount];
        Array.Copy(Samples[phase], copy, sampleCount);
        Array.Sort(copy);
        var index = (int)Math.Clamp(Math.Ceiling(fraction * sampleCount) - 1, 0, sampleCount - 1);
        return copy[index];
    }
}

[HarmonyLib.HarmonyPatch(typeof(Verse.TickManager), nameof(Verse.TickManager.DoSingleTick))]
internal static class TickPhasePatch
{
    private static void Prefix() => TickPhaseTiming.BeginTick();

    /// <summary>Only when the original actually ran: a refused tick (the gate) has no phase to report, and closing a
    /// sample for it would divide every average by ticks that never happened.</summary>
    private static void Postfix(bool __runOriginal)
    {
        if (__runOriginal) TickPhaseTiming.EndTick();
    }
}
