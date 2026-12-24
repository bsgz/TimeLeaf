# 时叶 · TimeLeaf

Windows 桌面应用与网页使用时长统计工具。区分窗口打开、获得焦点、后台和桌面时间；支持浏览器网站明细、Windows 使用时长通知、加密备份与恢复、可自定义范围的明文统计导出，以及 MCP / REST 只读查询。

**版本 3.6.0** · Windows 10/11 x64 · C# / WPF · Manifest V3 · MCP stdio · REST API

## 发行文件

| 文件 | 说明 |
| --- | --- |
| `TimeLeaf-Setup-3.6.0.exe` | 安装版，内置 .NET 运行库，默认请求管理员权限 |
| `TimeLeaf-Setup-3.6.0-NoRuntime.exe` | 精简安装版，不内置运行库，需预先安装 .NET 9 Desktop Runtime 和 ASP.NET Core Runtime 9（x64） |
| `TimeLeaf-Portable-3.6.0-Runtime.zip` | 便携版，内置运行库；解压后运行 `TimeLeaf.exe`，普通用户权限 |
| `TimeLeaf-Portable-3.6.0-NoRuntime.zip` | 便携版，不内置运行库；运行要求同精简安装版 |
| `TimeLeaf-Browser-1.0.0.zip` | Chrome / Edge 浏览器助手扩展 |

升级安装版前请先从托盘选择 **退出并停止记录**，并停止使用旧 MCP 进程的客户端。支持从 3.1.0 至 3.2.2 的已安装版本原目录覆盖升级。自行构建的程序默认无数字签名。

## 界面
<img width="1066" height="793" alt="image" src="https://github.com/user-attachments/assets/a9e31a30-7a71-494d-97bd-4b535090768c" />
<img width="1066" height="793" alt="image" src="https://github.com/user-attachments/assets/3af71663-3703-4a2c-b134-e9c51741c177" />
<img width="1066" height="793" alt="image" src="https://github.com/user-attachments/assets/4759b857-dfbe-4f8b-b186-ddf15371b72f" />
<img width="1066" height="793" alt="image" src="https://github.com/user-attachments/assets/15522987-e581-4b58-b4cc-1e4f9ad3986a" />
<img width="658" height="80" alt="image" src="https://github.com/user-attachments/assets/1979662e-3cb2-4cb2-8aef-9794ed3949c5" />

## 功能

- **可热切换皮肤**：内置「晨雾玻璃」「蔚蓝档案」「终末地」三套皮肤。「晨雾玻璃」保留原有毛玻璃、自定义背景和中性配色；「蔚蓝档案」采用藏青与天蓝按钮、黄色强调、几何网格背景、简洁白卡和独立主标题标志；「终末地」采用纸白与墨色、单一酸性黄强调色、深色顶栏、直角面板、细线分区、等高线纸面与等宽数字。皮肤以标准化 JSON Token 清单定义，保存在 `preferences.json`，在「设置 → 界面皮肤」中切换立即生效，无需重启。支持导入 `.leafskin` / JSON 皮肤包、导出当前皮肤；开发规范见 [SKIN_DEVELOPMENT.md](SKIN_DEVELOPMENT.md)。
- **界面重构**：采用中性灰白表面、单一深绿色强调色、统一的 8px 间距节奏、等宽指标卡片、等宽数字与更细的图表柱，移除非必要的彩色描边、短语重复和默认日期控件。
- **低内存后台运行**：隐藏到托盘或最小化后释放界面列表、图表和背景缓存，并调用 Windows 工作集回收；重新打开窗口会自动恢复，不影响统计、浏览器同步和通知。
- **使用概览**：本次开机清醒时间、所选时段已记录时间、焦点时间、桌面/无焦点时间、分时分布与焦点排行。
- **应用运行明细**：按窗口统计打开、焦点、后台时长及占比；支持搜索、排序、右键修改显示名称；浏览器应用可展开查看具体网站使用时长。时间范围支持日、周、月、年和精确到分钟的任意自定义区间。
- **使用时长通知**：通过 Windows 通知中心显示，包含本次开机清醒时长与今日累计记录时长。可开启/关闭并自定义通知间隔（1–1440 分钟）；以清醒时间计算，睡眠期间不触发。
- **自动加密备份**：即时导出/导入 `.tleaf` 加密备份；支持设置自动备份间隔（5–43200 分钟）和保留备份数量（1–100 份），自动删除更早的自动备份。日常备份使用 AES-256-GCM 透明加密，随机密钥由 Windows 当前用户 DPAPI 自动保护，无需设置或输入密码；其他软件读取备份文件只能看到密文。需要迁移到另一台电脑或另一个 Windows 用户时，使用「导出跨设备备份」，设置迁移密码后在新设备导入。备份不包含 API 令牌、浏览器配对码、连接证书和备份密钥。
- **明文导出**：支持 JSON 和 CSV，可自定义起止时间（最长 10 年）。CSV 使用 UTF-8 BOM 方便 Excel 打开。明文文件包含应用名称、使用时长和网站域名，不包含连接令牌；分享前请检查内容。
- **浏览器扩展**：只同步前台普通网页域名，不上传完整 URL、标题、正文或 Cookie。详见[浏览器说明](LeafBrowser/README.md)。
- **接口**：只读 HTTP API（本机 `127.0.0.1:47831`，可选私有局域网 HTTPS `47832`）和只读 MCP stdio 工具 `usage`。详见[接入指南](LeafSetup/Guide.md)与[OpenAPI](LeafSetup/openapi.json)。

## 便携版

便携版为 ZIP 包，解压后运行包内的 `TimeLeaf.exe`，无须安装，也不会写入系统启动项或卸载注册表。便携版以普通用户权限启动，统计日志、偏好、备份密钥、背景和加密备份都保存在程序目录的 `Data` 文件夹；如果 `Data` 写入失败会改用同级的 `Data-Backup`。升级时请保留 `Data` 文件夹。详见包内 `Portable-README.txt`。

带运行库的便携包可直接在不含 .NET 9 的 Windows x64 上运行；不带运行库的便携包要求系统已安装 .NET 9 Desktop Runtime 和 ASP.NET Core Runtime 9（x64）。完整版安装包与精简安装包使用同一安装目录，如需从内置运行库版本切换到精简版，请先卸载再安装（个人记录会保留）。

## 如何计时

- 仅统计打开的应用窗口。多个同名进程的窗口合并；最小化、被遮挡但未获焦点的窗口计作后台，纯托盘与无窗口进程不计。后台 = 打开 − 焦点；不同应用的打开时间可重叠。
- 无焦点、桌面和锁屏归入无焦点。睡眠及休眠时暂停。没有键鼠活动但窗口仍在前台时，仍按焦点计时。受保护窗口和部分特殊宿主窗口可能无法识别。
- 开机时间按 Windows 内核清醒时间计算；历史从开始采集时累计。日志按本地日期分片，查询使用左闭右开时间范围。

## 从源码构建

在 Windows x64 的交互桌面上安装 .NET 9 SDK、Python 3.10+ 和 Pillow；安装器使用 Windows 自带 .NET Framework 4.x 的 64 位 C# 编译器和 WPF。首次构建需要联网还原 NuGet 运行库。

```powershell
python -m pip install Pillow
python build.py --test
```

构建脚本在临时副本中还原和编译，结束后自动删除副本；`--out 路径` 可指定发行目录，默认输出到 `dist/`。不带 `--test` 可跳过桌面交互测试，但仍会执行安装器解包、清单移除和 MCP 握手检查。不加参数会构建安装版、精简安装版、带/不带运行库便携版和浏览器扩展 ZIP 共 5 个文件。

`--test` 会短暂打开测试窗口，使用临时数据及本机测试端口 49831，不安装桌面应用、不写入注册表、不修改系统剪贴板。浏览器测试可另行执行：

```powershell
node LeafBrowserTest/test.mjs
python LeafBrowserTest/popup_test.py
```

浏览器测试使用模拟扩展接口，不替代真实浏览器与远程 HTTPS 设备联调。

### 目录

| 路径 | 用途 |
| --- | --- |
| [TimeLeaf](TimeLeaf/) | 桌面端、采集器、日志、皮肤系统（`Skins/*.json`、导入与导出）、界面、通知、加密备份、明文导出、网站管理与只读接口 |
| [LeafMcp](LeafMcp/) | 不提权的 MCP stdio 控制台入口 |
| [LeafBrowser](LeafBrowser/) | Chrome / Edge 扩展源码、图标和弹窗 |
| [LeafSetup](LeafSetup/) | EXE 安装器、卸载器、自启助手、便携说明与接入文档 |
| [LeafBrowserTest](LeafBrowserTest/) | 扩展模拟测试与图标生成工具 |

## 数据、隐私和许可

界面主题与 BA 风格主标题标志的来源及许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

安装版默认数据目录为 `%LOCALAPPDATA%\TimeLeaf`，备用目录为 `%USERPROFILE%\TimeLeafData`；便携版使用程序目录下的 `Data` / `Data-Backup`。设置、统计日志和自动备份都保存在本机，不上传云端。原始统计日志不是加密数据库；日常加密备份的密钥由 Windows 当前用户 DPAPI 自动保护，无需用户密码，因此只能在创建它的同一 Windows 用户和电脑上解密，请保留数据目录中的 `backup.key`；如需跨设备迁移，请使用可设置迁移密码的跨设备备份。扩展配对码保存在扩展本地存储。桌面连接配置和备份密钥使用 Windows 当前用户 DPAPI 保护。

软件由10%的能工智人和90%人工智能以及30块钱的白饭完成
