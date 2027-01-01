## Netflow v0.6.5

**Netflow-v0.6.5-win-x64.zip** 为 Windows x64 发布包，包含一键安装器 `NetflowSetup.exe`、独立主程序 `Netflow.exe`、说明文档、签名证书与 SHA-256 校验清单。

- 默认安装位置：`%LOCALAPPDATA%\Programs\Netflow\`，无需管理员权限；安装后创建桌面/开始菜单快捷方式并注册开机自启，保留历史数据。
- 校验方式：解压后核对 `SHA256SUMS.txt`，并确认 `Netflow.exe` 与 `NetflowSetup.exe` 的 Authenticode 签名者均为 `CN=Netflow Local Publisher`。
- 安全提示：应用和安装器已做本机证书签名；自签名证书未受公开信任列表信任，其他电脑首次运行可能仍出现 SmartScreen 提示，请核对 SHA-256 后再运行。
- 旧版本：若从 v0.6.4 升级，请先退出旧版托盘程序后运行 `NetflowSetup.exe`，历史数据与设置会保留。

### 本版内容

- 新增自包含安装/卸载器：交互界面 + `--silent` 静默安装 / `--uninstall` 静默卸载（卸载保留 `%LOCALAPPDATA%\NetTrafficMeter\data.json`）。
- 应用与安装器均完成 Authenticode 签名（自签名证书，本机受信任）。
- 本版还包含累计用量异常修复、内置 Netflow 图标与品牌统一、深色托盘菜单与悬浮小窗优化。
- 版本显示更新为 v0.6.5；单元测试 30/30 通过。

### 校验

- `Netflow.exe` (218,552 bytes)：`4AEA501AFD037BB6AEBF7E61838B2F8C7050EA6057D479FACA31725ED1C137F8`
- `NetflowSetup.exe` (272,312 bytes)：`DAB2117D2C64FABD4FE6B00960F498271B645EFBED3B494D89A7644A9562708E`
- `Netflow-v0.6.5-win-x64.zip` (1,209,507 bytes)：`3A87F6EEA84E2112CD0BAC9EC2635418A6875F2C2EA9DDDBC8F0F850F91BCF57`

### 主要功能

按网络计量（Wi-Fi 按 SSID+BSSID 区分）、切换自动归档、自定义网络名称与悬停真实名称气泡、实时速率、四连接并发测速、流量哨兵限额与 Windows 系统通知、悬浮小窗、深色托盘菜单、连接历史、CSV 导出与 JSON 备份恢复。

详见仓库 README 与 docs 截图。
