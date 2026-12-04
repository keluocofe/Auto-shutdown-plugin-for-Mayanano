# MayeNano Blackout Timer

一个电脑自动关机 / 休眠 / 睡眠插件：既能接入 [MayeNano](https://github.com/25H/MayeNano) 的搜索栏调用，也能脱离宿主独立运行。搜索框里敲一句 `st hibernate 23:00 daily`，到点由 **Windows 计划任务** 执行休眠/睡眠/关机，关掉软件也照样生效。

> **两种用法**：接入 MayeNano 搜索栏（需要宿主，见下方安装）；或者直接运行 `payload\BlackoutTimer.exe`，不装宿主也能用（见[独立运行](#独立运行不装宿主)）。

- 一键全屏黑屏（点击任意位置或 `Esc` 退出）
- 定时睡眠 / 休眠 / 关机，支持每天重复
- 由系统计划任务触发，**不依赖后台常驻进程**，关闭宿主后依然生效
- 每次使用自动校对：任务丢失补建、被禁用或改时间自动纠正、遗留任务自动清理

| 项目      | 值                                                            |
| ------- | ------------------------------------------------------------ |
| 插件 ID   | `mn.cc.arae.BlackoutTimer`                                   |
| 版本      | 1.0.0.1                                                      |
| 平台      | Windows 10/11 x64                                            |
| 依赖宿主    | [MayeNano](https://github.com/25H/MayeNano) 7.0.1.261107 及以上 |
| License | [MIT](LICENSE)                                               |

## 目录

- [安装](#安装)
- [使用说明](#使用说明)
- [实现原理](#实现原理)
- [常见问题](#常见问题)
- [已知限制](#已知限制)

---

## 安装

1. 下载 Release 里的 `mn.cc.arae.BlackoutTimer.zip`。
2. 解压到 MayeNano 的插件目录，**文件夹名必须与 DLL 同名**（宿主只加载同名的 DLL，否则不会识别）：

```
<MayeNano 安装目录>\plugin\mn.cc.arae.BlackoutTimer\
├─ mn.cc.arae.BlackoutTimer.dll
├─ plugin.manifest.json
├─ icon.png
└─ payload\                # WinUI 3 界面与计划任务逻辑
   ├─ BlackoutTimer.exe
   └─ ...
```

3. 重启 MayeNano → **设置 → 插件** → 启用「黑屏与定时电源」。

> 从源码构建：克隆本仓库后运行 `pwsh -File scripts\build.ps1`，产物在 `dist\mn.cc.arae.BlackoutTimer\`，把整个文件夹复制到 `<MayeNano>\plugin\` 即可。构建环境需 Windows 10/11 x64、.NET 8 SDK、MinGW-w64（或 VS 2022 + C++ 桌面开发）。

### 独立运行（不装宿主）

从 Release 包解压出 `payload\` 文件夹，直接调用里面的 `BlackoutTimer.exe` 即可，不需要安装 MayeNano：

```bat
BlackoutTimer.exe --blackout                          立即全屏黑屏
BlackoutTimer.exe --schedule sleep 22:30              今晚 22:30 睡眠
BlackoutTimer.exe --schedule hibernate 23:00 --daily  每天 23:00 休眠
BlackoutTimer.exe --schedule shutdown 23:00 --daily   每天 23:00 关机
BlackoutTimer.exe --cancel                            取消定时
BlackoutTimer.exe --reconcile --show                  校对计划任务并显示窗口
BlackoutTimer.exe --settings                          打开设置窗口
```

`payload\` 里的 DLL 不能删，exe 依赖它们。想开机就能用，可以给 exe 建个快捷方式放在桌面或开始菜单；定时任务由 Windows 计划任务托管，设好之后关掉窗口也照常触发。

---

## 使用说明

### 搜索命令

在 MayeNano 主搜索框输入 `st` 开头的命令，选中结果回车即可（`bt` 为历史兼容前缀，效果相同；中文同义输入同样支持）。

```
st blackout                 立即全屏黑屏
st sleep 22:30              今天 22:30 睡眠
st shutdown 23:00 daily     每天 23:00 关机
st hibernate 07:30          明天 07:30 休眠（一次性）
st hibernate 23:00 daily    每天 23:00 休眠
st cancel                   取消定时并删除计划任务
st repair                   立即检查/修复计划任务、清理遗留任务
st settings                 打开设置窗口
```

### 参数规则

| 片段                     | 含义                                |
| ---------------------- | --------------------------------- |
| `sleep` / `睡眠`         | 定时睡眠（S0 低功耗待机）                    |
| `hibernate` / `休眠`     | 定时休眠（需系统启用休眠）                     |
| `shutdown` / `关机`      | 定时关机，预留 20 秒缓冲，可 `shutdown /a` 撤销 |
| `HH:MM`                | 24 小时制时间；省略时沿用上次设置                |
| `daily` / `每天`         | 每天重复；不写则只执行一次                     |
| `cancel` / `取消`        | 停止定时并删除计划任务                       |
| `repair` / `检查` / `修复` | 校对计划任务、清理遗留任务                     |
| `settings` / `设置`      | 打开图形设置窗口                          |

### 反馈与状态

- 只敲 `st` 回车时，首项是「打开设置」，避免误触全屏黑屏。
- 设置成功后弹窗约 3.5 秒，显示已设置的计划与注册结果。
- 已设定时，列表会出现只读状态项（如「当前定时：23:00 休眠（每天）」），副标题是计划任务的真实状态。
- 设置窗口内含「检查/修复计划任务」与「启用系统休眠」两个按钮。

### 定时到了会发生什么

到点由 Windows 计划任务拉起 `BlackoutTimer.exe`，执行对应电源动作并写日志后退出。

- **关闭 MayeNano 不影响定时**；注销/关机后任务仍在，下次登录后按计划继续。
- 一次性任务执行完标记为「已执行」，下次打开插件时自动删除该任务；`daily` 任务执行后保留，次日继续。

---

## 实现原理

整个插件分两层：**插件层**只把搜索命令翻译成一次进程调用，**应用层**负责界面、配置和计划任务。定时不靠常驻进程计时，而是写成 Windows 计划任务，所以关掉宿主照样触发。

```
MayeNano 搜索框  ── 输入 st hibernate 23:00 daily
       │
       ▼
mn.cc.arae.BlackoutTimer.dll          C++17 插件层（SDK v2）
       │  解析命令 → 写 settings.v2.json → 拉起 payload
       ▼
BlackoutTimer.exe                     C# / WinUI 3 应用层
       │  --schedule / --reconcile
       ▼
schtasks.exe ──写入──► 计划任务 MayeNano-BlackoutTimer
                              │  到点由系统触发
                              ▼
                     BlackoutTimer.exe --run-task hibernate
                              │
                              ▼
                     shutdown /h · SetSuspendState · shutdown /s /t 20
```

### 0. 宿主只加载与文件夹同名的 DLL

MayeNano 按 `<插件目录名>.dll` 查找插件入口，目录叫 `mn.cc.arae.BlackoutTimer`，DLL 就必须叫 `mn.cc.arae.BlackoutTimer.dll`。早期版本命名为 `p_BlackoutTimer.dll`，宿主完全不报错，只是静默不加载——这是最容易卡住的一步。

### 1. 搜索动作用 `Cmd` 而不是 `Run`

`searchItemAction` 的 `Run` 会按「可执行文件 + 参数」切分，payload 路径含空格（如 `D:\My Apps\MayeNano`）时会被截断成 `Code: 2 文件未找到`。改用 `Cmd`，把完整命令行交给宿主执行，并在末尾追加 ` & exit`，避免宿主用 `cmd /k` 留下一个黑窗口。

### 2. 定时交给计划任务，而不是进程内计时

最早的实现是让 payload 常驻内存计时，问题很直接：宿主一关，定时就没了；黑屏窗口起来之后计时还容易被系统挂起。改为写系统计划任务后，结束进程、关闭宿主都不影响，也顺带获得了「开机后仍然有效」的能力。

### 3. 签名幂等 + 自愈

每次执行任意 `st` 命令、打开设置、插件加载，都会静默跑一次 `--reconcile`：

- 把配置算成一个签名（动作 + 时间 + 是否每天 + payload 路径），写进任务 XML 的 `<Description>`；
- 读回任务的实际状态（`<StartBoundary>`、`<DaysInterval>`、`<Enabled>`），与期望值比对；
- 一致就什么都不做，不一致（或任务被删）才重建。

所以任务被任务计划程序禁用、被手动改了时间、被别家软件删掉，下次使用时会自动纠正回来，不需要用户干预。

### 4. 遗留任务清理

枚举全部计划任务，凡是描述里带 `MayeNano.BlackoutTimer`、或命令行指向本 payload 的旧任务（比如早期版本的 `BlackoutTimer`）一律删除，避免同一个时间点触发两次。注意 `schtasks` 返回的任务名带前导反斜杠（`\MayeNano-BlackoutTimer`），比对时必须先剥掉，否则会把刚建好的任务当成遗留任务删掉。

### 5. 三种电源动作与自动降级

| 动作 | 实现 | 说明 |
| --- | --- | --- |
| 休眠 | `shutdown /h`，失败退回 `SetSuspendState(true)` | 需要系统启用休眠 |
| 睡眠 | `SetSuspendState(false)` | S0 待机，最通用 |
| 关机 | `shutdown /s /t 20` | 20 秒缓冲，`shutdown /a` 可撤销 |

休眠是否可用用 `powrprof!IsPwrHibernateAllowed()` 判断。**不要用 `C:\hiberfil.sys` 是否存在来判断**——这是受保护的系统文件，普通权限下连 `Test-Path` 都返回 false，会把人骗成「本机不支持休眠」，导致休眠被静默降级成睡眠。API 不可用时才退回文件探测，且「拒绝访问」也算存在。

动作执行失败不会静默吞掉，原因写进 `last-error.txt`。

### 6. 配置双写与跨线程更新

配置同时写两处：宿主的键值存储（用于搜索列表显示）和 `%LOCALAPPDATA%\MayeNano\Plugins\mn.cc.arae.BlackoutTimer\settings.v2.json`（payload 读取）。写入用「临时文件 + 替换」的原子方式，并保留 `.bak`，避免写一半被读到。

payload 用 `FileSystemWatcher` 监听配置变化，但回调运行在后台线程，直接改 UI 会抛跨线程异常——而 WinUI 的异常在部分路径上会被静默吞掉，表现就是「设置改了但界面没反应」。所有回调都通过 `DispatcherQueue.TryEnqueue` 切回 UI 线程，并加 250ms 去抖合并连续写入。

### 7. `schtasks /XML` 输出是 UTF-16

`schtasks /Query /TN ... /XML` 的输出是 UTF-16LE。如果按 UTF-8 读，字符串之间会夹 `\0`，任何 `Contains` 比较都失败，结果是**每次校对都认为任务不对、每次都重建**。正确做法是读原始字节后按 BOM 解码。这个问题很隐蔽：功能看起来正常，只是任务被反复重建。

---

## 常见问题

日志与配置位于 `%LOCALAPPDATA%\MayeNano\Plugins\mn.cc.arae.BlackoutTimer\`：`settings.v2.json`（当前配置）、`task-status.txt`（最近校对结果）、`task.log`（完整记录）、`last-error.txt`（最近失败原因）。

| 现象         | 处理                                                                             |
| ---------- | ------------------------------------------------------------------------------ |
| 搜不到插件      | 确认已安装并运行 [MayeNano](https://github.com/25H/MayeNano)；检查目录名与 DLL 名是否一致；在设置中启用插件 |
| 设了定时但到点没反应 | 看 `task-status.txt` 是否 `registered=1`；执行 `st repair` 重建；确认任务未被任务计划程序禁用         |
| 休眠变成了睡眠    | 系统未启用休眠（`task.log` 会写明）；管理员执行 `powercfg /hibernate on`                         |
| 关机没执行      | 计划任务身份须为当前登录用户的 `InteractiveToken`（安装脚本已设置）                                    |

---

## 已知限制

- 计划任务以当前用户身份交互运行，**注销状态下不会执行**。
- 一次性任务若设定时间已过，自动顺延到次日同一时间。
- 休眠依赖固件与电源策略；部分虚拟机、精简系统、关闭休眠的机器只能睡眠。
- 关机预留 20 秒缓冲，需立即取消可用 `shutdown /a`。

## License

[MIT](LICENSE)
