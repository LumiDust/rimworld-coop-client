using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimWorldCoop;

/// <summary>Why one colonist is or is not taking work, in one line.
///
/// <para><b>The question this answers.</b> "The pawn does not take the work" has four different causes that look
/// identical on screen: every relevant work type is disabled (priority 0), a work type is enabled but the giver has
/// nothing it may do, the pawn is outside its allowed area or its timetable says rest, or a player order was taken
/// once and the sustained "prioritize this work" target was never applied. `job-report` already names the expiry
/// clauses; it could not say any of those four, so the only way to tell them apart was to read the save.</para>
///
/// <para>Reads only. Nothing here writes a priority, a job or a target.</para></summary>
internal static class WorkAvailabilityProbe
{
    private static readonly WorkTypeDef[] KeyTypes =
    [
        WorkTypeDefOf.Construction, WorkTypeDefOf.Mining, WorkTypeDefOf.Hauling, WorkTypeDefOf.Growing,
        WorkTypeDefOf.Cleaning, WorkTypeDefOf.PlantCutting, WorkTypeDefOf.Hunting
    ];

    internal static string Describe(Pawn pawn)
    {
        if (pawn?.workSettings is null) return $"{pawn?.LabelShort ?? "?"}: 无 workSettings（非人形或未初始化）";
        var work = pawn.workSettings;
        var text = new StringBuilder();
        text.Append(pawn.LabelShort).Append(": ");
        text.Append("EverWork=").Append(work.EverWork ? "真" : "假");
        text.Append(" 手动优先级=").Append(Current.Game?.playSettings?.useWorkPriorities == true ? "开" : "关");
        text.Append(" giver=").Append(work.WorkGiversInOrderNormal?.Count ?? 0);
        // The giver cache is what the think tree walks: a pawn with 0 givers has work enabled on screen and no way
        // to act on it, which no priority number would show.
        text.Append(" 紧急giver=").Append(work.WorkGiversInOrderEmergency?.Count ?? 0);
        foreach (var type in KeyTypes)
        {
            if (type is null) continue;
            var priority = work.GetPriority(type);
            text.Append(' ').Append(type.defName).Append('=').Append(priority);
            if (priority > 0 && pawn.WorkTypeIsDisabled(type)) text.Append("(被禁用)");
        }
        var priorityWork = pawn.mindState?.priorityWork;
        text.Append(" 优先工作=");
        if (priorityWork is null || !priorityWork.IsPrioritized) text.Append("无");
        else
        {
            text.Append(priorityWork.WorkGiver?.defName ?? "?");
            var cell = priorityWork.Cell;
            text.Append('@').Append(cell.IsValid ? cell.x + "," + cell.z : "无格");
        }
        text.Append(" 指派=").Append(pawn.timetable?.CurrentAssignment.ToString() ?? "-");
        text.Append(" 上次思考=").Append(ThinkPassAudit.Describe(pawn.thingIDNumber))
            .Append('/').Append(ThinkPassAudit.Source(pawn.thingIDNumber));
        var queued = pawn.jobs?.jobQueue?.Count ?? 0;
        if (queued > 0) text.Append(" 队列=").Append(queued);
        if (pawn.Drafted) text.Append(" 已征召");
        if (pawn.InMentalState) text.Append(" 精神崩溃=").Append(pawn.MentalStateDef?.defName ?? "?");
        return text.ToString();
    }
}
