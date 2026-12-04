# 黑屏与定时电源插件功能说明

## 功能

- 一键全屏黑屏：点击任意位置或按 `Esc` 解除，鼠标光标会自动恢复。
- 定时睡眠、休眠、关机，可设置每天重复；定时由 **Windows 计划任务** 执行，不依赖 MayeNano 或本插件常驻进程。
- 每次使用（插件加载、执行命令、打开设置）都会自动校对计划任务：任务丢失会自动补建，被外部禁用或改时间会自动纠正。
- 自动检查并清理历史上遗留的电源定时任务（旧的 `BlackoutTimer` 任务等）。
- 取消定时任务。
- 打开插件设置窗口。

## 启用

1. 启动 MayeNano。
2. 进入 **设置 → 插件**，启用 **黑屏与定时电源**。
3. 在主窗口直接输入命令即可搜索。

## 搜索命令格式

在 MayeNano 搜索框输入以下任一形式：

```text
st
st blackout
st sleep 22:30
st shutdown 23:00
st hibernate 07:30 daily
st cancel
st repair
st settings
```

也支持中文：

```text
st 黑屏
st 睡眠 22:30
st 关机 23:00
st 休眠 07:30 每天
st 取消
st 检查
st 设置
```

原 `bt` 前缀仍然兼容，例如 `bt shutdown 23:00` 与 `st shutdown 23:00` 效果相同；新用法请以 `st` 为主。

### 参数说明

| 参数 | 说明 |
|---|---|
| `blackout` / `黑屏` | 立即进入全屏黑屏 |
| `sleep HH:MM` / `睡眠 HH:MM` | 设置定时睡眠 |
| `shutdown HH:MM` / `关机 HH:MM` | 设置定时关机 |
| `hibernate HH:MM` / `休眠 HH:MM` | 设置定时休眠（需系统已启用休眠，见下文） |
| `daily` / `每天` / `每日` | 每天重复执行；不写则只执行一次 |
| `cancel` / `取消` | 取消定时并删除计划任务 |
| `repair` / `check` / `检查` / `修复` | 立即校对/重建计划任务并清理遗留任务 |
| `settings` / `设置` | 打开插件设置窗口 |

时间也可省略，省略时使用上次设置的时间。

## 执行方式（重要）

定时不再是“进程里数秒”，而是写入 Windows 计划任务：

| 项目 | 值 |
|---|---|
| 任务名 | `MayeNano-BlackoutTimer` |
| 触发 | 指定时间；加了 `daily` 则每天同一时间 |
| 动作 | `BlackoutTimer.exe --run-task sleep/hibernate/shutdown` |
| 运行身份 | 当前登录用户（交互式），因此可以真正执行电源动作 |

因此：

- **关闭 MayeNano 不影响定时**，到点由系统直接执行。
- 每天任务触发后保留；一次任务触发后会写回“已执行”，下次校对时删除任务。
- 每次插件加载、执行 `st` 命令、打开设置都会自动校对一遍；任务被禁用、时间被改掉、任务被删除都会自动修复，并顺带清理历史遗留的电源任务。
- `st repair` 可以手动强制检查一次，并在设置窗口中看到结果。

## 执行反馈

- 执行任何 `st` 命令都不会再弹出命令行窗口，后台启动，命令结束即退出。
- 设置成功后，插件会短暂显示主窗口约 3 秒，状态栏显示“已设置：休眠 23:59 · 每天”，并显示计划任务是否注册成功。
- 输入 `st` 后，列表中的 **当前定时：23:59 休眠（每天）** 是只读状态项，副标题会显示计划任务的真实状态。
- 设置窗口中可以看到计划任务状态，并提供 **检查/修复计划任务** 与 **启用系统休眠** 两个按钮。
- 黑屏界面中央有极淡的提示文字“黑屏模式 / 点击任意位置或按 Esc 退出”，避免和黑底命令行窗口混淆。

### 常用示例

```text
st blackout              立即黑屏
st sleep 22:30           今天 22:30 睡眠
st shutdown 23:00 daily  每天 23:00 关机
st hibernate 07:30       07:30 休眠（一次）
st cancel                取消定时任务
st repair                检查/修复计划任务并清理遗留任务
st settings              打开设置
```

## 休眠说明

休眠需要系统盘存在 `hiberfil.sys`（部分虚拟机、精简系统或关闭了休眠的机器没有该文件）。
插件会在设置时检测并提示；到点若仍不可用，**会自动降级为睡眠**，不会出现“到点什么都不发生”。
需要真休眠时，在设置窗口点击 **启用系统休眠（需管理员）**，或用管理员终端执行：

```powershell
powercfg /hibernate on
```

执行结果会写进 `task.log`，失败原因写进 `last-error.txt`。

## 排查

| 文件 | 用途 |
|---|---|
| `%LOCALAPPDATA%\MayeNano\Plugins\mn.cc.arae.BlackoutTimer\settings.v2.json` | 插件配置 |
| `...\task-status.txt` | 最近一次校对结果（`state`/`registered`/`next`/`summary`） |
| `...\task.log` | 任务创建、清理、执行记录 |
| `...\last-error.txt` | 最近一次执行失败原因（成功后自动删除） |

命令行查看任务：

```powershell
schtasks /Query /TN MayeNano-BlackoutTimer /FO LIST /V
```

## 配置存储

配置文件：

```text
%LOCALAPPDATA%\MayeNano\Plugins\mn.cc.arae.BlackoutTimer\settings.v2.json
```

同时会写入 MayeNano 宿主配置，两份配置按 `updatedAt` 选择较新的一份，软件升级后不会丢失。

## 注意事项

- 计划任务以当前用户身份交互运行，需要该用户已登录；注销状态下不会执行。
- 禁用插件会同时删除计划任务，避免“以为关了却还在执行”。
- 如果搜索不到插件，请确认插件目录名为 `mn.cc.arae.BlackoutTimer`，DLL 名为 `mn.cc.arae.BlackoutTimer.dll`。

## 源码位置

本插件源码只维护在仓库 `src/` 下：

```text
src/MayeNanoPlugin/    # C++ 插件（Search 类型）
src/BlackoutTimer/     # WinUI 3 payload（黑屏、设置界面、计划任务维护）
```

编译：

```powershell
# payload（需要 .NET 8 SDK + Windows App SDK）
dotnet build src\BlackoutTimer\BlackoutTimer.csproj -c Release

# 插件 DLL（MinGW-w64）
g++ -std=c++17 -O2 -DUNICODE -D_UNICODE -shared -static -static-libgcc -static-libstdc++ `
  -I. -I.. p_BlackoutTimer.cpp src\*.cpp `
  -o ..\..\plugin\mn.cc.arae.BlackoutTimer\mn.cc.arae.BlackoutTimer.dll `
  -lshell32 -ladvapi32 -luser32 -lole32
```
