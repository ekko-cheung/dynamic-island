# Dynamic Island for Windows

一个类似 iPhone 灵动岛的 Windows 桌面小组件:屏幕顶部居中的胶囊,显示当前正在播放的音乐,悬停即可展开控制。

## 功能(MVP)

- 通过系统媒体会话(SMTC)接入任意播放器,如 Apple Music、网易云音乐、Spotify、浏览器等
- 胶囊显示封面、标题和播放状态;鼠标悬停展开为卡片,带歌手、进度条和上一首/播放暂停/下一首
- 切歌时自动展开 3 秒
- 本地 HTTP 接口:任何程序或脚本都能向灵动岛推送一条通知(见下文),不需要包标识
- 调节音量(含静音)或屏幕亮度时,胶囊短暂显示对应的进度条;亮度仅支持笔记本内置屏(外接显示器系统不会发出亮度事件)
- 主灵动岛左右各有一个小灵动岛(仅紧凑形态):有应用正在使用麦克风时,左侧小岛显示橙色麦克风图标;使用摄像头时,右侧小岛显示绿色摄像头图标;使用定位时显示蓝色定位图标(默认也在右侧,与摄像头同位置时后触发的优先);悬停可看到应用名;设置窗口的「显示位置」可把音乐、音量/亮度、麦克风、摄像头、定位、Claude 状态分别切到主岛、左侧或右侧小岛(带关闭按钮的常驻通知始终在主岛)
- Claude Code 状态:实时显示每个会话的 运行中 / 等待输入 / 已完成,靠 Claude Code 的 hooks 上报,见下文
- Codex 状态：提示词提交后显示运行中，可查看项目和当前工具，回复结束后短暂显示已完成
- 倒计时与定时提醒:展开后有大号倒计时、暂停/加 1 分钟/取消;提醒到点显示在主岛,有更高优先级的内容占着主岛时自动移到小岛;见下文
- 系统状态:主岛没有其他内容时显示 CPU、内存占用率和上传/下载速度;主岛有内容时,内存显示在左小岛、网速显示在右小岛(优先级最低,会让位给麦克风等其他小岛内容)。设置里可分别开关「空闲时显示」和「有内容时在小岛显示」,关闭空闲显示后无活动时灵动岛恢复隐藏
- 无活动时自动隐藏(开启系统状态时除外);检测到全屏应用时避让
- 窗口置顶、不抢焦点、不出现在 Alt-Tab,透明区域可点穿
- 多显示器:设置窗口的「显示器」可指定灵动岛显示在哪块屏幕的顶部居中,默认主显示器;所选屏幕断开时临时回到主显示器,全屏应用只会让它所在屏幕上的灵动岛避让
- 设置窗口(托盘菜单「设置」或双击托盘图标打开):显示位置、本地接口端口、开机自启,修改即时生效;托盘菜单只保留设置和退出;单实例运行

## 运行

要求:Windows 10 (19041) 及以上,[.NET 10 SDK](https://dotnet.microsoft.com/download)。

只用音乐功能时,可以直接运行:

```powershell
dotnet run --project src/DynamicIsland
```

开机自启需要应用具备**包标识**,必须以 MSIX 方式运行(直接 `dotnet run` 时自启不可用,其余功能不受影响)。需要 Windows SDK(提供 `makeappx` / `signtool`)。

```powershell
# 开发:注册为松散包(需开启"开发者模式",无需签名)
scripts\package.ps1 -Register

# 分发:生成并签名 artifacts\DynamicIsland.msix
scripts\package.ps1 -Msix
```

- `-Register` 会把 `artifacts\layout` 注册为开发包,该目录需要保留;注册后从开始菜单启动 "Dynamic Island"。
- `-Msix` 使用自签名开发证书,安装前需以管理员身份把生成的 `artifacts\DynamicIsland-dev.cer` 导入"受信任的人"。
- 设置保存在 `%AppData%\DynamicIsland\settings.json`;以 MSIX 运行时该路径会被重定向到 `%LocalAppData%\Packages\EkkoCheung.DynamicIsland_*\LocalCache\Roaming\DynamicIsland\settings.json`。


## 本地接口

程序启动后会监听 `http://127.0.0.1:17890`,向 `/notify` POST 一条 JSON 即可在灵动岛显示通知:

```powershell
$body = @{ title = '构建完成'; body = 'dynamic-island 编译成功'; app = 'CI' } | ConvertTo-Json
Invoke-RestMethod -Uri http://127.0.0.1:17890/notify -Method Post `
  -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
```

```bash
curl -X POST http://127.0.0.1:17890/notify -H "Content-Type: application/json" \
  -d '{"title":"构建完成","body":"dynamic-island 编译成功","app":"CI","durationMs":4000}'
```

| 字段 | 说明 |
|---|---|
| `title` / `body` | 至少填一个;标题最长 200 字,正文最长 1000 字 |
| `app` | 显示的来源名称,默认 `API` |
| `durationMs` | 显示时长,默认 6000,范围 1000 到 30000 |
| `sticky` | 设为 `true` 时一直显示,直到点击卡片右上角的关闭按钮;此时忽略 `durationMs` |

成功返回 `200 {"ok":true}`;错误返回 `{"ok":false,"error":"..."}`,状态码为 400(参数错误)、404(路径不对)、405(不是 POST)、413(请求体超过 64 KB)、415(Content-Type 不是 `application/json`)。

- 只监听本机回环地址,且只接受 `application/json`,网页脚本无法在不触发跨域预检的情况下调用它。
- 端口在设置文件的 `ApiPort` 里修改,设为 `0` 关闭接口;端口被占用时启动会提示"本地接口模块启动失败"。
- 向非本机暴露、鉴权、图标和进度条暂不支持。

## 倒计时与定时提醒

灵动岛空闲时是隐藏的,所以创建入口放在岛外面,有三个:

| 入口 | 用法 |
|---|---|
| 快捷键 `Ctrl+Alt+T` | 随时打开「计时与提醒」窗口(组合键被别的程序占用时不可用,仍可用托盘菜单) |
| 托盘菜单「计时与提醒」 | 同上 |
| 本地接口 | `POST /timer`、`POST /reminder`,方便脚本和其他程序调用 |

```bash
curl -X POST http://127.0.0.1:17890/timer -H "Content-Type: application/json" \
  -d '{"minutes":25,"label":"专注"}'
curl -X POST http://127.0.0.1:17890/reminder -H "Content-Type: application/json" \
  -d '{"text":"站会","at":"10:00","daily":true}'
```

| 接口 | 字段 |
|---|---|
| `/timer` | `minutes` 或 `seconds`(最长 24 小时),`label` 可选 |
| `/reminder` | `text`;时间二选一:`at`(`"18:30"` 取下一个这个时刻,或 ISO 日期时间)、`inMinutes`;`daily` 每天重复 |

- **倒计时**:进行中显示在主岛,胶囊上是剩余时间,展开后可暂停、加 1 分钟、取消。倒计时只在内存里,退出程序就没了。
- **提醒**:保存在设置文件里,重启后仍在;程序没开时错过的一次性提醒,下次启动会立刻提醒,每天重复的错过超过 1 小时则顺延到明天。
- **到点后**:倒计时结束和提醒都会在主岛展开并响一声,直到点「知道了」(提醒还可「5 分钟后再提醒」)。
- **和其他内容抢位置**:到点的提醒优先级是 9,低于通知(10)、高于等待输入的 Claude(8)等。主岛被更高优先级的内容占着时,它会移到空闲的小岛(先左后右),点小岛即可关闭。
- 显示位置可在设置窗口里分别调整「倒计时」「定时提醒」。

## Claude Code 状态

灵动岛通过 Claude Code 的 [hooks](https://docs.claude.com/en/docs/claude-code/hooks) 获知会话状态。在设置窗口的「Claude Code 集成」里点「添加配置」,就会把 hooks 写进 `~/.claude/settings.json`,点「移除配置」则删掉:

| Claude Code 事件 | 灵动岛状态 |
|---|---|
| `UserPromptSubmit`、`PreToolUse`、`PostToolUse` | 运行中(后两者会显示正在用的工具) |
| `Notification`(权限确认等) | 等待输入,正文显示 Claude 的提示;应答后工具跑完又回到运行中 |
| `Stop` | 已完成,10 秒后消失 |
| `SessionEnd` | 立即消失 |

- 每个会话单独跟踪;同时有多个会话时,等待输入的优先显示。等待输入和完成时会自动展开几秒。
- 按 Esc 中断或进程被杀不会触发 `Stop`,这类会话 15 分钟(等待输入为 30 分钟)后自动消失。
- 显示位置在设置窗口的「Claude 状态」里改(默认主岛)。
- 只增删灵动岛自己的条目(命令里指向 `127.0.0.1:端口/claude` 的 hook),其他设置和 hooks 原样保留,改动前备份为 `settings.json.bak`;文件含注释等无法按标准 JSON 解析时会拒绝修改。
- hooks 通过本地接口的 `POST /claude` 上报,所以接口不能关闭;改了端口后需要再点一次「添加配置」更新命令。
- 只对新开的 Claude Code 会话生效。

## Codex 状态

在灵动岛「设置 → Codex 集成」点「添加配置」，重启 Codex，然后在 `/hooks` 中审核并信任新增的状态 hooks。灵动岛通过本地接口的 `POST /codex` 接收会话事件。[Codex hooks 文档](https://learn.chatgpt.com/docs/hooks)

- 提交提示词后显示「运行中」。收到工具事件时，展开卡片可查看工具名称。回复结束后显示「已完成」，10 秒后消失。
- 中断任务或关闭会话时移除该会话。异常退出没有上报时，运行状态在最后一次更新的 15 分钟后消失。
- 「设置 → 显示位置 → Codex 状态」可将它放在主岛、左侧或右侧。多个会话独立跟踪，同优先级时显示最近更新的会话。
- 配置写入 `$CODEX_HOME/hooks.json`，默认是 `~/.codex/hooks.json`。移除状态配置会保留其他 hooks，包括灵动岛的权限确认。更改本地接口端口后，移除并重新添加状态配置。

## 在灵动岛确认操作权限

在灵动岛「设置 → 权限确认」中勾选 Claude Code、Codex 或两者，再重启对应客户端。Codex 中运行 `/hooks`，审核并信任灵动岛的 `PermissionRequest` hook。

支持的权限请求会自动展开主岛，显示客户端、工具、工作目录、会话和操作参数。点击「允许一次」或「拒绝」会将决定回给发起该请求的会话。多个会话同时请求时依次显示。

点击「在客户端处理」、等待约 55 秒或灵动岛未运行时，hook 会交还处理权给客户端。权限确认通过当前 Windows 用户的命名管道通信，可独立于本地 HTTP 接口使用。Claude Code 的问答、退出计划模式以及没有触发该 hook 的请求继续在客户端处理。

配置保存在 Claude Code 的 `~/.claude/settings.json` 和 Codex 的 `~/.codex/hooks.json`（也支持 `CODEX_HOME`）。取消勾选只移除灵动岛的权限 hook。

[Claude Code hook 参考](https://code.claude.com/docs/en/hooks#permissionrequest) · [Codex hook 参考](https://learn.chatgpt.com/docs/hooks#permissionrequest)

## 架构

```
src/DynamicIsland/
  Core/        活动抽象:IslandActivity、IActivityProvider、ActivityHub
  Providers/   活动来源:Media(SMTC)、Api(本地 HTTP)等
  Settings/    JSON 设置
  Shell/       胶囊窗口、视图模型、窗口原生调用
  Views/       各类活动对应的视图
scripts/       打包脚本(package.ps1)
```

`ActivityHub` 汇总所有 Provider 推送的活动,按 `Priority` 选出当前显示的一个,同级时最近更新者优先。新增一类活动的步骤:

1. 实现一个 `IActivityProvider`,推送自己的 `IslandActivity`
2. 在 `IslandWindow.xaml` 里为该活动类型加一个 `DataTemplate`
3. 在 `App.xaml.cs` 里用 `hub.AddProviderAsync(...)` 注册

## 路线图

- [x] App 通知:本地 HTTP 接入点(`POST /notify`)
- [x] Claude Code 会话状态(hooks + 本地接口)
- [x] 倒计时与定时提醒
- [ ] 长任务进度显示
- [ ] 歌词显示(SMTC 不提供歌词,需接入第三方歌词服务)
- [x] 多显示器选择

## 许可证

[MIT](LICENSE)
