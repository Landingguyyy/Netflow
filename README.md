# Netflow

> 一个常驻 Windows 系统托盘的本地网络流量监视器：回答“连手机热点（或任意网络）这段时间，电脑到底用了多少流量、网速怎么样？”

![Netflow v0.6.5 主界面](docs/screenshot-v0.6.5.png)

## 功能

- **后台计量**：每秒读取物理网卡累计收发字节数，关闭主窗口后继续在托盘运行；切换网络时自动归档上一次连接。
- **按网络记录**：Wi-Fi 以 `wifi:<SSID>@<BSSID>` 作为网络标识，同名不同热点/频段不会合并；有线按网卡标识统计。Wi-Fi 通过 WLAN API 读取 SSID 与 BSSID，自动识别当前承载默认路由的物理网卡。
- **主界面**：今日总用量、当前网络本次用量、实时上下行速率与趋势；历史网络列表只保留关键信息，今日用量与表头左对齐。
- **网络详情气泡**：悬停历史网络显示本次连接、上次连接时间/时长、累计与平均用量；同名热点在存在 AP 歧义时显示 `AP xx:xx:...`。
- **自定义网络名称**：右键网络名称或行任意位置 → 自定义名称 / 恢复真实名称 / 连接历史 / 设置流量限额 / 删除该网络。自定义名称后，悬停显示真实名称气泡。
- **连接历史**：按次列出连接开始/结束时间、时长、接收/发送/合计流量。
- **网络测速**：延迟探测、4 连接并发下载、上传参考测试；测速时会自动暂停刷新并显示进度。测速为手动触发，单次消耗约 5–40 MB（低流量模式约 5 MB）。
- **流量哨兵**：按单个网络或全部网络设置每日 / 每周 / 每月 / 自定义时间段限额；支持自定义月度账单日、预警比例（50% / 80% / 90% / 仅到额度时）、周期内用量预测、免打扰时段、每个周期各提醒一次。提醒通过 Windows 系统通知弹出；Windows 通知被关闭时降级为应用内 2 秒横幅。设置页会检测 Windows 通知开关并提供“打开系统通知设置”“发送测试通知”。
- **悬浮小窗**：置顶显示当前网络、上下行与今日流量，可拖动、点击 X 关闭，位置状态本地保存。
- **托盘**：悬停显示网络名、实时上下行、今日用量；图标以状态点区分连接/未连接；左键切换主窗口显示；右键菜单顶部显示网络、实时速率与今日/本次用量，并提供打开流量记录、测网速、设置、悬浮小窗、开机自启动、立即重新检测网络、打开数据目录、退出。
- **数据与备份**：导出 CSV 流量报表（全部 / 近 7 天 / 近 30 天）、备份与恢复 JSON；删除网络时同步清理该网络的日用量、小时分布、连接历史与专属限额规则。
- **本地优先**：不创建云账户、不上传任何流量记录；数据只写本机 `%LOCALAPPDATA%\NetTrafficMeter\data.json`（同目录自动保留 `.bak` 备份）。

## 界面

| 设置 · 常规 | 设置 · 通知与免打扰 |
| --- | --- |
| ![常规](docs/screenshot-v0.6.5-general.png) | ![通知](docs/screenshot-v0.6.5-notifications.png) |
| **设置 · 数据与备份** | **设置 · 关于** |
| ![数据](docs/screenshot-v0.6.5-data.png) | ![关于](docs/screenshot-v0.6.5-about.png) |

![悬浮小窗](docs/screenshot-v0.6.5-mini.png)

## 安装

1. 下载 Release 中的 `Netflow-v0.6.5-win-x64.zip` 并解压。
2. 运行 `NetflowSetup.exe`（下载包中同时包含独立主程序 `Netflow.exe`，便于免安装使用）。
3. 安装器默认安装到当前用户的 `%LOCALAPPDATA%\Programs\Netflow\`，**无需管理员权限**；安装后自动创建桌面与开始菜单快捷方式、注册开机自启，并在后台启动计量，保留已有历史数据。
4. 开机自启默认开启；可在托盘右键菜单或“设置 → 常规”中随时关闭。

支持 Windows 10 / 11（系统自带 .NET Framework 4.8 即可运行，不依赖 .NET 运行时安装包）。界面按 125% DPI 优化，其他缩放比例下列表与文字会自动适配。

### 静默安装 / 卸载

```powershell
NetflowSetup.exe --silent
NetflowSetup.exe --uninstall
```

- 静默安装成功退出码 0；失败退出码 1，并在 `%TEMP%\NetflowSetup-error.log` 写入原因。
- 卸载会停止程序，移除安装目录、桌面/开始菜单快捷方式和开机自启项，但**保留** `%LOCALAPPDATA%\NetTrafficMeter\` 下的流量历史数据。

### 关于 SmartScreen 与数字签名

v0.6.5 可执行文件与本安装器已使用自签名代码签名证书签名（证书指纹 `745A88998247B6B611DB6DE2533262C6771C727F`）。该证书未由商业 CA 颁发，**只在本机构建环境受信任**：其他电脑首次运行仍可能出现 Windows SmartScreen 提示；请核对下方 SHA-256 后选择继续。要彻底消除此提示，需要购买 publicly trusted 代码签名证书或向 Microsoft 提交信誉。

## 使用说明

- **开机自启**：安装后默认开启，后台启动时不弹主窗口；双击桌面快捷方式或左键单击托盘图标可唤出主界面。
- **切换热点**：自动保存上一条连接并归档会话；旧网络名称保留在历史列表。
- **网络名称**：右键任意网络名称 → “自定义名称”，保存后主界面与托盘显示自定义名称；鼠标悬停显示真实网络名称气泡；可在同一菜单恢复真实名称或删除该网络（当前正在使用的网络不可删除）。
- **流量哨兵**：设置 → 流量哨兵 → 新建限额，选择网络范围、周期、额度与预警比例；每日/每周/月度自动滚转，月度账单日可在“设置 → 常规”按 1–28 日调整。达到预警比例与用尽额度各提醒一次；免打扰时段内暂存，结束后补发且不消耗提醒次数。
- **数据目录**：`%LOCALAPPDATA%\NetTrafficMeter\data.json`，设置页显示当前路径并可直接打开；建议定期在“数据与备份”里导出 JSON 备份。

## 测速与计量口径

- **延迟**：对优选镜像发起 HTTP 小请求并取中位数扣除连接/TLS 开销，反映应用层可达延迟；不是 ICMP ping，通常略高于 ping。
- **下载**：在阿里云/清华/腾讯/华为等公共镜像中先用 64 KB 延迟探测选出最快节点，再以 4 路并发连接持续约 8 秒计算 Mbps（1 Mbps = 10⁶ bit/s）。下载结果为保守下限，受测速节点容量、距离和当前 Wi-Fi 共享影响。
- **上传**：公共 echo 节点（httpbingo / postman-echo）仅作为参考值，容易受节点自身限速影响；主要看下行即可。
- **流量计量**：读取物理网卡累计收发字节，包含局域网与协议开销、重传等，与手机运营商结算口径可能存在差异；为电脑网卡口径的近似值。
- 同一热点下所有进程合并统计，暂无进程级流量。

## 从源码构建

环境：Windows + .NET Framework 4.x（`C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe`）+ PowerShell。

```powershell
# 1. 编译主程序到 bin\Netflow.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 2. 运行 30 项单元测试
powershell -ExecutionPolicy Bypass -File .\test.ps1

# 3. 生成自包含安装器 bin\NetflowSetup.exe（内嵌主程序）
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1

# 4. 可选：创建/信任本机自签名证书并签名（本机调试发布用）
powershell -ExecutionPolicy Bypass -File .\sign.ps1 -TrustLocal
powershell -ExecutionPolicy Bypass -File .\sign.ps1 -ExePath .\bin\NetflowSetup.exe
```

`build.ps1` 会把 `assets\netflow.ico` 嵌入主程序并设置版本为 v0.6.5；`sign.ps1` 默认先签 `bin\Netflow.exe`，可用 `-ExePath` 指定安装器；证书导出到 `release\Netflow-CodeSigning.cer`。

## v0.6.5 发布验证

- 主程序：`bin\Netflow.exe`，218,552 字节，文件版本 0.6.5.0，SHA-256 `4AEA501AFD037BB6AEBF7E61838B2F8C7050EA6057D479FACA31725ED1C137F8`，签名校验通过。
- 安装器：`bin\NetflowSetup.exe`，272,312 字节，内嵌上述主程序，SHA-256 `DAB2117D2C64FABD4FE6B00960F498271B645EFBED3B494D89A7644A9562708E`，签名校验通过。
- 单元测试：30 / 30 通过（样本基线、增量累计、会话归档、跨日分桶、网络切换、计数回退、同 SSID 换网卡、数据保存/损坏恢复、备份导入、限额预警与周期、账单日与预测、BSSID 键与旧数据迁移、托盘提示与菜单摘要等）。
- 安装器实测：交互安装、静默安装（退出码 0）、静默卸载（退出码 0，历史数据保留）、升级重装（退出码 0，历史数据保留）；安装后桌面/开始菜单快捷方式、`HKCU\...\Run\NetTrafficMeter` 开机自启、`HKCU\...\Uninstall\Netflow` 卸载项、文件签名与版本均正确；安装出的程序启动后无网络标记（Zone.Identifier）。
- 界面实测：主界面、气泡、历史、设置各页、悬浮小窗、暗色托盘菜单与悬停提示正常。

## 仓库结构

```
assets/       应用图标（netflow.ico / netflow.png）
docs/         README 截图（全部使用脱敏演示数据）
installer/    Setup.cs：自包含 WinForms 安装/卸载器
src/
  Core/       Models、UsageTracker、QuotaEvaluator、TrayFormatter 等核心逻辑
  Platform/   WLAN API 采样、开机自启
  Service/    TrafficService：采样、存档、提醒、导出/导入
  UI/         主界面、设置、悬浮小窗、对话框、主题与控件
tests/        NetTraffic.Tests.cs（30 项单元测试）
tools/        IconGen.cs：生成 Windows 多尺寸 ICO 的辅助程序
build.ps1 / build.cmd / build-installer.ps1 / sign.ps1 / test.ps1 / test.cmd
```

## 已知限制与后续方向

- 统计的是整块网卡的流量，不是单进程流量；若需要按应用拆分，需要引入 ETW 等更重的方案。
- 同名 Wi-Fi 已按 BSSID 区分，但同一网络下不同频段/路由器带来的历史条目增多属于预期行为。
- 上传测速仅作参考；延迟与下载对已选镜像敏感，未来可增加自定义测速节点。
- 提醒依赖 Windows 系统通知；系统通知关闭时仅能显示应用内 2 秒横幅。
- 当前代码签名为自签名证书，公开发布前建议配置受信任的代码签名证书。

## 隐私

所有统计只保存在本机，不包含账号、云端同步或遥测；仓库中的截图与示例文本均使用脱敏演示数据。
