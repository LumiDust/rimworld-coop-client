# StorageRuntime — 储藏区设置实际路径回归

从仓库根目录运行：

```bash
bash Tests/StorageRuntime/run.sh
```

退出码：0=所有行为断言通过；1=行为断言失败；2=编译之后的台架初始化/执行异常。构建错误由dotnet返回非零。完整记录并保留原退出码：

```bash
set -o pipefail
bash Tests/StorageRuntime/run.sh 2>&1 | tee _lab/storage-repro/final-run.log
```

## 最新结果

2026-11-21 23:39–23:40两次运行均为64项断言通过、0失败、退出0；被测逻辑450ms / 1774ms（含Harmony安装，未含dotnet构建）。完整输出在 `_lab/storage-repro/final-run.log` 与 `_lab/storage-repro/final-confirm.log`。23:47按lead部署前指示再次重跑稳定源码，`_lab/storage-repro/predeploy-confirm.log:86-87`仍为64/0、347ms、RESULT PASS，退出0。编译期会显示所链接生产源码已有的nullable/analyzer警告，不作为储藏区断言失败。

## 实际使用的路径

- 真实本地游戏 `C:/SteamLibrary/steamapps/common/RimWorld`，当前实测 `1.7.5014 rev1195`，.NET 10/Harmony 3。
- csproj直接链接当前 `Source/*.cs`、`Networking/*.cs`、`Simulation/*.cs`；不手抄待测逻辑，不引用可能过期的RimWorldCoop DLL。
- 实际 `new Zone_Stockpile()`、`new StorageSettings(zone)`、`ThingFilter`；两个有限ThingDef（ComponentIndustrial/ComponentSpacer）、一个SpecialThingFilterDef（AllowRotten）。
- 原生 `ThingFilter.SetAllow/SetDisallowAll/SetAllowAll`、范围属性、`StorageSettings.CopyFrom/Priority` → 原生通知 → 生产Harmony捕获 → 生产Flush → 网络记录器。
- 记录器收集实际GameCommand，交给真实 `SharedActions.Apply`；真实 `ZoneSync.Publish/Apply` 回传；用原生getter核对权威与显示副本的设置。
- 同一169格区域；断言活动filter对象和cells对象未替换，配置不靠整区Scribe加载。

## 断言覆盖

1. 允许零部件、优先级、腐烂特殊筛选、HP/quality/mental范围跨端保留；只改范围也会发布区域行。
2. 同帧批量多次变更合并一个命令；真正Clear All空集、Allow All、CopyFrom粘贴、只改优先级。
3. 命令Apply/权威frame与StateWrite都不反馈发包。
4. UnknownDef原子失败、NaN范围失败、malformed JSON、错误Map/Zone不误投。
5. 断线Flush丢旧pending、新世界重置；另含直接Session Reset的无中间Flush边界（比真实重新WorldStarted更强，属于API硬化项）。
6. 用户排队设置之后先来旧权威帧，再Flush：发出的仍应是用户意图，不是旧帧改写后的live值。
7. Paste gizmo真实顺序 `CaptureGizmoTargets -> settings.CopyFrom -> FlushGizmoTargets -> StorageSettingsSync.Flush`：单纯配置只走storage-settings；混合rename变化仍保留通用thing-state。

## 边界与盲区

- 无生产连接、部署、存档改动、游戏GUI或人类点击。
- `RoomConnection.CanDeliver`是fixture布尔，`SendCommand`是记录器；不覆盖TCP中继/鉴权/丢包/部署版本。
- Game/Map/ZoneManager使用最小对象graph；完整世界、地图生成、zoneGrid注册、AddCell绘图/真实创建不在此回归里。
- `Zone_Stockpile.Notify_SettingsChanged`的派生搬运缓存通知只计数（台架无完整haulManager）；待测filter/storage mutator、TryNotifyChanged、生产Capture/Apply均保持真实。
- 预置有限 `EverStorableFixedSettings` catalog代替加载全套Core/DLC Def树；不验证第三方专用UI/自定义筛选worker的运行语义。
- 未启动Waylith图形的资源初始化日志会保留。它们与测试结果分开；特意构造的非法命令会记录预期诊断。不是靠“无异常/无日志”判断通过。
- Paste历史红灯曾在额外whole-zone `thing-state`回放时碰到fixture缺haulManager的PostRegister异常；该异常不是线上归因。现在该场景先断言命令类型与数量，并只回放专用typed命令，避免用桩改写Zone.ExposeData/PostRegister。
- 排队覆盖测试调用两个实际storage seam并按生产Update的顺序排列；没有启动整份AuthoritativeFrame的pawn/terrain流程。

## 历史红灯证据

- `_lab/storage-repro/first-run.log`、`second-run.log`：3通过/4失败，range与special丢失，settings-only edit未发；ZoneApplyFailures=0。
- `_lab/storage-repro/pending-overwrite-red.log`：15通过/1失败，命令sent=1却authorityAllows=False；Queue当时保留live Zone而非设置快照。
- `_lab/storage-repro/paste-and-reset-red.log`：61通过/2失败，Paste双发thing-state+storage-settings；直接Reset无中间Flush仍残留旧pending。
- `_lab/storage-repro/ZoneSync.baseline.cs.txt`保留首红时的生产文件，SHA256 `312ccdd334f305f4e19d67fc6e34d85216711e2e184ca839ba1f8dc545c6c999`。

## 文件与环境隔离

run.sh显式设置TEMP/TMP/TMPDIR、DOTNET_CLI_HOME、NUGET_PACKAGES、XDG缓存/配置与HOME，全部落在Tests/StorageRuntime/tmp；obj/bin也在该目录内。不安装依赖，不写游戏安装目录，不触碰生产。父Tests项目需要排除StorageRuntime/**，由lead已完成接线。
