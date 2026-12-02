"""Rewrite host/client wording in the localized keyed files.

The mod has exactly one authority (the dedicated server) and every game client is a
display replica, so wording that implies a player hosts the world ("host", "房主",
"控制者") describes a role that no longer exists. Each replacement is asserted to
appear exactly once; a silent miss would leave a key pointing at text nobody reads.
"""

from pathlib import Path

ROOT = Path(__file__).resolve().parents[1] / "Languages"

PAIRS = {
    "ChineseSimplified": [
        # Tab keys disappear: there is one page, not host/join.
        ('  <RimWorldCoop_HostTab>主持游戏</RimWorldCoop_HostTab>\n'
         '  <RimWorldCoop_JoinTab>加入游戏</RimWorldCoop_JoinTab>\n', ''),
        ('  <RimWorldCoop_HostConnectStep>1. 连接专用服务器</RimWorldCoop_HostConnectStep>\n'
         '  <RimWorldCoop_ConnectAsHost>连接专服并申请主持</RimWorldCoop_ConnectAsHost>\n'
         '  <RimWorldCoop_HostGuideTitle>先连专服，再主持</RimWorldCoop_HostGuideTitle>\n'
         '  <RimWorldCoop_HostGuide>1. 填写已启动的专用服务器地址、端口和玩家名。\\n\\n2. 连接成功并取得房主身份后，选择已有存档或新建殖民地。\\n\\n3. 完成读档／建图后，把殖民地发布到同一专服。\\n\\n其他玩家连接这个专服即可加入，专服独立于房主电脑运行。</RimWorldCoop_HostGuide>\n'
         '  <RimWorldCoop_DedicatedConnected>专服已连接 · 房主</RimWorldCoop_DedicatedConnected>\n'
         '  <RimWorldCoop_HostSaveGuide>已取得专服确认的房主身份。\\n\\n选择已有存档或新建殖民地，完成后会上传到当前专服，供全员载入。</RimWorldCoop_HostSaveGuide>\n'
         '  <RimWorldCoop_HostConnectFirst>请先通过“主持游戏”连接专用服务器并取得房主身份。</RimWorldCoop_HostConnectFirst>\n'
         '  <RimWorldCoop_HostConnectionLost>连接或房主身份已变化，存档发布已停止；请重新连接专服。</RimWorldCoop_HostConnectionLost>\n'
         '  <RimWorldCoop_HostRoleReady>专服已确认房主身份，请选择已有存档或新建殖民地。</RimWorldCoop_HostRoleReady>\n'
         '  <RimWorldCoop_HostOccupied>专服已有房主，请通过“加入游戏”进入。</RimWorldCoop_HostOccupied>\n'
         '  <RimWorldCoop_ConnectionFailed>专服连接未完成：{0}</RimWorldCoop_ConnectionFailed>\n',
         '  <RimWorldCoop_ConnectStep>1. 连接专用服务器</RimWorldCoop_ConnectStep>\n'
         '  <RimWorldCoop_ConnectToServer>连接专服并进入</RimWorldCoop_ConnectToServer>\n'
         '  <RimWorldCoop_DeployColony>＋ 部署殖民地到专服</RimWorldCoop_DeployColony>\n'
         '  <RimWorldCoop_ConnectGuideTitle>所有画面都由专服驱动</RimWorldCoop_ConnectGuideTitle>\n'
         '  <RimWorldCoop_ConnectGuide>1. 填写已启动的专用服务器地址、端口和玩家名。\\n\\n2. 连接后自动下载服务器存档并追平进度；本机只负责显示，不模拟世界。\\n\\n3. 想换一份殖民地，用“部署殖民地到专服”把本地存档或新建殖民地交给服务器接管。\\n\\n专服独立于任何玩家电脑运行。</RimWorldCoop_ConnectGuide>\n'
         '  <RimWorldCoop_DedicatedConnected>专服已连接 · 权威端</RimWorldCoop_DedicatedConnected>\n'
         '  <RimWorldCoop_HostSaveGuide>专服已接受你的部署请求。\\n\\n选择已有存档或新建殖民地，完成后会上传到当前专服，供全员载入。</RimWorldCoop_HostSaveGuide>\n'
         '  <RimWorldCoop_HostConnectFirst>请先连接专用服务器，再部署殖民地。</RimWorldCoop_HostConnectFirst>\n'
         '  <RimWorldCoop_HostConnectionLost>连接或部署权限已变化，存档发布已停止；请重新连接专服。</RimWorldCoop_HostConnectionLost>\n'
         '  <RimWorldCoop_HostRoleReady>专服已接受部署请求，请选择已有存档或新建殖民地。</RimWorldCoop_HostRoleReady>\n'
         '  <RimWorldCoop_HostOccupied>专服正在接收另一份部署，请稍后再试。</RimWorldCoop_HostOccupied>\n'
         '  <RimWorldCoop_ConnectionFailed>专服连接未完成：{0}</RimWorldCoop_ConnectionFailed>\n'),
        ('  <RimWorldCoop_CreateAndHost>新建并主持</RimWorldCoop_CreateAndHost>\n'
         '  <RimWorldCoop_StartHosting>开始主持</RimWorldCoop_StartHosting>\n'
         '  <RimWorldCoop_DirectConnect>直接连接</RimWorldCoop_DirectConnect>\n'
         '  <RimWorldCoop_JoinGame>加入多人游戏</RimWorldCoop_JoinGame>\n'
         '  <RimWorldCoop_JoinGuideTitle>与朋友一起落地</RimWorldCoop_JoinGuideTitle>\n'
         '  <RimWorldCoop_JoinGuide>1. 向房主取得专用服务器的地址与端口。\\n\\n2. 使用相同的游戏版本、模组与配置。\\n\\n3. 连接后自动下载存档并追平进度。\\n\\n同一地图上会显示玩家的彩色指针与名字。暂停和速度使用原版按钮即可。</RimWorldCoop_JoinGuide>\n',
         '  <RimWorldCoop_CreateAndHost>部署新殖民地</RimWorldCoop_CreateAndHost>\n'
         '  <RimWorldCoop_StartHosting>部署选中的殖民地</RimWorldCoop_StartHosting>\n'),
        ('  <RimWorldCoop_WaitForHost>已连接房间，等待房主开始共享殖民地；开始后会自动载入。</RimWorldCoop_WaitForHost>',
         '  <RimWorldCoop_WaitForHost>已连接专服，正在等待共享殖民地；就绪后会自动载入。</RimWorldCoop_WaitForHost>'),
        ('  <RimWorldCoop_HostCreating>完成原版新建殖民地流程后，自动主持游戏。</RimWorldCoop_HostCreating>\n'
         '  <RimWorldCoop_HostLoading>正在载入选中的殖民地，完成后自动主持游戏。</RimWorldCoop_HostLoading>\n'
         '  <RimWorldCoop_HostConnecting>正在连接专用服务器并申请房主身份…</RimWorldCoop_HostConnecting>',
         '  <RimWorldCoop_HostCreating>完成原版新建殖民地流程后，自动部署到专服。</RimWorldCoop_HostCreating>\n'
         '  <RimWorldCoop_HostLoading>正在载入选中的殖民地，完成后自动部署到专服。</RimWorldCoop_HostLoading>\n'
         '  <RimWorldCoop_HostConnecting>正在连接专用服务器并申请部署权限…</RimWorldCoop_HostConnecting>'),
        ('  <RimWorldCoop_HostCancelled>已取消主持游戏。</RimWorldCoop_HostCancelled>',
         '  <RimWorldCoop_HostCancelled>已取消部署。</RimWorldCoop_HostCancelled>'),
        ('  <RimWorldCoop_HostReady>房间已就绪，朋友现在可以加入。</RimWorldCoop_HostReady>',
         '  <RimWorldCoop_HostReady>共享殖民地已就绪，朋友现在可以加入。</RimWorldCoop_HostReady>'),
        ('  <RimWorldCoop_HudHost>房主</RimWorldCoop_HudHost>\n'
         '  <RimWorldCoop_HudController>控制者</RimWorldCoop_HudController>\n'
         '  <RimWorldCoop_HudReadOnly>只读</RimWorldCoop_HudReadOnly>',
         '  <RimWorldCoop_HudCanCommand>可操作</RimWorldCoop_HudCanCommand>\n'
         '  <RimWorldCoop_HudViewOnly>仅观看</RimWorldCoop_HudViewOnly>'),
        ('  <RimWorldCoop_Prototype>主持和加入都先连接专用服务器。主持者取得房主身份后选择已有存档或新建殖民地，再由专服向全员分发共享存档。</RimWorldCoop_Prototype>',
         '  <RimWorldCoop_Prototype>所有玩家都先连接专用服务器，由它持有并模拟唯一的殖民地，再把画面同步给每个客户端。</RimWorldCoop_Prototype>'),
        ('  <RimWorldCoop_RoomPrototype>房间已连接，等待房主开始共享殖民地。</RimWorldCoop_RoomPrototype>',
         '  <RimWorldCoop_RoomPrototype>已连接专服，等待共享殖民地就绪。</RimWorldCoop_RoomPrototype>'),
        ('  <RimWorldCoop_EveryoneTradesDesc>默认只有房主能进行交易与组建远行队，避免两端银两、货物与人口不一致。开启后各自操作，可能造成分叉。</RimWorldCoop_EveryoneTradesDesc>',
         '  <RimWorldCoop_EveryoneTradesDesc>默认只有被授权的玩家能进行交易与组建远行队，避免银两、货物与人口在不同客户端上分叉。开启后谁的客户端都能提交命令，由专服依次执行。</RimWorldCoop_EveryoneTradesDesc>'),
        ('由你选择已有存档或新建殖民地。</RimWorldCoop_AdminConfirmReset>',
         '由你选择已有存档或新建殖民地。</RimWorldCoop_AdminConfirmReset>'),
        ('  <RimWorldCoop_AdminResetComplete>服务器已归档重开。取得主持身份后，请重新选择存档或新建殖民地。</RimWorldCoop_AdminResetComplete>',
         '  <RimWorldCoop_AdminResetComplete>服务器已归档重开。取得部署权限后，请重新选择存档或新建殖民地。</RimWorldCoop_AdminResetComplete>'),
        ('把这个文件与房主的那份对比', '把这个文件与服务器的那份对比'),
    ],
    "English": [
        ('  <RimWorldCoop_HostTab>Host game</RimWorldCoop_HostTab>\n'
         '  <RimWorldCoop_JoinTab>Join game</RimWorldCoop_JoinTab>\n', ''),
        ('  <RimWorldCoop_HostConnectStep>1. Connect to dedicated server</RimWorldCoop_HostConnectStep>\n'
         '  <RimWorldCoop_ConnectAsHost>Connect and request host role</RimWorldCoop_ConnectAsHost>\n'
         '  <RimWorldCoop_HostGuideTitle>Connect, then host</RimWorldCoop_HostGuideTitle>\n'
         "  <RimWorldCoop_HostGuide>1. Enter the running dedicated server's address, port and your player name.\\n\\n2. Connect and obtain the host role, then select a save or create a colony.\\n\\n3. Publish the loaded/generated colony to that same server.\\n\\nOther players join this server. It runs independently of the host's computer.</RimWorldCoop_HostGuide>\n"
         '  <RimWorldCoop_DedicatedConnected>Server connected · Host</RimWorldCoop_DedicatedConnected>\n'
         '  <RimWorldCoop_HostSaveGuide>The dedicated server has granted you the host role.\\n\\nSelect a save or create a colony, then publish it to this server for everyone to load.</RimWorldCoop_HostSaveGuide>\n'
         '  <RimWorldCoop_HostConnectFirst>Use Host game to connect to the dedicated server and obtain the host role first.</RimWorldCoop_HostConnectFirst>\n'
         '  <RimWorldCoop_HostConnectionLost>The connection or host role changed. Save publication has stopped; reconnect to the server.</RimWorldCoop_HostConnectionLost>\n'
         '  <RimWorldCoop_HostRoleReady>The server confirmed your host role. Select a save or create a colony.</RimWorldCoop_HostRoleReady>\n'
         '  <RimWorldCoop_HostOccupied>This server already has a host. Use Join game to enter.</RimWorldCoop_HostOccupied>\n'
         '  <RimWorldCoop_ConnectionFailed>Dedicated server connection did not complete: {0}</RimWorldCoop_ConnectionFailed>\n',
         '  <RimWorldCoop_ConnectStep>1. Connect to the dedicated server</RimWorldCoop_ConnectStep>\n'
         '  <RimWorldCoop_ConnectToServer>Connect and enter</RimWorldCoop_ConnectToServer>\n'
         '  <RimWorldCoop_DeployColony>+ Deploy a colony</RimWorldCoop_DeployColony>\n'
         '  <RimWorldCoop_ConnectGuideTitle>The server drives every frame</RimWorldCoop_ConnectGuideTitle>\n'
         "  <RimWorldCoop_ConnectGuide>1. Enter the running dedicated server's address, port and your player name.\\n\\n2. Connecting downloads the server's save and catches up automatically; this game only renders, it never simulates the world.\\n\\n3. To replace the colony, use Deploy a colony to hand a local save or a new colony to the server.\\n\\nThe server runs independently of any player's computer.</RimWorldCoop_ConnectGuide>\n"
         '  <RimWorldCoop_DedicatedConnected>Server connected · authority</RimWorldCoop_DedicatedConnected>\n'
         '  <RimWorldCoop_HostSaveGuide>The server accepted your deployment request.\\n\\nSelect a save or create a colony, then it uploads to this server for everyone to load.</RimWorldCoop_HostSaveGuide>\n'
         '  <RimWorldCoop_HostConnectFirst>Connect to the dedicated server before deploying a colony.</RimWorldCoop_HostConnectFirst>\n'
         '  <RimWorldCoop_HostConnectionLost>The connection or deployment permission changed. Save publication has stopped; reconnect to the server.</RimWorldCoop_HostConnectionLost>\n'
         '  <RimWorldCoop_HostRoleReady>The server accepted your deployment request. Select a save or create a colony.</RimWorldCoop_HostRoleReady>\n'
         '  <RimWorldCoop_HostOccupied>Another deployment is in progress on this server. Try again shortly.</RimWorldCoop_HostOccupied>\n'
         '  <RimWorldCoop_ConnectionFailed>Dedicated server connection did not complete: {0}</RimWorldCoop_ConnectionFailed>\n'),
        ('  <RimWorldCoop_CreateAndHost>Create and host</RimWorldCoop_CreateAndHost>\n'
         '  <RimWorldCoop_StartHosting>Start hosting</RimWorldCoop_StartHosting>\n'
         '  <RimWorldCoop_DirectConnect>Direct connection</RimWorldCoop_DirectConnect>\n'
         '  <RimWorldCoop_JoinGame>Join multiplayer game</RimWorldCoop_JoinGame>\n'
         '  <RimWorldCoop_JoinGuideTitle>Land together</RimWorldCoop_JoinGuideTitle>\n'
         "  <RimWorldCoop_JoinGuide>1. Get the dedicated server's address and port from the host.\\n\\n2. Use the same game version, mods and configuration.\\n\\n3. Join to download the save and catch up automatically.\\n\\nColored pointers and names show other players on the same map. Use the native pause and speed buttons.</RimWorldCoop_JoinGuide>\n",
         '  <RimWorldCoop_CreateAndHost>Deploy a new colony</RimWorldCoop_CreateAndHost>\n'
         '  <RimWorldCoop_StartHosting>Deploy the selected colony</RimWorldCoop_StartHosting>\n'),
        ('  <RimWorldCoop_WaitForHost>Connected. Waiting for the host to share a colony; the save will load automatically.</RimWorldCoop_WaitForHost>',
         '  <RimWorldCoop_WaitForHost>Connected to the server. Waiting for a shared colony; it loads automatically once ready.</RimWorldCoop_WaitForHost>'),
        ('  <RimWorldCoop_HostCreating>Complete the native new-colony setup to host automatically.</RimWorldCoop_HostCreating>\n'
         '  <RimWorldCoop_HostLoading>Loading the selected colony, then hosting automatically.</RimWorldCoop_HostLoading>\n'
         '  <RimWorldCoop_HostConnecting>Connecting to the dedicated server and requesting the host role...</RimWorldCoop_HostConnecting>',
         '  <RimWorldCoop_HostCreating>Complete the native new-colony setup to deploy it automatically.</RimWorldCoop_HostCreating>\n'
         '  <RimWorldCoop_HostLoading>Loading the selected colony, then deploying it automatically.</RimWorldCoop_HostLoading>\n'
         '  <RimWorldCoop_HostConnecting>Connecting to the dedicated server and requesting deployment rights...</RimWorldCoop_HostConnecting>'),
        ('  <RimWorldCoop_HostCancelled>Hosting cancelled.</RimWorldCoop_HostCancelled>',
         '  <RimWorldCoop_HostCancelled>Deployment cancelled.</RimWorldCoop_HostCancelled>'),
        ('  <RimWorldCoop_HostReady>Your room is ready. Friends can join now.</RimWorldCoop_HostReady>',
         '  <RimWorldCoop_HostReady>The shared colony is ready. Friends can join now.</RimWorldCoop_HostReady>'),
        ('  <RimWorldCoop_HudHost>Host</RimWorldCoop_HudHost>\n'
         '  <RimWorldCoop_HudController>Controller</RimWorldCoop_HudController>\n'
         '  <RimWorldCoop_HudReadOnly>Read-only</RimWorldCoop_HudReadOnly>',
         '  <RimWorldCoop_HudCanCommand>Can command</RimWorldCoop_HudCanCommand>\n'
         '  <RimWorldCoop_HudViewOnly>View only</RimWorldCoop_HudViewOnly>'),
    ],
}


def main() -> int:
    failures = 0
    for language, pairs in PAIRS.items():
        path = ROOT / language / "Keyed" / "RimWorldCoop.xml"
        text = path.read_text(encoding="utf-8")
        for old, new in pairs:
            count = text.count(old)
            if count != 1:
                print(f"{language}: expected 1 hit, found {count}: {old.splitlines()[0][:80]}")
                failures += 1
                continue
            text = text.replace(old, new)
        path.write_text(text, encoding="utf-8")
        print(f"{language}: rewritten")
    return failures


if __name__ == "__main__":
    raise SystemExit(main())
