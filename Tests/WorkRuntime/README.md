# WorkRuntime — 真实 1.7 工作优先级 / 手动工作接缝

用**真实游戏程序集**（`C:/SteamLibrary/steamapps/common/RimWorld`，1.7.5014 rev1195）跑生产代码，
不复制任何被测逻辑：`WorkRuntime.csproj` 直接 source-link `Source/*.cs`、`Networking/*.cs`、`Simulation/*.cs`。

```
bash Tests/WorkRuntime/run.sh                            # 默认
bash Tests/WorkRuntime/run.sh --expect-fix               # 追加新 envelope 的契约断言
bash Tests/WorkRuntime/run.sh --without-priority-hook    # 负控制：缺补丁应红
```

退出码：`0` 全绿，`1` 有断言失败，`2` 抛异常。
`tmp/` 是 SDK/TEMP/HOME，全部在工作区内。

## 当前状态（2026-11-25 13:52，`SharedActions.cs:493` 修完后）

| 命令 | 结果 |
|---|---|
| `run.sh` | **48 PASS / 0 FAIL / exit 0**（连跑两遍同结果） |
| `run.sh --expect-fix` | **58 PASS / 0 FAIL / exit 0** |
| `run.sh --without-priority-hook` | 31 PASS / 17 FAIL / exit 1（负控制：缺补丁必须红） |

13:49 曾在此台架上抓到一条真实生产异常：`Source/SharedActions.cs:493`
`Enum.IsDefined(typeof(JobTag), rawTag)` 对 `JobTag : byte` 传 `int` 会抛 `ArgumentException`
（“Enum underlying type and the object must be same type…”）。`OrderCapturePatch` 现在总带 context，
所以每条工作指令在权威端都抛、job 永不落地——正是“小人不接工作”的可见形态。lead 已改为
`rawTag <= byte.MaxValue && Enum.IsDefined(typeof(JobTag), (byte)rawTag)`，上述两轮全绿即该修复的验证。

## 两条被验证的真实链路

### 1. 工作优先级 UI（`Pawn_WorkSettings.SetPriority`）

客户端真实 `SetPriority` → 生产 `PriorityCapturePatch`（`Source/SharedActions.cs:2812` 附近）→
`SharedActions.CapturePriority` → `CommandCodec.PriorityCommand` → `SharedActions.Apply` 的 `command.Kind == priority` 分支 →
`ApplyPriority` → **真实** `SetPriority`/`GetPriority`/`WorkGiversInOrderNormal`。

新语义（13:47 生产修改）：补丁**发布后不再取消本地写**（`return true`），本端立即显示新值；
断言：命令一条、`local == requested`、权威 `GetPriority` 一致、无关小人不动、回放不回声、giver cache 只收启用项。
覆盖 1 / 0 / 4 / 2。断线时 `local` 仍写、命令为 0（已用独立断言钉住这个显示取舍）。

### 2. 手动工作（工作面板右键/强制优先的**外层**调用）

真实 `Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork(job, giver, cell)`（vanilla `Assembly-CSharp:256796-256808`）
→ `PrioritizedOrderCapturePatch`（`Source/SharedActions.cs:2727-2735`，记录 giver+cell）
→ `OrderCapturePatch`（`:2702-2717`，内层 `TryTakeOrderedJob` Prefix，读 `JobTag? tag, bool requestQueueing`）
→ `CaptureOrderContext`（`:471`）→ `OrderCommand(pawnId, xml, seq, context)`（`Simulation/CommandCodec.cs:404`）
→ `ApplyOrder`（`Source/SharedActions.cs:1645-1667`）：解析 context → `TryTakeOrderedJob(job, tag, queueing)` 成功后才
`job.workGiverDef = giver`，`giver.prioritizeSustains && cell.IsValid` 时 `mindState.priorityWork.Set`。

context 格式：`tag;queue;giver;cellX;cellZ`，`-1` 表示未知。

断言：本端外层调用后 `priorityWork.IsPrioritized/WorkGiver/Cell` 正确（正控：干净小人直接调外层也成立）；
权威端回放后同样正确；tag 与 queueing 转发保真；旧两段 `pawnId|b64(xml)` 仍解且默认 `Misc`/不排队/不设 priorityWork；
`PatchInstaller.Status["order-priority-context"] == true`（走生产私有 `Try`，不是台架自己的 Harmony 调用）。

## 边界（这些没被验证，别据此下结论）

- **不复现用户报告的“闲逛”**。不跑 ThinkTree / 工作扫描 / 寻路 / 目标可用性 / 权威帧回读。
- 传输是录像机（`RoomConnection.SendCommand` prefix），不代表真实 socket 送达。
- 地图是有限 `MapPawns.pawnsSpawned`；`AllPawnsUnspawned` 打桩为空。
- 小人的 `cachedDisabledWorkTypes` 预置为空列表（真实小人由背景/健康/基因/任务填充）。
- 权威端原版 `TryTakeOrderedJob` 方法体被 `Priority.Last` 记录器短路：判定的是 `ApplyOrder` 要求原版做什么，
  不是原版方法体副作用（队列/保留/打断）。`queue=true` 的“不打断”因此只证到**转发**，未证到实际队列行为。
- 图形/UI 资源未起：`engineInitLogLines` 是 Waylith 在非主线程加载贴图的噪声，已单独计数，不计入生产日志。

## 已核对的真实事实（ilspycmd 反编译，非猜测）

- `Pawn_WorkSettings.SetPriority` 先 `ConfirmInitializedDebug()`；`priorities[w] = priority`；`priority == 0 && pawn.jobs != null` 才 `Notify_WorkTypeDisabled`。
- `GetPriority` 在 `RaceProps.Humanlike && num > 0 && !Find.PlaySettings.useWorkPriorities` 时**恒返回 3**，台架显式设 `useWorkPriorities = true`。
- `DefMap<D,V>` 按 `def.index`；`DefDatabase<T>.Add` 赋 index。
- `PriorityWork.Set` 读 `Find.TickManager.TicksGame`；`Job(JobDef)` 读 `Find.UniqueIDsManager.GetNextJobID()`。
- `JobTag` 是 `byte` 枚举（17 个值，无 `Hauling`；搬运属 `Fieldwork`）。`Enum.IsDefined(Type, object)` 不接受 `int`。
- `WorkGiverDef.Worker` 由 `Activator.CreateInstance(giverClass)` 生成；`prioritizeSustains` 在 Core 有 20+ 处。
