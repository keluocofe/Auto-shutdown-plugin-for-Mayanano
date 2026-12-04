# MayeNano Blackout Timer

给 [MayeNano](https://www.mayenano.com) 做的「黑屏 + 定时电源」插件：搜索框里敲一句 `st hibernate 23:00 daily`，到点由 **Windows 计划任务** 执行休眠/睡眠/关机，关掉软件也照样生效。

- 一键全屏黑屏（点击任意位置或 `Esc` 退出）
- 定时睡眠 / 休眠 / 关机，支持每天重复
- 定时写入系统计划任务，**不依赖后台常驻进程**
- 每次使用自动校对：任务丢了补建、被禁用或改时间自动纠正、历史遗留任务自动清理
- 休眠不可用时会明确提示并降级为睡眠，不会到点什么都不发生

> 插件 ID：`mn.cc.arae.BlackoutTimer` ｜ 版本：1.0.0.1 ｜ 平台：Windows 10/11 x64 ｜ 实测宿主：MayeNano 7.0.1.261107

---

## 目录

- [安装](#安装)
- [使用教程](#使用教程)
- [实现原理](#实现原理)
- [项目结构](#项目结构)
- [从源码构建](#从源码构建)
- [排错](#排错)
- [已知限制](#已知限制)

---

## 安装

### 方式一：直接放入插件目录（推荐）

1. 下载 Release 里的 `mn.cc.arae.BlackoutTimer.zip`；
2. 解压到 MayeNano 的插件目录，保持文件夹名与 DLL 同名：

```
<MayeNano 安装目录>\plugin\mn.cc.arae.BlackoutTimer\
├─ mn.cc.arae.BlackoutTimer.dll
├─ plugin.manifest.json
├─ icon.png
├─ README.md
└─ payload\                     # WinUI 3 界面与计划任务逻辑
   ├─ BlackoutTimer.exe
   └─ ...
```

> ⚠️ **宿主只加载与插件目录同名的 DLL**。目录叫 `mn.cc.arae.BlackoutTimer`，DLL 就必须是 `mn.cc.arae.BlackoutTimer.dll`，否则插件不会被读取。

3. 重启 MayeNano → **设置 → 插件** → 启用「黑屏与定时电源」。

### 方式二：从源码构建

见 [从源码构建](#从源码构建)，构建脚本会直接产出 `dist\mn.cc.arae.BlackoutTimer\` 整个插件目录。

---

## 使用教程

### 1. 搜索命令

在 MayeNano 主搜索框输入 `st` 开头的一串命令，选中结果回车即可。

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

中文同义输入也支持：

```
st 黑屏        st 睡眠 22:30      st 关机 23:00 每天
st 休眠 07:30  st 取消           st 检查            st 设置
```

`bt` 前缀为历史兼容写法，效果与 `st` 相同。

### 2. 参数规则

| 片段 | 含义 |
|---|---|
| `sleep` / `睡眠` | 定时睡眠（S0 低功耗待机） |
| `hibernate` / `休眠` | 定时休眠（需系统启用休眠） |
| `shutdown` / `关机` | 定时关机，预留 20 秒缓冲，可 `shutdown /a` 撤销 |
| `HH:MM` | 24 小时制时间；省略时沿用上次设置的时间 |
| `daily` / `每天` / `每日` | 每天重复；不写则只执行一次 |
| `cancel` / `取消` | 停止定时并删除计划任务 |
| `repair` / `check` / `检查` / `修复` | 校对计划任务、清理遗留任务 |
| `settings` / `设置` | 打开图形设置窗口 |

### 3. 反馈与状态

- 输入 `st` 后列表首项是 **打开设置**（避免只敲 `st` 回车误触全屏黑屏）。
- 设置成功后弹窗约 3.5 秒，显示「已设置：休眠 23:00 · 每天」以及计划任务的注册结果。
- 已设置定时时，列表里会出现只读状态项「当前定时：23:00 休眠（每天）」，副标题是计划任务的**真实状态**（来自 `task-status.txt`）。
- 设置窗口里有 **检查/修复计划任务** 与 **启用系统休眠** 两个按钮。

### 4. 定时到了会发生什么

```
到点 → Windows 计划任务触发 → BlackoutTimer.exe --run-task hibernate
     → 执行 shutdown /h → 写 task.log → 进程退出
```

- **关闭 MayeNano 不影响定时**，注销/关机后任务仍在（下次登录后按计划继续）。
- 一次性任务执行完会把配置标记为「已执行」，下次打开插件时自动删除该任务。
- `daily` 任务执行后保留，次日同一时间继续。

---

## 实现原理

### 总体结构

```mermaid
flowchart LR
    U[用户输入 st ...] --> H[MayeNano 宿主]
    H -->|搜索回调| P[插件 DLL<br/>mn.cc.arae.BlackoutTimer.dll]
    P -->|Cmd 动作拉起| A[payload<br/>BlackoutTimer.exe]
    A -->|schtasks /Create /XML| T[计划任务<br/>MayeNano-BlackoutTimer]
    T -->|到点执行| R[BlackoutTimer.exe --run-task]
    R -->|shutdown /h · SetSuspendState · shutdown /s| S[系统电源动作]
    A -.读写.-> C[(settings.v2.json<br/>task-status.txt / task.log)]
```

分两层：

| 层 | 技术 | 职责 |
|---|---|---|
| 插件层 | C++17（MayeNano Plugin SDK v2） | 注册搜索关键字、解析命令、拉起 payload |
| 应用层 | C# / .NET 8 + WinUI 3 | 黑屏窗口、设置界面、计划任务维护、电源动作 |

### 1. 插件如何被宿主识别

MayeNano 的插件是一个导出 `_MN_Info` 的 DLL，宿主加载时调用它拿到元信息与通知回调：

```cpp
__MN_PLUGIN_IN__ mn::_PLUGIN_INFO _MN_Info(void* fn, void* ctx) {
    mn::_MN_API_FN = reinterpret_cast<mn::PFN_API_FN>(fn);   // 宿主注入的 API 表
    mn::_MN_CTX = ctx;

    return {
        MN_SDK_VERSION,
        "黑屏与定时电源",                    // 名称
        "命令：st sleep/shutdown/hibernate ...", // 描述
        "1.0.0.1", "WorkBuddy", "", "",      // 版本 / 作者 / 邮箱 / 主页
        mn::code::type::Search,              // 插件类型：搜索
        Notify                                // 通知回调
    };
}
```

`Notify` 处理宿主发来的生命周期消息：`Load` / `Enable` / `Disable` / `Destroy` / `Open_Option` / `Search_Init`。其中 `Search_Init` 拿到 `_SEARCH_INFO*`，用它注册关键字与回调：

```cpp
info->keys  = "st\0bt\0黑屏\0定时\0电源\0关机\0休眠\0睡眠\0取消\0修复\0\0";
info->fn    = [](prefix, key, key_low) { /* 返回结果项数组 */ };
```

回调里把用户输入解析成「动作 + 时间 + 是否每天」，返回一条可点击的结果项。

### 2. 为什么用 `Cmd` 动作而不是 `Run`

结果项的动作是 `searchItemAction::Cmd`，宿主用 `cmd /k` 执行整条命令。早期用 `Run` 时，含空格的路径被当成文件名，直接报「文件未找到」；而 `cmd /k` 执行完不关窗口，又会留一个黑框。现在的命令串是：

```
cmd.exe /d /c start "" "<payload>" --schedule hibernate 23:00 --config "<cfg>" & exit
```

- `start` 让 payload 独立于宿主控制台运行，插件退出/宿主重启都不影响它；
- 末尾 `& exit` 让宿主那层 `cmd /k` 立即退出，**不留黑框**；
- 不用 `start /min`，否则设置窗口会被最小化。

### 3. 定时为什么交给计划任务

最初的做法是 payload 常驻、进程内计时。问题是宿主结束 payload、或用户关掉软件后，定时就消失了——所谓「设了休眠却没执行」。

现在改成注册系统计划任务，由 Windows 负责到点拉起进程：

| 项 | 值 |
|---|---|
| 任务名 | `MayeNano-BlackoutTimer` |
| 触发 | `TimeTrigger`（一次性）或 `CalendarTrigger + DaysInterval=1`（每天） |
| 动作 | `BlackoutTimer.exe --run-task <action> --config "<settings.v2.json>"` |
| 身份 | 当前登录用户，`InteractiveToken` + `LeastPrivilege`（否则无法执行电源动作） |
| 其他 | `IgnoreNew`、`StartWhenAvailable`、`ExecutionTimeLimit=PT5M`、不因电池停止 |

任务用 `schtasks /Create /XML` 写入，XML 由代码生成（便于精确控制上述设置）。

### 4. 幂等与自愈：签名比对

每次校对都会重算期望值，写进任务描述：

```
MayeNano.BlackoutTimer sig=<FNV1a(action|time|daily|payload路径|配置路径)>
             action=hibernate time=23:00 daily=1
```

判断任务是否「还对」的三条：签名一致、未被禁用、`StartBoundary` 时间正确。任一不符就重建。

这样带来三种自愈：

- 用户在任务计划程序里**禁用了任务** → 下次校对重新启用（重建）；
- 时间被外部**改掉** → 改回配置里的时间；
- 任务被**删掉** → 补建。

> 踩坑：`schtasks /Query /XML` 输出是 **UTF-16LE + BOM**。用 `StandardOutputEncoding = UTF8` 读会得到夹着 `\0` 的乱码，签名永远比对失败，任务被无限重建。现在改为读原始字节、按 BOM（并辅以 NUL 字节比例）解码。

### 5. 遗留任务清理

历史上插件建过的旧任务（改名、旧版本）会残留。校对时枚举全部任务：

```
schtasks /Query /FO CSV /NH   → 名字含 blackout / mayenano / 电源
                              → 查详情，描述带 MayeNano.BlackoutTimer 标记
                                 或命令行指向本插件 payload
                              → 才删除
```

枚举出的名字带前导 `\`（`\MayeNano-BlackoutTimer`），比较前要归一化，否则会把当前任务自己删掉。

### 6. 电源动作

| 动作 | 实现 | 说明 |
|---|---|---|
| 休眠 | `shutdown /h`，失败退回 `SetSuspendState(true,...)` | 先执行再校验 |
| 睡眠 | `SetSuspendState(false,...)`，失败退回 `rundll32 powrprof.dll,SetSuspendState` | S0 机型上更可靠 |
| 关机 | `shutdown /s /t 20 /f` | 20 秒缓冲，可 `shutdown /a` 撤销 |
| 自检 | 只写日志 | 用于验证「到点真的会触发」 |

休眠可用性判断用 `powrprof!IsPwrHibernateAllowed()`，而不是看 `C:\hiberfil.sys`——该文件是受保护的系统文件，普通权限下连存在性都查不到，按文件判断会把支持的机器误判成「不支持」，于是休眠被静默降级成睡眠。

到点执行前会先写盘（`lastFiredDate`、一次性任务置 `scheduleEnabled=false`），因为休眠/关机一旦生效，进程就来不及再写配置了。

### 7. 配置与跨进程同步

两份存储，按 `updatedAt` 取较新的一份，软件升级不丢配置：

- 宿主键值对（MayeNano 插件配置）
- `%LOCALAPPDATA%\MayeNano\Plugins\mn.cc.arae.BlackoutTimer\settings.v2.json`

写盘用「临时文件 + Move 覆盖」保证原子性，并保留 `.bak`。payload 用 `FileSystemWatcher` 监听配置文件变化，事件在后台线程触发，必须 `DispatcherQueue.TryEnqueue` 切回 UI 线程再更新界面——早期漏了这一步，跨线程改界面抛的异常被静默吞掉，表现就是「设置了但界面/任务没变化」。

---

## 项目结构

```
.
├─ SDK/
│  └─ SDK_MN.hpp                 # MayeNano 插件 SDK v2 头文件
├─ src/
│  ├─ MayeNanoPlugin/            # 插件层（C++，输出 mn.cc.arae.BlackoutTimer.dll）
│  │  ├─ p_BlackoutTimer.cpp     # _MN_Info 入口
│  │  ├─ src/PluginCore.cpp      # 生命周期：加载/启用/停用时校对计划任务
│  │  ├─ src/SearchCommands.cpp  # 命令解析与搜索结果
│  │  ├─ src/ProcessRunner.cpp   # 拉起/结束 payload，构造 Cmd 命令串
│  │  ├─ src/ConfigStore.cpp     # 宿主配置读写
│  │  ├─ plugin.manifest.json    # 插件清单
│  │  └─ README.md               # 随插件分发的功能说明
│  └─ BlackoutTimer/             # 应用层（C# / WinUI 3）
│     ├─ App.xaml.cs             # 启动模式分发（黑屏/设置/定时/取消/校对/执行）
│     ├─ CliOptions.cs           # 命令行解析
│     ├─ TaskScheduler.cs        # 计划任务创建/校验/自愈/清理
│     ├─ PowerActions.cs         # 睡眠/休眠/关机
│     ├─ Hibernation.cs          # 休眠可用性检测与启用
│     ├─ SharedConfig.cs         # 配置文件（原子写、迁移）
│     ├─ MainWindow.xaml(.cs)    # 设置界面
│     └─ BlackoutWindow.xaml(.cs)# 全屏黑屏窗口
├─ scripts/
│  └─ build.ps1                  # 一键构建 + 组装 dist
└─ dist/                         # 构建产物（未纳入版本库）
```

---

## 从源码构建

环境：

- Windows 10/11 x64
- .NET 8 SDK
- Windows App SDK（`Microsoft.WindowsAppSDK`，dotnet 还原时自动获取）
- MinGW-w64（编译插件 DLL）；或 Visual Studio 2022 + C++ 桌面开发

一键构建：

```powershell
pwsh -File scripts\build.ps1
```

脚本会：编译 payload → 编译 DLL → 组装 `dist\mn.cc.arae.BlackoutTimer\` → 打包 zip。把 `dist` 里的整个文件夹复制到 `<MayeNano>\plugin\` 下即可。

手动构建：

```powershell
# payload
dotnet build src\BlackoutTimer\BlackoutTimer.csproj -c Release

# 插件 DLL（在 src\MayeNanoPlugin 下执行）
g++ -std=c++17 -O2 -DUNICODE -D_UNICODE -shared `
    -static -static-libgcc -static-libstdc++ -Wall `
    -I. -I.. p_BlackoutTimer.cpp src\ConfigStore.cpp src\ProcessRunner.cpp `
    src\PluginCore.cpp src\SearchCommands.cpp `
    -o mn.cc.arae.BlackoutTimer.dll `
    -lshell32 -ladvapi32 -luser32 -lole32
```

---

## 排错

| 文件 | 用途 |
|---|---|
| `%LOCALAPPDATA%\MayeNano\Plugins\mn.cc.arae.BlackoutTimer\settings.v2.json` | 当前配置（动作、时间、是否每天、是否启用） |
| `...\task-status.txt` | 最近一次校对结果：`state` / `registered` / `next` / `stale` / `summary` |
| `...\task.log` | 任务创建、清理、执行、失败的完整记录 |
| `...\last-error.txt` | 最近一次执行失败原因（成功后自动删除） |

常用排查命令：

```powershell
# 查看计划任务
schtasks /Query /TN MayeNano-BlackoutTimer /FO LIST /V

# 手动触发一次校对（会显示结果窗口）
& "<插件目录>\payload\BlackoutTimer.exe" --reconcile --show
```

| 现象 | 原因与处理 |
|---|---|
| 搜不到插件 | 目录名与 DLL 名不一致；或宿主未启用插件 |
| 敲命令弹出黑框又消失 | 旧版本用 `cmd /k` + `start /min`；升级到当前版本 |
| 设了定时但到点没反应 | 看 `task-status.txt` 是否 `registered=1`；`st repair` 重建；确认任务未被任务计划程序禁用 |
| 休眠变成了睡眠 | 系统未启用休眠（`task.log` 会写明）；管理员执行 `powercfg /hibernate on` |
| 关机没执行 | 计划任务身份必须是当前登录用户的 `InteractiveToken`（脚本已设置） |

---

## 已知限制

- 计划任务以当前用户身份交互运行，**注销状态下不会执行**。
- 一次性任务若设定的时间已过，会自动顺延到次日同一时间，避免创建永不触发的任务。
- 休眠依赖固件与电源策略；部分虚拟机、精简系统、关闭休眠的机器只能睡眠。
- 关机预留 20 秒缓冲，需要立刻取消可用 `shutdown /a`。

---

## License

[MIT](LICENSE)
