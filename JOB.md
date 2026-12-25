> 该文件是项目的“长期记忆”，每次完成一轮需求后都要更新。

# JOB

## 项目理解

MyEnv 是一个面向 Windows 的本地开发环境管理工具，使用 WinUI 3 + Windows App SDK 2.5.1 开发，目标是免安装、自包含单文件 exe，帮助用户下载 / 导入、安装、启停、配置本机开发组件。当前已落地 Nginx、MySQL、PostgreSQL、Redis、Java、Node.js 六条完整功能线；Python、Rust 仅保留菜单入口（`IsAvailable = false`）。

## 技术架构

- 目标框架 `net10.0-windows10.0.19041.0`（最低 Win10 1809），x64。UI 为 WinUI 3，无边框窗口 + 自定义标题栏 + NavigationView 动态二级菜单；MVVM 使用 CommunityToolkit.Mvvm 8.4.2。
- 托盘：H.NotifyIcon.WinUI 2.5.0-beta.3 + `ContextMenuMode.SecondWindow` 承载 XAML MenuFlyout；2.4.1 在高 DPI 下会用错误缩放比例测量第二窗口，导致菜单变窄、出现滚动条，不可降级。托盘菜单项必须绑定 Command。
- 主题：`Application.RequestedTheme` + `MicaBackdrop` / `DesktopAcrylicBackdrop`；`ThemeService` 切换材质时先清空 `SystemBackdrop` 再赋新对象。
- 发布：`PublishSingleFile` + `SelfContained` + 资源自解压 + 压缩，输出单文件 `build\MyEnv-<版本号>.exe`（版本号由 `build.bat` 读取 `MyEnv\MyEnv.csproj` 的 `<Version>` 得到）；csproj 必须排除 `build\**`，否则运行时数据会被打进 exe。
- 仓库：Git 根目录为工作区根；源码在 `MyEnv/`，素材在 `素材/`，脚本与文档在根目录；`build/`、`MyEnv/bin|obj`、`.tmp/`、`.trash/`、`AGENTS.local.md` 不提交。`.gitignore` 不写 `services/`、`languages/`，避免大小写不敏感误伤源码目录。
- 数据：只配置一个“数据根目录”，默认 exe 同级 `MyEnvHome`；`config/cache/logs/services/languages` 固定派生。自定义根目录记录在 exe 同级 `data-root.json`（旧版 `MyEnvHome\data-root.json` 启动时自动升级并清理），避免出现第二个只剩指针的 `MyEnvHome`；切换时整树迁移，并可在用户确认后将 exe 一并迁移到新 `MyEnvHome` 的上级目录。
- 模块化：服务 / 语言分别通过 `IServiceModule` / `ILanguageModule` 注册表分发，`ServiceManager` / `LanguageManager` 只做通用编排；MySQL 版本差异由 `IMySqlVersionPolicy` 按主版本处理；PostgreSQL 通过独立 `PostgreSqlService` 封装 initdb、postgres / pg_ctl / psql 命令；配置高亮、配置发现、格式化、配置编辑服务均走策略 / 注册表。
- 提示：成功 / 警告 / 错误统一走主窗口顶层浮动 `InfoBar`（`Controls/ToastHost`），自动消失且不影响页面滚动；`ContentDialog` 只用于必须确认或填写的操作。
- 运行模型：Nginx / MySQL / PostgreSQL / Redis 均为普通进程，不注册 Windows 服务、不写注册表 / 系统环境、不建计划任务 / 应用创建的防火墙规则 / 快捷方式；MySQL、PostgreSQL 的数据、配置、日志、DPAPI 凭据全部位于安装目录内，Redis 的 `redis.conf`、`data`、`logs` 也在安装目录内，删除目录即完成组件卸载（MyEnv 自身的安装记录、应用日志仍保留在数据根目录；该版本的下载缓存会在卸载时一并清理）。
- Java 环境切换：只改 HKCU 的 `JAVA_HOME` / `PATH`，从不修改系统级变量；切换后若系统 PATH 中写死其他 Java 路径导致仍然抢占，视为切换成功但返回警告，由用户按 README 自行删除系统 PATH 条目。
- Node.js 环境切换：Node.js 安装包解压后 `node.exe` 与 `npm.cmd` 直接在版本目录根，因此只改用户 PATH（把版本目录插到最前），不写 `JAVA_HOME` 之类变量；用户级 PATH 无法覆盖系统 PATH 中写死的其他 `node.exe`，检测到冲突时切换仍算成功但给出警告（不提示具体路径，指引见 README）。npm 安装源直接编辑当前用户 `%USERPROFILE%\.npmrc`，不依赖已安装的 Node。

## 核心模块

| 模块 | 职责 |
| --- | --- |
| `Core/AppRepository` | 数据根目录解析与切换、五类子目录派生、设置与安装记录读写 |
| `Services/DataRootManager` | 设置页 / 安装页共用的数据根目录切换编排：活动任务与运行中服务检查、exe 目标预检、整树迁移、退出后 exe 迁移调度、Java / Node.js 重新激活 |
| `Core/AppRelocationService` | MyEnv.exe 自迁移：写入带来源说明的迁移计划、启动隐藏 PowerShell 辅助进程等待应用退出、移动 exe 并重启、结果提示与计划取消；仅单文件发布版可用 |
| `Core/DataRootMigrator` | 整棵数据目录迁移（同盘移动重试、跨盘复制删除、进度与失败回滚） |
| `Core/LegacyLayoutMigrator` | 旧版 `config/services/languages` 布局到 `MyEnvHome` 的首次启动迁移 |
| `Core/AppPaths`、`AppConstants` | 新旧路径、目录名与全局常量 |
| `Core/AppHost` | 单例容器：仓库、管理器、任务管理器等 |
| `Controls/ToastHost` | 顶部浮动提示，自动淡出并限制同时显示数量 |
| `Controls/HintIcon` | 小问号提示图标（`Assets/help-64.png` 缩放到 14×14），仅鼠标悬停立即显示说明 |
| `Core/SingleInstanceService` | 命名互斥量禁止多开；就绪事件 + 广播注册消息唤醒已运行实例 |
| `Services/WindowMessageRouter` | 主窗口唯一的 WndProc 钩子，分发给全局快捷键与单实例消息 |
| `Services/ConfigHighlighting` | 按组件区分的配置语法高亮规则、调色板与策略注册表 |
| `Services/ConfigEditing` | 配置发现（Nginx include 递归、通配符、绝对/相对路径）、格式化与 `IConfigService` 策略 |
| `Services/VersionDetection` | 安装前后的版本检测策略：Nginx `-v`、Java `-version`、Node.js `--version`、PostgreSQL `--version`、Redis `--version`；MySQL 读取 PE 版本资源不启动进程；带超时 |
| `Core/VersionText` | 版本号规范化与比较（`8.4.13` 与 `8.4.13.0` 视为同一版本） |
| `Core/ProtectedSecretStore` | DPAPI 加密小段敏感文本；文件与 Base64（写入 JSON）两种形式，失败绝不退回明文 |
| `Core/FileSystemHelper` | 安全删除、路径判断、打开资源管理器、旧目录联接清理 |
| `Core/SystemEnvironment` | HKCU / HKLM 环境变量读写、`WM_SETTINGCHANGE` 广播、提权子进程命令 |
| `Services/DownloadService` | HTTP 下载：分段并发（最多 8 连接）、暂停/续传、`.part` + `.part.json`、停滞重连与退避重试、单连接回退 |
| `Services/DownloadCache` | 按源 URL 的 SHA256 前 10 位区分缓存文件 |
| `Services/ArchiveCacheMaintenance` | 启动时按保留策略在后台清理下载缓存（安装包、`.part`、进度文件），并删除空的组件缓存目录；卸载时按“组件 + 版本”删除对应安装包缓存（不使用定时任务） |
| `Services/InstallJobManager`、`Models/InstallJob` | 后台安装任务：独立于页面生命周期，按“组件 + 版本”保存进度，支持同组件多版本并发、逐任务暂停/继续/取消 |
| `Services/ServiceManager` | 服务安装/卸载的通用编排（版本核对、端口分配带并发预约、模块分发） |
| `Services/NginxService` | Nginx 启动、停止、端口检测、配置校验/保存、日志、中文目录启动、进程重命名 |
| `Modules/IServiceModule`、`ServiceModuleRegistry` | 服务模块抽象与注册表：Nginx、MySQL、PostgreSQL、Redis 各自封装安装、启停、配置、卸载 |
| `Modules/ILanguageModule`、`LanguageModuleRegistry` | 语言模块抽象与注册表：Java / Node.js 安装、卸载、环境激活 |
| `Modules/MySql/IMySqlVersionPolicy` | MySQL 5.7 / 8.x / 9.x 的配置、认证插件与校验命令差异；所有支持版本都要求 ASCII 安装路径 |
| `Services/MySqlService` | MySQL 安装初始化、普通进程启停、端口/配置、常用配置表单读写与应用、安装目录内 tmpdir、root 密码与连接范围、DPAPI 凭据、日志 |
| `Services/MySqlSetupDraftStore`、`Models/MySqlSetupDraft` | MySQL 初始化设置按版本持久化（端口、连接范围、DPAPI 密码、保存时间）；卸载时按版本清除 |
| `Services/PostgreSqlService` | PostgreSQL 安装初始化（initdb、自定义超级用户名、已有 `PG_VERSION` 沿用数据）、普通进程启停（postgres 前台 + pg_ctl 停止）、端口 / 配置 / 常用配置表单、超级用户改名与密码、连接范围、DPAPI 凭据、`postgresql.conf` 与 `postgresql.auto.conf` 同步、日志 |
| `Services/PostgreSqlSetupDraftStore`、`Models/PostgreSqlSetupDraft` | PostgreSQL 初始化设置按版本持久化（超级用户名、端口、连接范围、DPAPI 密码、保存时间）；卸载时按版本清除 |
| `Services/RedisService` | Redis 安装收尾（生成 / 修补 `redis.conf`、建 `logs` / `data`）、普通进程启停、端口、`requirepass` 查看与修改、常用配置表单读写与应用、redis-cli 启动、日志路径解析、配置保存（`IConfigService`） |
| `Modules/RedisServiceModule` | Redis 服务模块：安装收尾、启停、配置、端口、密码、日志、卸载全部委托 `RedisService` |
| `Modules/PostgreSqlServiceModule` | PostgreSQL 服务模块：安装收尾、启停、配置、端口、日志、卸载委托 `PostgreSqlService`；首次初始化时才强制密码 |
| `Core/ComponentIcon` | 组件图标统一入口：优先 Assets 下的官网 favicon，缺失时回退字体图标 |
| `Services/PortService` | 端口可用性检查（Bind + 系统监听表双重判断） |
| `Services/LanguageManager` | 语言安装/卸载的通用编排（版本核对、模块分发） |
| `Services/JavaEnvironmentService` | Java 环境检测、用户级 JAVA_HOME/PATH 直接切换与清理；切换后若 PATH 仍指向其他 Java，返回警告提示用户删除自己配置的路径（从不修改系统级变量） |
| `Services/JavaScriptEnvironmentService` | Node.js 环境检测（PATH 中 node / npm 版本）、用户 PATH 直接切换与清理；切换后若 PATH 仍指向其他 Node，返回警告提示用户删除自己配置的路径；node / npm 版本查询 |
| `Services/NpmRegistryService`、`Models/NpmRegistryCatalog` | 读取 / 写入当前用户 `.npmrc` 的 `registry`（保留其他配置行）；内置官方、淘宝、腾讯、华为、清华五个预设，支持自定义地址 |
| `Services/HotkeyService` | RegisterHotKey 全局快捷键 |
| `Services/ThemeService` | 主题与窗口材质应用、标题栏按钮配色 |
| `Pages/*` | 概览、下载、服务、语言环境、安装、设置 |
| `Pages/IRefreshablePage` | 后台数据变化后自动刷新当前页面的接口，主要由主窗口统一分发 |
| `Pages/DownloadPage`、`ViewModels/DownloadTaskItem` | 下载中心：运行中 / 暂停 / 失败任务；状态文案、进度、按钮可用性；顶部常驻 exe 迁移等待提示 |
| `Dialogs/*` | 配置编辑窗口、本地导入确认、日志查看器、通用数据库初始化设置（`DatabaseInstallSettingsDialog`）、通用 ASCII 路径选择（`AsciiInstallPathDialog`）、MySQL / PostgreSQL 常用配置窗口、密码生成确认 |
| `ViewModels/*` | 版本列表项、安装进度、配置文件列表项、菜单设置项 |
| `MainWindow` | 导航、标题栏、托盘、快捷键、关闭行为、主题协调 |

## 最新变更（第五十八轮，2026-12-25）

**GitHub 代理改为 gh-proxy.org 四线路可选，默认主线路**

- `Models/DownloadProxy.cs`：`DownloadProxyCatalog.All` 由 1 条扩展为 4 条，顺序为 `gh-proxy.org`（默认，ID 仍为 `gh-proxy`，兼容老设置）→ `v4.gh-proxy.org`（`gh-proxy-v4`）→ `v6.gh-proxy.org`（`gh-proxy-v6`）→ `cdn.gh-proxy.org`（`gh-proxy-cdn`）；设置页原下拉框自动列出全部线路，`NormalizeId` 遇空/未知 ID 回落第一条。
- `Models/AppSettings.cs`：注释更新为多条线路，默认值不变（主线路）。
- `Pages/SettingsPage.xaml`：代理说明补充“多线路可选、第一条为默认”。
- 文档：README / README_EN 中 `gh-proxy.com` 更新为 `gh-proxy.org` 与四线路说明；代理显示名由 `gh-proxy` 改为域名（如 `github.com · gh-proxy.org`）。

## 最新变更（第五十七轮，2026-12-24）

**发布 exe 文件名带版本号；当前版本 0.0.2**

- **`build.bat`**：不再输出固定名 `build\MyEnv.exe`，改为从 `MyEnv\MyEnv.csproj` 的 `<Version>` 读取版本号，输出 `build\MyEnv-<版本号>.exe`（版本号前不加 `v`，当前为 `build\MyEnv-0.0.2.exe`）；运行中检测改为检查该带版本号的文件名；版本号只在 csproj 一处维护。
- **修复改 exe 名后无法启动**：WinUI 单文件发布运行时按 exe 文件名查找同名 PRI，重命名 exe 后 `MainWindow` XAML 解析失败；`build.bat` 发布时传 `-p:ProjectPriFileName=MyEnv-<版本号>.pri` 让 PRI 与 exe 同名，并在发布前清理 `MyEnv\bin\x64\Release` 下残留的旧 `*.pri`（否则会被一起打进包）。
- **版本号规则**：除非用户明确要求修改，否则版本号永不修改；本次按用户要求将 `MyEnv.csproj` 的 `<Version>` 由 `1.0.0` 改为 `0.0.2`（`app.manifest` 的 assemblyIdentity 同步为 `0.0.2.0`），并新建 `updateLog/0.0.2_zh_cn.md`、`updateLog/0.0.2_en_us.md`。
- **规则**：`AGENTS.md` 明确版本号定义位置、产物命名规则与"未明确要求永不修改"规则。
- **文档**：`README.md`、`README_EN.md` 更新发布版文件名说明。
- **验证**：已验证 `build.bat` 完整发布成功，`build\MyEnv-0.0.2.exe` 能正常启动（日志出现“已应用外观”）。

## 最新变更（第五十六轮，2026-12-20）

**用户管理修复、文件服务日志独立窗口、概览快捷启动与资源占用**

- **FTP / WebDAV 用户管理优化**：修复 `FileServerUsersDialog` 构造时先选中账号再 `ClearEditor()` 导致“列表选中 admin 但右侧编辑区为空、看不到密码”的问题；改为打开即加载选中账号，新增 `ViewModels/FileServerUserItem`（列表项显示管理员徽标与摘要），支持管理员提示、新增模式标题 / 取消新增、保存后定位账号、删除后自动选中下一个。
- **文件服务日志独立窗口**：删除原 `FileServerLogDialog`（已备份到 `.trash/MyEnv/Dialogs/`），新增 `Dialogs/FileServerLogWindow`（独立可拖动 / 可最大化 / 可调整大小窗口，与 `LogViewerWindow` 同款自定义标题栏，接入主题与主窗口退出关闭）；默认开启“实时刷新”，可选择显示行数、立即刷新、清空日志、打开日志目录，并保持“停在底部则跟随新日志、否则保留滚动位置”。`IFileServerService` 新增 `ReadLogLinesAsync(int maxLines, CancellationToken)` 实时读取接口（基于 `LogTailReader` 共享读取）。
- **概览页快捷启动**：`AppSettings` 新增 `QuickLaunchServiceIds`（持久化已固定的已安装服务记录 Id，`NormalizeSettings` 去重清洗）；新增 `QuickLaunchDialog` 管理勾选、`ViewModels/QuickLaunchItem` 展示状态 / 资源占用 / 启停按钮 / 管理入口 / 移除；概览页可一键启动停止（沿用 `ElevationService` 权限检查），卸载后残留 Id 自动忽略。
- **概览页资源占用**：新增 `Core/ServiceResourceMonitor`（按进程名 + 安装目录归属，使用两次采样差值计算 CPU 占用、工作集合计内存，支持 Nginx / PostgreSQL 多进程）；`ServiceManager.GetProcessName` 暴露进程名；`FileSystemHelper.CalculateDirectorySizeAsync` 异步统计 MyEnvHome 目录大小（忽略无权限目录与重解析点，概览页按 15 秒节流、手动刷新强制重算）。概览页新增 CPU / 内存 / MyEnvHome 磁盘三张资源卡片，运行中服务与快捷启动项也显示单实例 CPU / 内存占用；概览统计与运行列表文本均通过小问号提示说明。
- **文档**：`README.md`、`README_EN.md` 更新概览与文件服务功能说明。
- **验证**：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64 --nologo -v minimal` 通过（0 错误，仅既有 MSB3774 警告）。
- **待人工验证**：打开用户管理即显示 admin 密码、新增 / 取消新增 / 切换账号流程；FTP 与 WebDAV 日志独立窗口拖动、最大化、实时刷新、清空；概览快捷启动添加 / 移除 / 启停与 CPU、内存、MyEnvHome 占用刷新。

## 最新变更（第五十五轮，2026-12-19）

**菜单分组调整 + 新增文件服务（FTP / WebDAV，进程内实现）**

- **左侧菜单分组**：原“服务”分组改为“数据库”（MySQL / PostgreSQL / Redis）；新增“Web 服务”分组（Nginx 迁入）；新增“文件服务”分组（FTP / WebDAV）。`ComponentDefinition` 新增 `Category`（`ServiceCategory.Database / WebServer / FileServer`），`MainWindow` 按分组过滤渲染；设置页菜单列表标题同步为“服务（数据库 / Web 服务 / 文件服务）”，`ServiceOrder` 默认顺序改为 MySQL、PostgreSQL、Redis、Nginx、FTP、WebDAV。
- **老用户菜单迁移**：`AppSettings` 新增 `MenuCatalogVersion`（当前 2），`AppRepository.NormalizeSettings` 在旧设置缺少该字段时只补入 FTP / WebDAV 两个新组件到 `EnabledServiceIds`，不会重新启用用户此前关闭的旧组件；迁移结果立即写盘。
- **FTP / WebDAV**：参考 `daen-env` 的进程内实现，新增 `Services/FileServers/`（`IFileServerService`、`FileServerUtils`、`FileServerLog`、`FtpFileServerService`、`WebDavFileServerService`）与 `Models/FileServerModels.cs`；NuGet 增加 `FubarDev.FtpServer 3.1.2`、`FubarDev.FtpServer.FileSystem.DotNet 3.1.2`、`NWebDav.Server 0.1.36`、`NWebDav.Server.HttpListener 0.1.36`、`Microsoft.Extensions.DependencyInjection/Logging 10.0.16`、`Newtonsoft.Json 13.0.4`。
  - 无需下载安装、无独立版本；配置在 `<数据根目录>/config/ftp.json`、`webdav.json`，日志在 `<logs>/ftp.log`、`webdav.log`，默认根目录在 `<数据根目录>/file-servers/{ftp,webdav}/root`，随数据根目录整体迁移。
  - FTP：FubarDev 服务端，支持端口 / 监听地址 / IPv6、最大连接数、空闲超时、被动端口范围、多账号（相对根目录、读写 / 只读、启用状态）；只读账号通过只读文件系统包装器拒绝写操作。
  - WebDAV：NWebDav + `HttpListener`，HTTP Basic 手工解析（保留完整 realm），支持端口 / 监听地址 / IPv6、访问路径前缀（默认 `/webdav`）、匿名只读、多账号与独立根目录。
  - 新增 `Pages/FileServerPage.xaml(.cs)`：运行状态、连接地址、信息卡（绑定地址 / 端口 / 账号数 / 协议专属项 / 根目录 / 配置与日志路径）、启停、常用配置、修改配置文件、用户管理、查看日志、复制连接信息、打开根目录。
  - 新增对话框：`FileServerCommonConfigDialog`、`FileServerConfigDialog`、`FileServerUsersDialog`、`FileServerLogDialog`；保存配置时若服务运行中会自动停止 → 写入 → 重启验证，失败自动还原旧配置并恢复原运行状态。
  - 集成：`AppHost` 持有两个文件服务并提供 `FindFileServer` / `StopAllFileServersAsync`；退出时“停止所有服务”与数据根目录迁移检查都会包含它们；`InstallPage` 与 `CatalogValidator` 排除进程内文件服务器（不出现在安装页 / 清单中）。
- **图标**：复制 daen-env 的 FTP / WebDAV 图标到 `MyEnv/Assets/ftp.png`、`webdav.png`。
- **文档**：`README.md`、`README_EN.md` 更新功能简介、支持表、目录结构与已知限制。
- **验证**：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64 --nologo -v minimal` 通过（0 错误，仅既有 MSB3774 警告）；临时控制台冒烟测试实际启动 FTP / WebDAV 服务：FTP 上传 / 列表、错误密码拒绝、只读账号拒绝写入、非法原始配置拒绝；WebDAV 匿名 401、Basic 认证 PUT / GET / PROPFIND、匿名只读 GET 200 / PUT 403，均通过。
- **待人工验证**：左侧三分组与菜单选中、FTP / WebDAV 页面启停与各对话框、用户增删改、配置保存失败回滚、运行中修改配置自动重启。

## 最新变更（第五十四轮，2026-12-19）

- **启用新 Logo（M-Pup · Ocean Gradient + 海沫绿三点 `#A7F3D0`）**：应用 logo 统一替换为 `素材/logo/` 下的 `myenv-logo-ocean-seafoam` 版本。
  - `MyEnv/Assets/app.ico`、`素材/app-logo.ico`：由 SVG 渲染 16/20/24/32/40/48/64/80/128/256 共 10 档，并写成 32 位 DIB 帧（不可用 PNG 帧，原因见“踩过的坑”），保持原 `MyEnv.Assets.app.ico` 内嵌资源名不变，托盘 / 任务栏 / 资源管理器图标随之更新。
  - `MyEnv/Assets/app.png`：256×256，供标题栏（22×22）与各弹窗标题（18×18）使用；`MyEnv/Assets/app-source.png` 与 `素材/app-logo.png`：1024×1024 源图。
  - 旧文件已备份到 `.trash/MyEnv/Assets/*.20261219-0915`、`.trash/素材/*.20261219-0915`。
  - 验证：GDI+ `System.Drawing.Icon` 能正常加载新 ICO，16 / 32 / 48 档渲染像素正常，角落透明、主体渐变色正确。

## 最新变更（第五十三轮，2026-12-16）

- **Node.js 版本清单精简并补齐旧 LTS**：`catalog/download-catalog.json` 的 `javascript` 组件由 20 个版本精简为 8 个版本，每个主版本只保留最新补丁版：26.13.1、24.22.3、22.23.5、20.20.2；新增 4 个历史 LTS 最终版 18.20.8（npm 10.8.2）、16.20.2（npm 8.19.4）、14.21.3（npm 6.14.18）、12.22.12（npm 6.14.16），npm 版本与官方 `dist/index.json` 核对一致。
- **文档**：`README.md`、`README_EN.md` 中 Node.js 支持版本数量与范围同步为 “8 个版本（26.13.1 ~ 12.22.12）”。
- **验证**：清单 JSON 解析通过（8 组件 / 35 版本，版本号无重复，字段完整）。

## 最新变更（第五十二轮，2026-12-16）

- **GitHub 代理默认开启**：`AppSettings.UseGitHubDownloadProxy` 默认值改为 `true`（旧 `settings.json` 中已保存的显式 `false` 保持不变）。
- **“下载与代理”更名“下载配置”**：设置页第二侧栏、卡片标题、启动失败提示以及 README / README_EN / `docs/catalog-format.md` 中的引用统一更名。
- **清单设置直达下载配置**：`SettingsSection` 枚举补齐 `Cache` / `Download` 并新增 `SettingsPageParameter`；安装页“清单设置”按钮调用 `MainWindow.NavigateToSettings(SettingsSection.Download)`，设置页通过导航参数在加载完成后定位并滚动到“下载配置”卡片；已在设置页时直接调用 `SettingsPage.NavigateToSection`。
- **Java 图标本地化**：新增 `Assets/java.ico`（java.com favicon，Java 语言菜单单元图标）、`Assets/oraclejdk.ico`（oracle.com favicon）、`Assets/zulujdk.png`（azul.com favicon）；`MainWindow` 中 Java 二级父菜单改用语言单元自身图标（不再复用 OpenJDK 图标），`ComponentCatalog` 为 OracleJDK / ZuluJDK 绑定各自图标，OpenJDK 保持 `openjdk.ico`。
- **验证**：`dotnet build MyEnv/MyEnv.csproj -c Debug -r win-x64 -p:Platform=x64 --nologo` 通过（0 错误，仅既有 MSB3774 警告）。

## 最新变更（第五十一轮，2026-12-15）

**在线版本清单、Java 三来源、按需提权、删除本地导入与安装页重构**

- **在线版本清单**：
  - 版本号与下载地址从 `ComponentCatalog` 全部迁移到 `catalog/download-catalog.json`（固定 v1：`schemaVersion` + `components[].id/versions[]`，版本条目 `version/downloadUrl/fileName/可选 npmVersion`），新增 `Models/DownloadCatalog.cs`、`Models/DownloadUrlResolver.cs`、`Models/InstallPackage.cs` 与 `Services/Catalog/CatalogService.cs`、`CatalogValidator.cs`、`CatalogCacheStore.cs`。
  - 支持内置 GitHub / Gitee、自定义在线地址与本地 JSON 文件；启动先同步读 `config/download-catalog-cache.json`（放 `config` 而非 `cache`，避免被 `ArchiveCacheMaintenance` 清理），主窗口显示后后台刷新一次；刷新失败保留旧快照和缓存，首次无缓存提示重试 / 换源；换源先抓取校验候选，再写缓存和设置，失败回滚。
  - 新增 GitHub 代理开关（默认关闭，代理站 `gh-proxy.com`）；只有 GitHub 主机地址走代理，安装包和 GitHub 清单共用；默认清单源 GitHub，切换后记住。
- **删除本地导入与旧数据清理**：
  - 删除 `LocalImportDialog`（已备份到 `.trash/`）、`InstallSourceKind`、`LocalImportMode`、`InstallPhase.Importing`、`DownloadSourceType`、`IsInPlace`、`ConfigIsGenerated` 等本地导入 / 多来源概念与文案；`ArchiveInstaller` 只保留解压；本地版本检测器更名为 `InstalledVersionDetector`；`InstallJob` 改用冻结的 `InstallPackage`，暂停 / 继续 / 重试沿用同一 URL 与缓存键。
  - 新增 `Core/LegacyDataCleaner.cs` 与 `AppSettings.DataSchemaVersion`（当前 2）：加载安装记录前只读原始 JSON，删除 `isInPlace=true` 及已不存在的语言 ID 记录（只删记录不删磁盘目录），清理指向被移除记录或旧受管 `languages/java/...` 的运行时状态和用户环境变量，幂等且失败下次启动重试。
- **Java 三来源**：新增 `java-openjdk` / `java-oracle` / `java-zulu` 三个语言 ID 与模块，共享唯一 `JAVA_HOME` / 用户 PATH；语言菜单单元仍用 `java` 作为顶层键，左侧渲染为不可直接选中、可展开的父项，子项顺序 OpenJDK → OracleJDK → ZuluJDK，支持重建菜单保留展开状态和递归展开祖先。
- **按需管理员权限**：
  - 新增 `Core/AccessGuard.cs`（无副作用探测目录 / 文件 / HKCU Environment 可写性，不预建目标目录）、`Services/ElevationService.cs`、`Models/NavigationRoute.cs`、`Core/StartupOptions.cs`、`Core/NativeMessageBox.cs`；替换并删除会创建目录的 `FileSystemHelper.CanWriteDirectory`。
  - `app.manifest` 保持默认 `asInvoker`。启动顺序：解析内部参数 → `--wait-for-pid` 等待旧进程退出 → 单实例互斥 → 完成待执行迁移 → 只读解析数据根并预检权限（不可写且未提权时原生 MessageBox 询问，同意后无路权重启）→ 创建 AppHost 与主窗口 → 恢复路由 → 后台刷新清单。提权参数为 `--wait-for-pid`、`--elevated-restart`、`--route`；仅同意启动新进程成功后才 `ShutdownForElevation` 退出，跳过托盘拦截、停服和关闭确认。
  - 安装（选项确定后、创建任务前）、卸载服务 / 语言、启停服务、改端口 / 进程名 / 密码、常用配置、打开配置编辑器、切换环境变量、迁移数据根目录、迁移程序位置均已接入权限预检；路由仅支持 `install:/service:/language:/settings`，重启只回原主页面，不自动重放操作、不恢复弹窗或表单；UAC 取消（1223）静默留在原实例。
- **安装页重构**：页头 / 清单状态卡片（来源、时间、网络 / 本地文件 / 缓存、刷新与错误）、空态 / 搜索 / 筛选 / 分页、版本行下载主机与代理展示、热刷新合并任务、Java 家族激活提示；取消全部“推荐”字段与标签。
- **文档**：新增 `docs/catalog-format.md`（字段表、示例、兼容约定、校验规则、发布方法）；`README.md`、`README_EN.md` 同步更新在线清单、GitHub 代理、按需提权、Java 三来源与新安装页说明，删除本地导入和旧来源描述。
- **验证**：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64 --nologo -v minimal` 通过（0 错误，仅剩环境既有 MSB3774 警告）；`catalog/download-catalog.json` 结构与重复校验通过。
- **外部清单核验（补全）**：逐条请求官方下载地址确认可下载为 ZIP，并用 Range 读取 ZIP 内 `release` 元数据与实际 `bin/java.exe` 路径核对版本：
  - OracleJDK 加入 25.0.5 / 21.0.12.1 / 17.0.12（官方公开直链）；8 / 11 的官方 ZIP 下载链接需要 Oracle 登录，按要求不加入清单。
  - ZuluJDK 加入 25.0.5.1 / 21.0.13.1 / 17.0.21.1 / 11.0.33.1 / 8.0.514；ZIP 顶层均为单一目录，检测器对 JDK 8 的 `1.8.0_514` 已规范化为 `8.0.514`。
- **仍需人工验证**：权限提权重启（同意 / 取消 UAC / 已提权拒绝 / 启动前数据根不可写）、Java 三来源菜单与安装切换、清单换源与代理、旧数据清理等 UI 流程。
- **补充修正**：`LanguagePage` 环境卡片增加“当前生效来源”（按 `ActiveJavaPath` 反查来源与版本）；安装完成后的“立即切换”提示带具体 JDK 来源名，并在切换环境前预检 HKCU Environment；安装页遵循“先冻结 `InstallPackage` 再权限预检”；下载页继续 / 失败重试与安装页继续前均预检权限。
- **补充验证**：临时逻辑测试工程全部通过，覆盖实际 `catalog/download-catalog.json` 解析（8 组件 / 47 版本）、清单校验拒绝场景、GitHub 代理解析、`InstallPackage` 冻结、路由 / 启动参数、`AccessGuard` 无副作用探测、`AppPaths` 指针读取、`LegacyDataCleaner` 只删记录与幂等；实际下载解压 ZuluJDK 8 并运行 `java -version` 得到 `1.8.0_514`，与检测器 `8.0.514` 规范化一致。

### 本轮关键决策与踩坑

- 提权不能先释放 Mutex 再启动新进程：新进程带 `--wait-for-pid` 等待旧进程自然退出，再竞争单实例互斥量。
- 提权退出使用专用标志，不触发托盘拦截、退出时停服和关闭确认；服务继续运行，下载断点与安装任务状态保留在数据目录。
- 批处理类操作（如 404 处理）先探权限再执行；权限只按实际访问能力判断，不按 C 盘盘符一刀切；预检通过后实际执行偶发失败只显示普通错误，不再二次弹窗。
- 清单缓存必须放在 `config/`；换源失败不能污染当前来源的 `LastError`，也不能留下半切换状态。
- 安装任务在创建时冻结 `InstallPackage`（原始 / 最终 URL、展示名），后续切代理不影响已暂停 / 重试任务。
- Java 三个来源共用同一组 `JAVA_HOME` / PATH，切换互斥；旧 `languages/java` 受管路径只做一次性环境清理，不迁移旧安装。

## 最新变更（第五十轮，2026-12-04）

- **README 拆分中英文两个文件**：`README.md` 只保留中文，新增 `README_EN.md` 只保留英文；两个文件顶部各有语言切换链接（`[中文](README.md) · [English](README_EN.md)`），GitHub 默认展示中文版。
- **中英一致性核对并修正**：
  - “项目简介”：原中文只写概括，英文写明了具体组件（Nginx / MySQL / PostgreSQL、Java / Node.js）与窗口内能力；中文已补齐为与英文完全对应。
  - “配置与日志”：原中文写“配置编辑器支持 include 文件”，英文明确为 Nginx 递归解析 include 并运行 `nginx -t`；统一为 Nginx 专属说法，中英文一致。
  - “仓库结构”：两边同步更新为 `README.md`（中文文档）+ `README_EN.md`（英文文档）。
  - 其余章节（主要功能、快速开始、版本表、配置目录、环境变量切换、已知限制、截图）逐条核对，内容一致。
- **“主要功能 / Highlights”精简**：每条压缩为一两句话，只保留功能要点，删去操作细节（如“左侧菜单直接返回”“按钮自动换行”“仅保存账号记录”“postgresql.auto.conf 同步”等）；MySQL / PostgreSQL / Redis 细项归并到各自条目；中英文同步压缩。

## 最新变更（第四十九轮，2026-12-04）

**整体体检：删除旧兼容代码 + 性能优化 + UI 统一（项目尚未上线，按现行逻辑清理）**

- **删除旧兼容代码**：
  - 删除 `StatusBrushConverter`（按状态返回画刷，内部用 `Application.Current.Resources` 取色且带硬编码兜底色）以及 `App.xaml` 中 `RunStateBrush` / `ActiveStateBrush` 两个转换器资源。
  - 状态圆点改为静态主题资源：运行中 / 当前使用一律 `SystemFillColorSuccessBrush`；服务列表未运行时用双 `Ellipse`（绿色 / 三级灰）按可见性切换，不再需要转换器。
  - 其余“为旧版本数据兜底”的分支（如 `ExecutableFileName` 默认值、MySQL/PostgreSQL 记录缺字段）属于反序列化兼容，保留。
- **性能**：
  - 新增 `Core/ProcessSnapshot`：一次按进程名快照全部进程及主模块路径；`IServiceModule` 增加默认方法 `GetProcessName` / `IsRunning(service, snapshot)`（默认实现基于快照）；`ServiceManager.GetRunningStatesAsync` 批量返回所有实例运行状态。概览页、服务页的 5 秒轮询从“每个实例各自枚举进程”改为“每个进程名只枚举一次”。启停等关键操作仍走实时 `IsRunningAsync`，不引入缓存陈旧问题。
  - 修复 `OverviewPage` / `ServicePage` 定时器生命周期：`OnNavigatedFrom` 停止并解绑 Tick，`OnNavigatedTo` 重新订阅；避免页面离开后定时器继续跑（页面不缓存，旧实例会泄漏轮询）。
  - `AppLog` 改为“并发队列 + 单后台写线程批量 `File.AppendAllTextAsync`”，调用线程（含 UI 线程）不再同步写磁盘；写失败只丢本批日志。
  - `PortService.FindFreePortAsync` 整个探测循环移入 `Task.Run`（200 次“查监听表 + 试绑定”不再占 UI 线程）。
  - `WindowMessageRouter` 增加消息白名单 `WatchMessage`：`WndProc` 只对 `WM_HOTKEY`（HotkeyService 注册）和单实例广播消息（MainWindow 注册）构造事件参数，删除每条消息都执行的 `GetInvocationList` 分配；事件分发改为单次 `Invoke`。
  - `MainWindow.OnSettingsChanged` 增加菜单签名（服务 / 语言顺序 + 启用集合）：设置变化不影响菜单结构时不再重建 `NavigationView` 菜单，避免闪烁与展开状态丢失。
  - `ComponentIcon.HasAsset` 结果进程内缓存（`ConcurrentDictionary`），菜单重建不再反复 `File.Exists`。
  - `InstallJobManager` 状态 / 进度事件派发加 try/catch（`Run` 是 `async void`，订阅者异常不再导致进程崩溃）。
  - `AppRelocationService.CancelPendingRelocation` → `CancelPendingRelocationAsync`（`Kill` 后 `WaitForExitAsync`，超时继续清理计划），`Schedule` → `ScheduleAsync`；修改数据根目录不再因等待旧辅助进程退出而阻塞 UI 最多 5 秒。
  - `JavaEnvironmentService` / `JavaScriptEnvironmentService.DetectEnvironmentAsync` 的注册表读取与 PATH 扫描移入 `Task.Run`；`LanguagePage` 读取用户 `.npmrc` 改为后台读取、异步回填。
  - `MySqlService.WaitForServerReadyAsync` 轮询加 `ConfigureAwait(false)`。
  - csproj 增加 `PublishReadyToRun=true`，降低启动 JIT 开销。
- **主题取色修正**：
  - `App.xaml` 新增 `ThemeDictionaries`（Light / Dark）：`StatusSuccessBrush` / `StatusCriticalBrush` / `StatusPrimaryTextBrush` / `StatusSecondaryTextBrush` / `StatusTertiaryTextBrush`，颜色与 WinUI `SystemFillColorSuccess/Critical`、`TextFillColor` 系列一致。
  - 新增 `Core/ThemeBrushes.Resolve(element, key)`：按 `element.ActualTheme` 从主题字典取色。原因：应用把浅色 / 深色切换在窗口根元素上，`Application.Current.Resources` 按应用级主题解析，代码取色会在切换后失真。
- **UI 统一**：
  - 新增共享样式 / 资源：`WindowTitleTextStyle`（13 SemiBold，五个子窗口标题栏统一）、`DialogHeadlineStyle`、`DialogHintTextStyle`、`DialogErrorTextStyle`、`CodeFontFamily`（全部 Consolas 引用收敛到该资源）。
  - 代码构建的弹窗（新建配置文件、ServicePage 各弹窗）的说明 / 错误文字改用上述样式，去掉 `Opacity = 0.7` 和手写主题资源查找；`GeneratedPasswordDialog` 复制状态按成功 / 失败着色；`RedisCommonConfigWindow` 端口检测结果改用 `ThemeBrushes`。
  - 间距统一为 16（概览 / 下载 / 设置），空状态图标统一 28，状态圆点统一 8px，设置页侧栏 236 → 264 与其它页面一致；下载页 exe 迁移提示移到页面标题下方。
  - 徽标字号 10 → 11 且颜色改二级色；文件路径 / 说明文字 11 三级色 → 12 二级色；未选中面板透明度 0.55 → 0.75；纯图标按钮补充 `AutomationProperties.Name`（返回 / 上移 / 下移 / 搜索上一个 / 下一个 / 关闭搜索）。
  - `LogViewerWindow` 去掉日志框单独的 12px 覆盖，统一 13px；`ConfigEditorWindow` 新增文件弹窗的“保存位置”改为 ComboBox 的 `Header`（可访问性更好），语法高亮默认色在深色主题下回退为白色。
- **验证**：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 通过；主题切换后的状态圆点 / 弹窗颜色、页面轮询与各弹窗交互需人工抽查。

## 最新变更（第四十八轮，2026-12-03）

- **Java 9.0.4 改用官方 tar.gz**：下载地址改为 jdk.java.net 归档的 `openjdk-9.0.4_windows-x64_bin.tar.gz`，9.0.4 从 Adoptium 源移回 OpenJDK 官方源；Adoptium 源的 AdoptOpenJDK 归档条目、来源说明补充一并移除。
- **安装器支持 tar.gz**：`ArchiveInstaller.ExtractArchive` 按扩展名分派——ZIP 用 `ZipFile`，`.tar.gz` / `.tgz` 用 `GZipStream` + `System.Formats.Tar.TarFile`（.NET 内置，无外部依赖）；`DownloadCache` 保留 `.tar.gz` 完整扩展名（`Path.GetExtension` 只截到 `.gz`），确保缓存文件能被正确识别；缺可执行文件时的提示改为“官方压缩包（ZIP / tar.gz）”。
- **Java 版本调整**：去掉 19.0.2（官方归档未发布该版本，Temurin 条目同步移除），新增 22.0.2——OpenJDK 官方源（zip）与 Adoptium 源（Temurin `jdk-22.0.2+9`）各加一个；合并后仍为 7 个版本（25.0.2 / 23.0.2 / 22.0.2 / 21.0.2 / 17.0.2 / 11.0.2 / 9.0.4），安装页分页保持生效。
- **README 中英同步**：Java 支持版本表更新为 7 个版本的新组合。
- **验证**：新增下载地址已 HEAD 验证（官方 200、Temurin 302）；`dotnet build -c Debug -p:Platform=x64` 通过；9.0.4 的 tar.gz 实际下载解压安装需人工验证。

## 最新变更（第四十七轮，2026-12-03）

- **语言页版本列表不再标注“已安装”**：左侧列表只给“当前使用”的版本显示绿色圆点 + “当前使用”状态行（`LanguagePage.xaml` 中状态 `StackPanel` 绑定 `IsActive` 控制可见性）；未激活版本只显示版本号，删除 `LanguageVersionItem.StatusText`。右侧详情面板的“当前状态”保持不变。
- **Java 新增 5 个版本**（合并后共 7 个：25.0.2 / 23.0.2 / 21.0.2 / 19.0.2 / 17.0.2 / 11.0.2 / 9.0.4）：
  - OpenJDK 官方源新增 25.0.2 / 23.0.2 / 11.0.2，“推荐”标记从 21.0.2 移到 25.0.2（遵循“最新版本为推荐”的目录约定）；官方归档没有 19.0.2（只到 19.0.1），9.0.4 的 Windows 包只有 tar.gz（安装器只支持 ZIP），这两个版本放到 Adoptium 源。
  - Adoptium 源新增 25.0.2（`jdk-25.0.2+10`）/ 23.0.2（`jdk-23.0.2+7`）/ 19.0.2（`jdk-19.0.2+7`）；9.0.4 使用前身项目 AdoptOpenJDK 历史归档（`jdk-9.0.4+11`），来源说明已注明。
  - 所有新增下载地址均已验证可达（download.java.net 返回 200，GitHub Release 返回 302）。
- **安装页自动进入分页模式**：Java 合并版本数 7 > `InstallVersionPageSize`（5），安装页对 Java 自动启用倒序分页、版本号搜索与已安装 / 未安装筛选，无需额外改动。
- **README 中英同步**：支持版本表 Java 一行更新为 7 个版本，能力补充“版本搜索与分页”。
- **验证**：`dotnet build -c Debug -p:Platform=x64` 通过；语言列表显示与各版本实际下载安装需人工抽查。

## 最新变更（第四十六轮，2026-12-03）

- **卸载时清理版本级数据**：卸载某个版本后除删除安装目录外，同时删除该版本的下载缓存（`ArchiveCacheMaintenance.DeleteVersionCache`，按 `<组件>/<版本>_` 前缀删除含 `.part` / `.part.json` 的文件并清空目录）；`ServiceManager`、`LanguageManager` 两个卸载分支均调用；MySQL / PostgreSQL 初始化设置草稿原本已按版本删除，无需改动。
- **MySQL 5.7 也强制 ASCII 安装路径**：`MySql57VersionPolicy.RequiresAsciiPath` 由 `false` 改为 `true`。根因：5.7 的 `mysqld` 在 Windows 上同样会截断非 ASCII 的 `argv[0]`，中文路径下初始化必失败；安装前会弹出 `AsciiInstallPathDialog`（更换目录 / 迁移 MyEnvHome / 仍继续）。
- **移除“切换前系统 PATH 抢占”整套流程**：删除 `Services/SystemPathConflictScanner`、`Dialogs/SystemPathConflictPrompt`、`ILanguageModule.GetSystemPathConflicts`，`LanguagePage` 切换前循环弹窗和 `InstallPage` 激活前预检一并去掉；切换直接执行（只写用户级变量）。切换后如果检测到 PATH 中仍有更优先的 node / java，结果返回警告文案（不含具体路径），提示用户删除系统环境变量 PATH 中自己配置的路径并重新打开终端 / IDE——具体步骤写进 README，由用户自行处理。
- **README 中英同步**：服务管理补充卸载清理说明；语言环境改为直接切换描述；新增“环境变量切换说明 / Environment variable switching”章节（Win+R → `sysdm.cpl` → 高级 → 环境变量 → 删除系统 / 用户 Path 中自己配置的 node / java 条目 → 重开终端）；已知限制改为 MySQL 所有支持版本都要求 ASCII 路径；截图用 UIAutomation + PrintWindow 自动重新截取（概览 / MySQL 安装页 / Java 语言页 / 设置页）。
- **验证**：`dotnet build -c Debug -p:Platform=x64` 通过（仅剩既有 MSB3774 环境警告）；卸载清理、切换警告与截图效果需人工抽查。

## 最新变更（第四十五轮，2026-12-01）

- **语言切换前新增“系统 PATH 抢占”检测与引导**：Node.js / Java 切换前先扫描系统级 `Path`，列出其中真实包含 `node.exe` / `java.exe` 且不是目标版本的目录（条目按用户级 → 系统级 → 进程的变量顺序展开）；发现冲突时不直接切换，而是弹窗列出条目和手动删除步骤（Win+R → `sysdm.cpl` → 环境变量 → 系统变量 Path），用户删完点“已删除，重新检测”，干净后才继续切换；取消则不改任何变量。
- **不再修改任何系统级注册表**：移除 Java 的“UAC 提权同步系统 `JAVA_HOME`”整套机制（`--set-system-java-home` 命令、提权子进程、`RuntimeState` 备份/恢复字段），Java 与 Node.js 统一为“只写用户级变量 + 系统级只读检测”；卸载时也不再恢复系统 `JAVA_HOME`。
- **新增文件**：`Services/SystemPathConflictScanner`（检测器）、`Dialogs/SystemPathConflictPrompt`（弹窗循环检测）；`ILanguageModule` 增加 `GetSystemPathConflicts`。
- **根因记录**：用户机器系统 PATH 固定了 `D:\develop\nvm\nodejs`（nvm 符号链接，指向 v24.21.0）和 `...\languages\java\21.0.2\bin`，用户级切换永远被系统条目压住；旧实现只弹 5 秒警告且界面仍把版本标成“当前使用”，与实际不符。新流程要么真正切换成功，要么明确中止。
- **验证**：`dotnet build` 通过（仅剩既有 MSB3774 环境警告）；真实“删系统条目 → 重新检测 → 切换生效”流程需人工验证。

## 最新变更（第四十四轮，2026-11-27）

- **调整安装页版本工具栏布局**：搜索框由普通 `TextBox` 改为带搜索图标和清除按钮的 `AutoSuggestBox`，固定宽度 300，不再缩成一小条；已安装 / 未安装筛选靠右对齐；搜索、筛选、分页整体放入浅色圆角工具栏，避免控件散落在大片空白里。
- **分页样式**：改为左侧“共 n 个版本”，右侧 32×32 左右箭头按钮 + “第 x / y 页”；按钮带 ToolTip 与无障碍名称，比原来的文字大按钮更紧凑。
- **验证**：`dotnet build` 通过；实际视觉效果需人工确认。

## 最新变更（第四十三轮，2026-11-27）

- **新增 Node.js（JavaScript）语言支持**：官方 `nodejs.org` ZIP 源，支持 26.13.1 / 26.13.0 / 26.12.1 / 26.12.0 / 26.11.1 / 24.22.3 / 24.22.2 / 24.22.1 / 24.22.0 / 24.21.0 / 22.23.5 / 22.23.4 / 22.23.3 / 22.23.2 / 22.23.1 / 20.20.2 / 20.20.1 / 20.20.0 / 20.19.6 / 20.19.5 共 20 个版本（26.13.1 推荐）；安装目录为 `languages/javascript/<版本>`，ZIP 内含 `node.exe`、`npm.cmd`、`node_modules`，npm 随 Node 一起切换。
- **版本元数据**：`ComponentDefinition` 增加 `NpmVersion`；每个 Node.js 版本记录随包 npm 版本，安装列表、语言页均展示 “Node.js 版本 + npm 版本”。
- **安装页版本列表改造**：当某组件版本数超过 `AppConstants.InstallVersionPageSize`（5）时，列表改为倒序分页，每页 5 条；新增版本号搜索框与“已安装 / 未安装”两个筛选复选框（默认都不选；都不选或都勾选 = 全部），带“上一页 / 下一页 / 第 x / y 页 · 共 n 个版本”和“没有符合条件”提示。搜索 / 筛选 / 分页只在内存列表上过滤，不重新下载版本数据；小版本量组件保持原列表不变。
- **语言页参数化**：同一页面服务 Java / Node.js；Node.js 专属显示 npm 版本、npm 安装源、“切换 npm 安装源”（官方 / 淘宝 / 腾讯 / 华为 / 清华 / 自定义地址）、PATH 目标；环境卡片展示 PATH 中 node、`node -v`、`npm -v`、npm 安装源；切换 / 卸载确认文案按语言区分。
- **环境切换**：`JavaScriptEnvironmentService` 只维护用户 PATH（把版本目录插到最前，清理本程序写入的旧路径），不修改系统变量、不提权；系统 PATH 中若存在其他 `node.exe`，切换成功但提示用户级 PATH 无法覆盖。数据根目录迁移后自动按新路径重写 Node.js PATH 并恢复激活状态。
- **npm 安装源**：`NpmRegistryService` 直接读写当前用户 `%USERPROFILE%\.npmrc`，只替换 `registry=` 行、保留其他配置，UTF-8 无 BOM；无 Node.js 版本时也能切换。预设地址集中在 `NpmRegistryCatalog`，界面用“名称（URL）”展示当前源。
- **菜单迁移**：`MenuCatalogVersion` 3 → 4，老用户升级时自动启用 Node.js 语言菜单并排在 Java 之后；迁移改为按历史版本逐级判断（2 加 Redis、3 加 PostgreSQL、4 加 Node.js），只补本次新增的组件，不会把用户之前手动关闭的 Redis / PostgreSQL 菜单重新打开；仅对 `IsAvailable` 的组件生效。
- **图标**：官方 Node.js logo 无法拉取，`Assets/nodejs.svg` 为本地绘制的绿色六边形 + “JS”简化图标，后续可替换为官方素材。
- **验证**：`dotnet build MyEnv/MyEnv.csproj` 通过（仅剩既有 MSB3774 环境警告）；实际下载安装、PATH 切换、npm 源切换与分页交互需人工验证。

## 最新变更（第四十二轮，2026-11-27）

- **修复数据库初始化设置对话框在窗口较矮时底部选项被裁掉**：根因是 WinUI `ContentDialog` 默认模板里的内容滚动容器 `ContentScrollViewer` 为 `VerticalScrollBarVisibility="Disabled"`，内容超过窗口高度时不会滚动，而是直接裁剪（PostgreSQL 的“允许连接的来源范围”在最底部，窗口上下变窄就完全看不到，只能把窗口拉大）。
- **修复方式**：`DatabaseInstallSettingsDialog` 内容外层包一个 `ScrollViewer`（纵向 Auto、横向 Disabled）；code-behind 在 `Loaded` 时把它的 `MaxHeight` 设为 `XamlRoot.Size.Height - 240`（下限 160），并订阅 `XamlRoot.Changed`，窗口缩放时同步更新，`Closed` 时解除订阅。
- **效果**：窗口足够高时对话框保持内容自然高度；不够高时由内部滚动条滚动，标题和“开始安装 / 取消”按钮始终可见；校验错误仍通过 `StartBringIntoView` 自动滚入视野。
- **验证**：`dotnet build` 通过（仅剩既有 MSB3774 环境警告）；实际窗口缩放和滚动行为需人工确认。

## 最新变更（第四十一轮，2026-11-26）

- **清理 34 条 MVVMTK0045 构建警告**：`[ObservableProperty]` 由字段写法统一改为 partial property 写法（`public partial bool IsLoaded { get; set; }`），涉及 `ConfigFileItem`、`DownloadTaskItem`、`InstallVersionItem`、`LanguageVersionItem`、`MenuSettingItem`、`ServiceVersionItem` 六个视图模型；属性名、特性（`NotifyPropertyChangedFor`）与对外行为不变。
- **默认值迁移**：partial property 不能带初始值，原来写在字段上的默认值（空字符串、`IsProgressIndeterminate = true`、`PauseResumeText = "暂停"` 等）全部移入对应构造函数；`MenuSettingItem` 构造函数中直接给 `_isEnabled` 的赋值改为给属性赋值。
- **验证**：`dotnet build --no-incremental` 通过，MVVMTK0045 降为 0；仅剩 1 条 `MSB3774`（本机未装 Universal CRT Debug SDK 的环境问题，可忽略）。界面绑定（x:Bind 到这些属性）行为需人工抽查。

## 最新变更（第四十轮，2026-11-26）

- **MySQL / PostgreSQL 常用配置新增“仅保存账号记录（不修改数据库）”复选框**：勾选后超级用户名（仅 PostgreSQL）和密码只写入 MyEnv 本机记录（DPAPI 凭据 + 安装记录），不连接数据库、不启动服务、不执行 `ALTER ROLE` 或重命名；密码留空仍表示不修改。适用于用户已在 Navicat 等工具里改过账号、只想让 MyEnv 记住新值。
- **服务层**：新增 `SaveAccountOnly` 模型字段；勾选时 MySQL 跳过“root 账号范围未知”拦截，PostgreSQL 跳过启动验证、临时超级用户改名和改密流程；只保存记录且无其他配置改动时直接返回，不启停服务；与其他配置一起保存时按原流程写配置 / 重启，最后更新本机记录，记录写入失败会回滚配置。成功提示明确“账号相关修改只写入本机记录，未修改数据库”，并提醒必须与数据库实际值一致。
- **文档**：README 中英文补充新选项和使用注意；JOB 记录本方案。
- **验证**：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）。复选框布局、保存提示、真实记录更新需人工确认。

## 最新变更（第三十九轮，2026-11-26）

- PostgreSQL 下载源显示名从“PostgreSQL 官方二进制”简化为“PostgreSQL”；来源 Id、下载地址和缓存键不变，下拉框仍显示提供方 `enterprisedb.com`。
- 行为确认（无代码变更）：MyEnv 无法读取其他工具（如 Navicat）里改过的数据库密码，只认 DPAPI 中保存的记录。外部改密后在常用配置里填写新密码会被当作“要设置的新密码”，程序用旧记录登录做身份验证，因此会失败并回滚；正确做法是先走服务页“密码”入口的“仅保存记录”（只同步记录）或用“当前数据库密码 + 新密码”同步修改。
- 超级用户名改名仍采用“临时超级用户 → ALTER ROLE 改名 → 新账号登录验证 → 删除临时角色”流程，这是为了绕过 PostgreSQL 不允许会话用户重命名自己的限制；Navicat 中直接用当前账号执行改名仍会报错。

## 最新变更（第三十八轮，2026-11-23）

- **PostgreSQL 支持自定义超级用户名**：安装初始化设置新增超级用户名输入框，默认 `postgres`，随版本草稿保存；`initdb` 使用 `-U <名称>` 创建。名称限制 63 字节，只允许小写字母、数字、下划线且不能以数字开头，拒绝 `public` 和 `pg_` 前缀。本地导入已有 `data` 时不会重新初始化，只记录用户确认的实际超级用户名。
- **常用配置支持真正重命名超级用户**：新增“超级用户名”字段；保存时若名称变化，先创建随机命名的临时超级用户，用临时账号执行 `ALTER ROLE ... RENAME TO`（可同时改密码）并验证新账号登录，再删除临时角色；失败时用临时角色自动还原名称和密码。服务页密码入口改为通用“超级用户密码”，对话框和提示显示实际账号名。
- **持久化与兼容**：`InstalledService` 新增 `PostgreSqlSuperUserName`，旧记录为空时按 `postgres` 处理；安装草稿、安装选项、常用配置模型全部打通。
- **验证**：`dotnet build` 通过；用 PostgreSQL 17.12 临时集群实测 `initdb -U myadmin`、临时超级用户改名 `myadmin` → `renamed`、同步改密码、新账号登录、删除临时角色全部成功。

## 最新变更（第三十七轮，2026-11-23）

- **修复 PostgreSQL 安装完成后启动立即退出**：配置文件里把 `log_truncate_on_rotation` 错拼成了 `log_truncation_on_rotation`。PostgreSQL 读取配置时把未知参数当成致命错误，进程直接以退出代码 1 结束；安装收尾的首次启动因此失败，整个安装回滚。常量已改正，配置写入位置和值保持不变。
- **修复 PostgreSQL 错误输出乱码**：中文 Windows 下 `postgres` / `initdb` / `pg_ctl` / `psql` 按系统 ANSI 代码页（CP936）输出，之前统一按 UTF-8 读取，中文字节被替换成 ``。新增 `ApplyChildProcessEnvironment`，为所有 PostgreSQL 子进程统一设置 `LANG=C`、`LC_MESSAGES=C`、`LC_ALL=C` 和 `PGCLIENTENCODING=UTF8`：错误信息固定为英文 ASCII，psql 输出固定 UTF-8，读屏与解析都不再受系统语言影响。
- **验证（端到端）**：发布新单文件 exe；使用独立数据根目录与已缓存的 18.7 EDB 压缩包，通过安装页实际安装 PostgreSQL 18.7 成功（自动端口 5432、仅本机、DPAPI 密码、实际版本 18.7），服务页启动 / 停止均成功，端口正确监听和释放，`postgresql.log` 为可读英文，`postgresql.conf` 中已是正确的 `log_truncate_on_rotation`。

## 最新变更（第三十六轮，2026-11-23）

- **新增 PostgreSQL 完整功能线**：支持 `18.7 / 17.12 / 16.16 / 15.20`，下载源为 EnterpriseDB 官方 Windows x64 二进制 ZIP（`https://get.enterprisedb.com/postgresql/postgresql-<版本>-2-windows-x64-binaries.zip`），压缩包顶层 `pgsql` 由 `ArchiveInstaller` 自动剥掉，可执行文件为 `bin/postgres.exe`。图标使用 `Assets/postgresql.png`。
- **运行模型与 MySQL 一致**：`postgres.exe` 以普通进程前台运行，不注册 Windows 服务、不写注册表、不改系统 PATH / 环境变量；`data`（含 `postgresql.conf`、`postgresql.auto.conf`、`pg_hba.conf`、`PG_VERSION`）、日志、DPAPI 凭据全部在安装目录内，删除目录即彻底卸载。
- **`Services/PostgreSqlService`**（实现 `IConfigService`）：
  - 首次安装：`initdb -U postgres -E UTF8 --locale=C --auth=scram-sha-256 --pwfile=<临时 ASCII 文件>` 初始化 `data`，密码通过 `PGPASSWORD` + `psql` 校验后写入 DPAPI 凭据；临时密码文件使用后删除。
  - 已有 `data`（存在 `PG_VERSION`）的本地导入：保留原数据和密码，只写入分配端口、补齐缺失的日志选项，连接范围记为未知。
  - 启动：先同步配置中的实际端口，检查端口占用，创建 `data/log`，再以重定向输出启动 `postgres.exe -D <data>`；以 TCP 连接回环端口 + 进程退出检测判定就绪（最长 60 秒），失败时终止进程并附带日志尾部。
  - 停止：优先 `pg_ctl -D <data> stop -m fast -w -t <秒>`，超时后等待，再按“进程名 + 主模块路径位于安装目录”强杀，不影响其他实例。
  - 配置：逐行解析 `postgresql.conf`，保留注释与顺序，替换第一处赋值、删除重复项、缺失才追加；`postgresql.auto.conf` 中已存在的同名键会同步更新，避免 auto.conf 覆盖表单值。端口改动要求服务停止；常用配置保存失败时回滚配置、端口和运行状态。
  - 密码：`ALTER ROLE postgres WITH PASSWORD ...` 通过 `psql -X -q -w -A -t` 执行，密码走 `PGPASSWORD` 环境变量不出现在命令行；密码留空表示不修改。连接范围只写 `listen_addresses` 与 `pg_hba.conf` 的固定分支（本机 / 任意主机），不接受任意 SQL。
  - 日志：开启 `logging_collector`，`log_directory='log'`、`log_filename='postgresql.log'`，日志窗口读取 `data/log/*.log`。
- **共享 UI 泛化**：`MySqlInstallSettingsDialog` → `DatabaseInstallSettingsDialog`（产品名、账号名、连接范围说明、默认端口均可配置），`MySqlAsciiPathDialog` → `AsciiInstallPathDialog`（标题与文案按组件生成），`GeneratedPasswordDialog` 支持传入产品名与账号名。旧 MySQL 专用对话框已备份到 `.trash` 并删除。
- **服务页**：密码按钮按组件显示为“root 密码”/“postgres 密码”，共用查看 / 仅保存记录 / 同步修改流程；PostgreSQL 只改密码、不改连接范围。新增“常用配置”分支和 `PostgreSqlCommonConfigWindow`（端口、postgres 密码、max_connections、shared_buffers、work_mem、maintenance_work_mem、effective_cache_size、timezone、log_min_duration_statement）；卸载说明补充 `data`、`postgresql.conf`、`pg_hba.conf`。
- **安装页**：本地导入 / 下载安装按数据库组件分支选择 MySQL 或 PostgreSQL 初始化选项；版本行摘要、设置按钮、端口建议、ASCII 路径流程全部复用；`BuildLocalImportHint` 增加 PostgreSQL 说明。
- **配置支持**：新增 PostgreSQL 语法高亮（字符串、`#` 注释、节 / 参数名、布尔值、带单位数字）、格式化（`key = value`，保留注释与顺序）和本地版本检测（`postgres --version`，正则匹配 `PostgreSQL) 18.7`）。
- **菜单迁移**：`MenuCatalogVersion` 从 2 升到 3，老用户升级时自动把 PostgreSQL 加入菜单，顺序排在 MySQL 之后、Redis 之前；迁移后立即写盘。
- **验证**：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）。本轮开发环境外网代理未启用，未实际下载 EDB 包；initdb / postgres / pg_ctl / psql 的真实链路、中文路径拦截、常用配置回滚需用户首次安装验证。

## 最新变更（第三十五轮，2026-11-23）

- **搜索命中始终可见选中**：`CodeRichEditBoxStyle` 新增 `SelectionHighlightColorWhenNotFocused`，使用主题的 `TextControlSelectionHighlightColor`。搜索时焦点在搜索框，RichEditBox 失焦后默认把选区画成透明色，代码里虽然已经 `SetRange` 选中命中文字，视觉上却像“没有选中”；现在输入搜索词后，命中内容会保持可见选中，效果接近常见 IDE 的搜索。
- **小问号提示只在鼠标悬浮时出现**：`HintIcon` 去掉 `IsTabStop` 与 `GotFocus/LostFocus` 自动打开逻辑。它常是窗口第一个可聚焦控件，窗口打开时自动获得焦点会把提示立刻弹出；现在打开常用配置不会出现常驻说明。MySQL 常用配置顶部的保存说明同时简化为“保存后会自动重启服务使配置生效。”
- **验证**：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）。搜索选中效果和提示不再自动弹出需人工确认。

## 最新变更（第三十四轮，2026-11-22）

- **安装页可直接点左侧菜单返回**：主窗口导航从 `NavigationView.SelectionChanged` 改为 `ItemInvoked`。点击已经选中的菜单项（安装页会把选中项同步为对应组件）时 `SelectionChanged` 不触发，`ItemInvoked` 仍会触发，因此无需再点安装页左上角返回；设置齿轮仍是独立按钮，不受影响。
- **Redis RDB 快照规则改为逐条编辑**：删除 `RedisRdbSavePreset` 枚举，新增 `RedisRdbSaveRule { Seconds, Changes }` 与 `RedisCommonSettings.RdbSaveRules`。`RedisConfigValues` 新增默认规则、解析、序列化和无序比较：没有 `save` 行时返回 Redis 编译时默认的 `3600 1 / 300 100 / 60 10000`（保证刚安装完展示实际生效规则），兼容一行多对和 `save ""`；列表为空保存时写入 `save ""` 关闭快照。服务层按列表逐条校验（正整数、最多 64 条、禁止重复），保存时只在规则真正变化时重写全部 `save` 行。
- **Redis 常用配置窗口调整**：窗口加宽到 920×820（最小 720×600）；端口与访问密码放在同一行，端口右侧新增“检测”按钮，可识别“当前运行实例正在使用该端口”、端口可用或已被其他进程占用（展示占用进程）；RDB 规则区占满整行，每行是“秒数 + 秒内至少 + 键数 + 个键发生变化 + 删除”，支持单条新增 / 删除，无规则时提示将写入 `save ""`。
- **配置文件打开提速**：去掉 `LoadFileAsync` 中同步 `UpdateLayout` + 全文着色的阻塞路径，改为首帧后低优先级着色；正则匹配移到 `Task.Run`，合并相邻同色区间，UI 线程复用同一个 `ITextRange` 并保持 `BatchDisplayUpdates/ApplyDisplayUpdates`。应用颜色前重新读取文本，若计算期间内容变化则丢弃旧结果并重新排队，避免把颜色写到错误位置。`_isHighlightComputing` 与 `_isApplyingHighlight` 分离，计算期间用户输入仍能正常同步草稿。
- **MySQL 初始化设置错误提示**：`ErrorText` 从对话框最底部移到版本 / 说明下方，并在显示时 `StartBringIntoView()`；窗口高度不足时不会再只露出一半。
- **MySQL 更换安装目录按钮状态**：`MySqlAsciiPathDialog` 的“继续安装”默认禁用，必须为当前选择提供有效位置后才启用（自定义目录 / 迁移 MyEnvHome）；文件夹选择后立即校验并显示具体路径的非 ASCII 错误，错误提示同样移到顶部并滚入视野。“仍然使用当前目录”始终可继续。
- **验证**：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）。9 项界面交互需人工确认。

## 最新变更（第三十三轮，2026-11-20）

- **Redis 常用配置增加端口**：`RedisCommonSettings` 新增 `Port`；`LoadCommonSettingsAsync` 先用安装记录端口兜底，再由 `redis.conf` 里的 `port` 覆盖；`SaveCommonSettingsAsync` 单独处理端口改动（占用检测、写入 `port`、校验写盘结果、同步安装记录），服务运行中改端口会先停止、写配置、再启动验证，失败时连端口元数据一起回滚。
- **常用配置改为独立窗口**：MySQL / Redis 常用配置从 `ContentDialog` 改为 `Window`，复用配置编辑器的自定义标题栏，整块标题栏可拖动，窗口可调整大小、有最小尺寸；保存 / 取消通过 `TaskCompletionSource` 在窗口关闭后返回结果，`MainWindow.OnClosed` 会调用两个窗口的 `CloseAll()`。旧 `*CommonConfigDialog` 已备份到 `.trash` 并删除。
- **提示统一为小问号**：常用配置窗口的字段说明、保存 / 重启行为说明全部改为 `HintIcon`；顶部不再重复密码明文 / 留空语义，只保留字段旁提示。设置页的缓存保留说明、退出时停止服务说明、数据根目录说明、程序位置动态说明，以及服务页端口编辑提示，都从常驻 `TextBlock` 收进小问号。
- **管理按钮自适应**：服务页管理操作从横向 `StackPanel` 改为自定义 `Controls/WrapPanel`，窗口变窄时按钮自动换行；“常用配置”移动到“修改配置文件”之前。端口输入框的最小 / 最大值改由 `AppConstants.MinTcpPort` / `MaxTcpPort` 赋值。
- **配置编辑器首次高亮**：`LoadFileAsync` 在设置文本后先 `UpdateLayout`，再同步执行 `ApplyHighlight`，让内容第一次绘制时已带颜色；只有模板尚未就绪导致同步着色未完成时，才退回原有的低优先级排队重试。
- **验证**：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）。窗口拖动 / 缩放、按钮换行、Redis 端口的真实启停与回滚、首次打开配置是否还闪烁需人工确认。

## 最新变更（第三十二轮，2026-11-20）

- **缓存保留策略**：设置页新增“缓存”分区，安装包保留时间可选立刻删除 / 3 天 / 7 天 / 30 天 / 150 天 / 不删除，默认 30 天（避免老用户升级后缓存被一次性清空）。`AppSettings.ArchiveRetention` 持久化，`NormalizeSettings` 对非法枚举回退默认值。
- **启动清理**：`ArchiveCacheMaintenance` 在 `MainWindow.RootGrid.Loaded` 后只触发一次，通过 `Task.Run` 扫描 `<数据根目录>\cache`，不阻塞 UI、不使用定时任务。删除最后修改时间早于截止时间的安装包、`.part` 和进度文件，再自底向上删除空的组件目录；只有真正删除文件时才弹提示。“立刻删除”的截止时间取主窗口创建时刻，避免误删本次启动后新下载的文件。已安装服务与配置文件不受影响。
- **配置编辑器搜索**：`ConfigEditorWindow` 新增可折叠搜索栏，快捷键 `Ctrl+F`，也提供“搜索”按钮。支持大小写不敏感查找、循环查找、Enter / Shift+Enter 前后跳转、Esc 关闭，显示“第几项/共几项”或“无结果”；命中后选中文本并滚动到可见位置。编辑区没有加载文件时禁用搜索。
- **redis-cli**：服务页 Redis 显示“redis-cli”按钮，先确认服务运行且 `PING` 返回 `PONG`，再以独立控制台窗口启动客户端并自动带上 `-h` / `-p`。密码只通过 `REDISCLI_AUTH` 环境变量传给客户端，不出现在命令行；关闭控制台不会停止 redis-server。
- **MySQL / Redis 常用配置表单**：服务页新增“常用配置”（仅 MySQL、Redis 显示），原有“修改端口”“root 密码”“Redis 密码”“修改配置文件”全部保留。
  - MySQL：端口、root 密码（单行明文，留空=不修改）、最大连接数、最大数据包、默认时区、服务器字符集、排序规则、慢查询开关与阈值。
  - Redis：最大内存与淘汰策略、AOF、RDB 快照预设、数据库数量、客户端空闲超时、最大客户端数、日志级别、访问密码（单行明文，留空保存=清除密码）。
  - 保存流程：先用同一份规则校验输入；仅修改 Redis 密码时走在线 `CONFIG SET`，无需重启；其它改动在服务运行时先停止、写配置、再启动验证；MySQL 8/9 还会先执行 `--validate-config`。启动或改密失败会还原原配置、恢复端口元数据，并尽量重启到原来的运行状态，避免留下半应用状态。
  - 配置解析遵循组件原生语义：MySQL 按 `[mysqld]` 最后一项生效、选项名 `-` 与 `_` 等价；Redis 按指令最后一次生效，`save` 多行按预设集合比较。配置里缺失的项只显示常见默认值，用户不修改就不会写回，避免无意改变隐式默认行为。
- **验证**：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）。缓存清理的真实文件删除、MySQL / Redis 实际重启与改密、redis-cli 控制台窗口需在真实安装实例上人工确认。

## 最新变更（第三十一轮，2026-11-18）

- 取消下载现在会删除该任务对应下载源的缓存：安装包、`.part` 断点和 `.part.json` 进度文件。`InstallJobManager` 注入 `AppRepository` 以获得缓存根目录，新增 `DeleteCachedDownload` 统一调用 `DownloadCache.GetArchivePath` + `ArchiveInstaller.DeleteCachedArchive`。
- 运行中取消：先中断网络请求，等下载流释放后再在 `OperationCanceledException` 分支删除缓存，避免文件仍被占用；暂停 / 失败状态的取消没有文件占用，立即删除并移除任务记录。
- 明确区分“取消”和“关闭 / 移除”：`Cancel` 删除缓存；`Dismiss` 只移除任务记录、保留缓存。安装页暂停 / 失败 / 已完成进度行的“关闭”和下载页失败任务的“移除”都调用 `Dismiss`，暂停任务在下载页的“取消”仍走 `Cancel`。
- 修复取消与安装收尾的竞态：安装器已经返回时不会再抛取消异常，原逻辑直接 `return` 会让任务永远停在“运行中”；现在失败结果按取消收尾并删缓存，成功结果说明取消来得太晚，仍按成功处理。
- README 中英文“安装与下载”补充“取消下载会同时清理该任务对应的缓存文件”。
- 验证：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 警告）；取消后缓存文件是否实际消失需人工确认。

## 最新变更（第三十轮，2026-11-18）

- Redis 下载源从 GitHub Release 直链改为 `gh-proxy` 代理：来源声明 `Proxy = DownloadProxies.GhProxy`，版本清单里仍保留 GitHub 原始地址；安装时由 `DownloadSource.ResolveDownloadUrl` 自动拼接成 `https://gh-proxy.org/https://github.com/...`。来源 Id 仍是 `redis-windows`，已有安装记录和任务恢复不受影响。
- 新增 `Models/DownloadProxy.cs`：`DownloadProxy` 保存代理显示名和前缀，`Wrap` 负责拼接原始地址；`DownloadProxies.GhProxy` 对应 `https://gh-proxy.org/`。以后接入其他代理站或给其他 GitHub 源加速时，复用这套配置即可；来源声明了 `Proxy` 后，地址和显示名会自动同步，不需要两处手改。
- `DownloadSource` 的显示名改为“名称 + 可选代理”结构：新增 `Name` 与 `Proxy`，`DisplayName` 自动计算，直连时显示名称本身，走代理时显示“名称 · 代理名”。Redis 下拉项现在显示 `redis-windows · gh-proxy`，`Provider` 改为 `GitHub`，GitHub 图标 `Assets/github.svg` 保留。其他来源的 `DisplayName` 初始化同步改为 `Name`，显示结果不变；Adoptium 的 `Provider` 同步从 `GitHub · adoptium` 统一为 `GitHub`，避免与名称重复。
- Redis 来源说明补充“通过 gh-proxy 代理加速下载”；README 中英文下载来源说明同步更新。
- 验证：Debug x64 编译 0 错误；本轮开发环境的外网代理未启用，按本地规则未改用直连，gh-proxy 地址未做实网请求验证。

## 最新变更（第二十九轮，2026-11-12）

- 新增 Redis 完整功能线（此前只有菜单占位）：`ComponentCatalog.Redis` 改为 `IsAvailable = true`，`SuggestedPortStart = 6379`，`ExecutableRelativePath = "redis-server.exe"`，`ConfigIsGenerated = true`。
- 下载源：Redis 官方不提供 Windows 版本，唯一来源为社区仓库 `redis-windows/redis-windows`，来源 Id `redis-windows`、显示名 `redis-windows`、图标 `Assets/github.svg`、类型 `GitHub`。支持 `8.10.3`（推荐）/ `7.4.11` / `6.2.24`，全部使用 `Redis-<版本>-Windows-x64-msys2.zip` 直链。
- 新增 `Services/RedisService`（实现 `IConfigService`）：
  - 安装收尾 `PrepareInstallAsync`：创建 `logs` / `data`；`redis.conf` 不存在时生成默认配置，已存在则只补缺失 / 为空的 `logfile`、`dir`，并强制 `daemonize no`（需要前台进程才能按安装目录匹配并停止），被改写时返回警告。
  - 启动：`redis-server.exe redis.conf`（工作目录 = 安装目录），缺少日志 / 数据目录时通过命令行 `--logfile` / `--dir` 兜底；TCP 探测 + `redis-cli PING` 返回 `PONG` 才算就绪；启动前把配置端口同步回安装记录。
  - 停止：先用 `redis-cli SHUTDOWN` 优雅退出，超时再按“进程名 + 主模块路径位于安装目录”强杀进程树，不影响其他实例。
  - 端口：停止状态下改 `redis.conf`，写盘后重新解析校验，失败还原。
  - 密码：读取 `requirepass`（明文，符合 Redis 原生语义）；修改时先写配置，运行中再用 `CONFIG SET requirepass` 即时生效，失败还原配置，成功后用新密码 `PING` 验证；旧密码与认证均通过 `REDISCLI_AUTH` 环境变量传递，不出现在命令行。允许空密码（即取消密码）。
  - 日志：解析配置里的 `logfile`，相对路径以安装目录为基准，默认 `logs/redis.log`；配置编辑保存后统一 CRLF、去 BOM，停止状态下同步端口。
- 新增 `Modules/RedisServiceModule` 并在 `AppHost` 注册；`LocalVersionDetector` 增加 Redis 策略（`--version` 输出 `Redis server v=x.y.z`），`ConfigFormatter` 增加 Redis 策略（trim 行尾、压缩连续空行、保留注释与指令顺序），`InstallPage` 本地导入提示补充 Redis 说明。
- 服务页：新增“Redis 密码”按钮（仅 Redis 显示），可查看并复制当前密码；修改时可选填当前密码、新密码（留空即清除）与确认；密码校验上限 128 字符、禁止控制字符。文件版本 / 可执行文件名 / 修改进程名仍仅 Nginx 显示。
- 老用户菜单迁移：`AppSettings` 新增 `MenuCatalogVersion`，`AppConstants.MenuCatalogVersion = 2`；`NormalizeSettings` 升级时把 Redis 加入 `EnabledServiceIds`，迁移后立即写盘，保证只执行一次。
- README 中英文补充 Redis 功能、版本表、`services/` 数据说明、密码明文说明与“社区构建、非官方 Windows 版本”的已知限制。
- 验证：Debug x64 编译 0 错误，无 Redis 相关警告。本轮开发环境的外网代理未启用，按本地规则未直连，因此 Redis ZIP 的实际目录结构、`redis-server --version` 输出格式、真实启停 / 密码 / 日志链路需用户首次安装验证。

## 最新变更（第二十八轮，2026-11-07）

- README 中英文同步重排：项目简介 → 主要功能 → 快速开始 → 服务与语言支持 → 系统配置目录 → 已知限制 → 仓库结构；系统截图移至文末。
- 项目简介新增“AI 主导开发”说明：从界面到核心逻辑主要由 AI 编写，作者负责需求定义、技术方案取舍和测试验收。Gitee 仓库简介保持一句话、不写“AI 开发”，AI 信息只在 README 体现。

## 最新变更（第二十七轮，2026-11-07）

- 按“安装 / 卸载零系统痕迹”清单审计 Nginx、MySQL 的全部安装逻辑：未注册 Windows 服务、未写 MySQL 注册表键、未改 PATH / `MYSQL_HOME`、未建计划任务 / 应用创建的防火墙规则 / 快捷方式；`mysqld` 通过 `--defaults-file`、`--basedir`、`--datadir` 以普通进程启动，初始化使用 `--initialize-insecure` 且 datadir 在安装目录内。Nginx 的 pid、日志和临时目录相对 prefix，均在安装目录内。
- 发现并修复唯一代码级遗漏：未设置 `tmpdir` 时 Windows 版 mysqld 会把临时表 / 排序文件写到 `TMPDIR` / `TEMP` / `TMP` / `C:\Windows\Temp`。现在生成的 `my.ini` 在 `[mysqld]` 写入安装目录内的 `tmpdir`，安装 / 启动前创建 `tmp` 目录；旧安装配置缺少 `tmpdir` 时自动补上，用户已自定义的 `tmpdir` 不覆盖。
- MySQL 卸载成功后清除该版本在 `mysql-setup-drafts.json` 中的初始化草稿（含 DPAPI 加密的 root 密码）：`IServiceModule` 新增 `OnUninstalled` 收尾钩子，`ServiceManager` 在移除安装记录后调用，异常只记警告、不影响卸载结果。下载缓存、应用日志、安装记录等 MyEnv 管理数据按用户要求保留。
- README 中英文修正卸载说明：不再声称“外部数据零残留”，改为明确“系统级无持久痕迹，MyEnv 自身管理数据保留”。
- 验证：Debug x64 编译通过；防火墙入站提示仍是 Windows 首次监听时由系统弹出，用户已决定保持现状。真实安装后 `%TEMP%` 是否不再出现该实例的临时文件需人工验证。

## 最新变更（第二十六轮，2026-11-07）

- 下载页顶部新增常驻 `InfoBar`，用于解释“哪个版本勾选了同步迁移 MyEnv.exe、为什么还没迁”。提示不可关闭，随任务状态自动更新：
  - 有勾选迁移的任务在运行 / 暂停：显示“组件 + 版本 已勾选…”，说明数据目录已迁移，exe 需等该任务完成后自动重启迁移；暂停时追加“继续并完成后才会迁移”。
  - 该任务已完成但还有其他活动任务：显示迁移已排队，全部任务结束后自动重启。
  - 没有活动任务（失败 / 取消 / 等待手动退出）：显示迁移将在应用自动重启或退出后完成。
- 迁移计划新增 `SourceDescription`：`AppRelocationService.Schedule` 和 `DataRootManager.ChangeAsync` 各增加一个可选来源参数，`InstallPage` 传入 `组件显示名 + 版本号`；`GetPendingRelocationSource()` 读取它供下载页显示。设置页发起的迁移来源为空，下载页不会显示“安装任务等待迁移”的提示。
- 失败任务“重新下载”时保留 `RestartAfterCompletion`，避免迁移计划仍在、续传成功后却不自动重启完成 exe 迁移。
- 验证：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）；提示条在不同任务状态下的实际文案与换行需人工确认。

## 最新变更（第二十五轮，2026-11-07）

- 迁移顺序确定：MySQL 中文路径流程先迁移数据、继续安装；本次安装成功后自动退出并重启，由辅助进程完成 exe 迁移。没有选择“先迁移 exe、重启后再安装”，因为那需要把下载源、版本、MySQL 初始化选项等安装意图持久化到下一次启动，失败点和重复安装风险都更高，而安装过程本身不依赖 exe 的位置。
- 二次确认：`SyncExecutableMigrationDialog`（含 `SyncExecutableMigrationScenario` 枚举）。设置页和 MySQL 中文路径流程中，勾选“将MyEnv.exe同步迁移到此文件夹下”后都会再确认一次，展示 exe 目标路径，并提供“同步迁移 / 只迁移数据 / 取消”；MySQL 场景说明“安装完成后自动重启”，设置页场景说明“迁移后可立即重启或稍后退出时迁移”。复选框仍默认勾选。
- 自动重启：`InstallJob` 新增 `RestartAfterCompletion`，`InstallJobManager.Start` 接收该参数；`MainWindow` 在任务成功完成且没有其他活动安装任务时，显示 2 秒提示后调用 `RequestExit()`。若迁移计划已被取消则不重启；安装失败 / 取消不自动重启，计划保留到用户手动退出。
- 辅助进程等待时间：原先最多等 120 秒，安装耗时超过 2 分钟时会在应用仍运行时尝试移动 exe，导致迁移失败并删除计划。改为只要父进程还在就持续等待，同时每秒检查计划文件是否存在；取消迁移仍通过结束辅助进程和删除计划完成。
- 并发安装保护：有任务运行 / 暂停时再次迁移数据根目录会被 `DataRootManager` 拒绝，因此另一个安装无法取消或改写已登记的 exe 迁移计划。自动重启会等其他任务全部结束；等待期间任一任务失败或取消，则不再自动退出（避免关掉错误提示），迁移计划保留到手动退出；若 2 秒倒计时内又启动了新任务，也会取消本次自动重启，待新任务结束后再判断。
- 文案：迁移成功提示改为“本次安装完成后应用会自动重启，以完成 MyEnv.exe 迁移”。
- 验证：Debug x64 编译 0 错误；自动重启、二次确认和超长安装等待需用 `build.bat` 单文件产物人工验证。

## 最新变更（第二十四轮，2026-11-07）

- MySQL 中文路径对话框：默认选项从“仍然使用当前目录安装”改为推荐的“更换 MySQL 安装目录”；未选目录时点“继续安装”会提示先选父目录。`Choice` 默认值同步为 `CustomDirectory`。
- 单文件识别修复：`IsSelfRelocationSupported` 不再检查 `Assembly.Location`。`build.bat` 使用 `IncludeAllContentForSelfExtract=true`，单文件版会先把 dll 解压到临时目录，`Assembly.Location` 指向临时目录而非 exe 旁边，原逻辑会误判为“不是单文件发布”并禁用 exe 同步迁移。现在只判断 exe 同级是否存在 `MyEnv.dll`（已用最小单文件程序实测：ProcessPath 为原始 exe，Assembly.Location 在 `%TEMP%\.net\...`，exe 旁无 dll）。
- 文案：两个迁移对话框的复选框由“同时迁移 MyEnv.exe（推荐）”改为“将MyEnv.exe同步迁移到此文件夹下”；README 中英文相关描述同步更新。
- 验证：Debug x64 编译 0 错误；单选默认值与复选框文案待人工确认，单文件 exe 同步迁移流程仍需用 `build.bat` 产物实测。

## 最新变更（第二十三轮，2026-11-07）

- 数据根目录指针：从 `MyEnvHome\data-root.json` 移到 exe 同级 `data-root.json`。迁移数据后不再留下只有指针文件的第二个 `MyEnvHome`；启动时仍会读取旧指针并自动升级，写入成功后清理旧指针和空目录。
- 设置页：数据根目录按钮改为“迁移…”，先弹出 `DataRootMigrationDialog` 展示迁移前后路径，并提供“同时迁移 MyEnv.exe（推荐）”复选框；新增“程序位置”区域、打开程序目录和独立的“迁移程序”按钮，用于数据已迁走但 exe 仍留在旧目录的情况。
- exe 自迁移：新增 `Core/AppRelocationService`。Windows 不允许移动运行中的 exe，因此只登记计划 `MyEnv.relocate.json`，由隐藏 PowerShell 辅助进程等待应用退出后移动 exe，再启动新 exe 并写入结果文件 `%TEMP%\MyEnv-relocation-result.txt`；下次启动读取并提示成功 / 失败。迁移前检查目标目录可写、目标 exe 不存在、源 exe 非只读。
- 数据迁移编排：`DataRootManager.ChangeAsync` 新增 `moveExecutable` 参数和 `ExecutableRelocationScheduled` / `TargetExecutablePath` 结果字段；迁移前取消旧计划并预检 exe 目标，数据迁移成功后再调度 exe；调度失败不撤销已完成的数据迁移，而是返回警告。exe 已与目标 `MyEnvHome` 同目录时自动跳过。
- MySQL 中文路径：迁移 `MyEnvHome` 的单选项新增“同时迁移 MyEnv.exe（推荐）”，选择存放位置后显示目标 exe 路径；数据迁移成功后安装继续，退出应用时再移动 exe 并重启。
- 可靠性：`AppRepository.ChangeDataRootAsync` 在迁移到非默认目录前检查 exe 同级可写，避免移动完成后 `data-root.json` 写不进去导致下次启动找不到数据；`UpdateDataRootPointer` 改为先写新指针成功后再删旧指针。新增 `FileSystemHelper.CanWriteDirectory` 统一目录写权限探测。
- 构建：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）。
- 尚未人工验证：完整 exe 迁移（退出 → 移动 → 自动重启）、设置页迁移对话框、MySQL 中文路径勾选同步迁移、单文件发布版识别。

## 最新变更（第二十二轮，2026-11-06）

- 标题栏：左上角 logo 从 18×18 放大到 22×22，图标背景整体压暗 10% 并重新生成 `app.ico` / `app.png`（多尺寸 ICO 每档单独渲染），同步 `素材/app-logo.*`；“MyEnv”字号从 12 改为 14，与导航“概览”一致。
- 设置按钮：40×40 缩小为 32×32，齿轮图标 16 改为 14，移除悬停时出现的“设置”ToolTip；改用 `SettingsIconButtonStyle` 自定义模板，模板内只保留“悬停层 + 按下层”并使用主题中性色，不再被默认模板覆盖，同时补了键盘聚焦描边；选中态的强调色底改由按钮外层的 `SettingsSelectedIndicator` 绘制，齿轮图标用两个 `FontIcon`（普通 / 强调色底文字色）切换可见性，颜色全部走 XAML `ThemeResource`，不再由代码查找主题画刷。
- 主题颜色：彻底移除 `AppAccentColor` 枚举、`AppSettings.AccentColor`、`Core/ThemeAccentCatalog`、`ViewModels/AccentColorItem`、设置页圆点色板与相关归一化 / 资源覆盖；强调色恢复为系统默认，Window/控件颜色不再被运行时改写。
- 启动闪退修复：自定义模板里把控件属性名 `FocusVisualPrimaryBrush` 当成了资源键，启动时 `XamlParseException`（白屏后退出）；改为真实存在的 `FocusStrokeColorOuterBrush`。
- 设置按钮命中区修复：显式样式未设置对齐时仍沿用默认 Button 样式的“靠左 + 垂直居中”，按钮实际只有 14.4×14.4，悬停高亮只包住图标；在 `SettingsIconButtonStyle` 中显式设置 `HorizontalAlignment` / `VerticalAlignment=Stretch`，按钮撑满 32×32，图标同时居中。
- 验证：Debug x64 编译 0 错误（35 条既有 MVVMTK0045 AOT 警告）；Release 单文件发布后启动无异常；用临时诊断驱动视觉状态确认悬停层不透明度 0→1、按下层 1、Normal 复位为 0，截图像素验证悬停 `#EAEAEA`、按下 `#EDEDED`、常态 `#F3F3F3`；UIA 确认按钮 40×40（32 DIP @125%）、无 ToolTip、选中态强调色正常、返回概览后恢复。临时诊断代码已移除。

## 最新变更（第二十一轮，2026-11-05）

- 导航：下载菜单从概览之后移到“语言”分组之后；设置从 `FooterMenuItems` 的整行菜单改为 `PaneFooter` 中的 40×40 齿轮按钮，悬停和选中只高亮按钮本身；新增 `SyncSelection` / `ClearNavigationSelection` / `UpdateSettingsButtonState`，在菜单重建和直接跳转设置页时保持按钮选中态。
- MySQL 端口：安装完成时从 `InstalledService.Port` 读取实际端口刷新版本行摘要；已安装且草稿端口为空时显示“端口 N（自动分配）”，不再永远显示“端口自动分配”。
- 概览：删除“当前 Java 环境”统计卡片，只保留运行中服务、已安装服务版本、已安装语言版本三项。
- 配置编辑器：删除 `RichEditBox.KeyboardAccelerators`（Ctrl+Shift+Z / Ctrl+Y），保留 `PreviewKeyDown` 自定义撤销 / 重做，消除按键时弹出的快捷键悬浮提示。
- 安装页标签：“推荐”“已安装”标签统一为 `Height=20` + `VerticalAlignment=Center` + 水平 Padding，修复文字在背景色中贴顶错位。
- 主题颜色：新增 `AppAccentColor` 枚举（System + 蓝 / 青 / 绿 / 紫 / 橙 / 洋红）、`Core/ThemeAccentCatalog`、`ViewModels/AccentColorItem`；设置-外观新增圆点色板，点击立即保存并应用，保存失败回滚选中态。启动时在创建主窗口前覆盖 `Application.Resources` 中的系统强调色、`AccentFillColor*`、`AccentTextFillColor*`、`TextOnAccent*`、`AccentButton*`、复选 / 开关 / 滑块 / 进度控件资源；复用画刷实例、后续只改 Color / Opacity。
- 图标：重绘为浅色蓝绿渐变的圆角方形 + 深青色终端提示符 `>_`，生成 16–256 多尺寸 `app.ico` 与 512 `app.png`，同步 `素材/app-logo.png`、`app-logo.ico`；旧图标已备份到 `.trash`。
- 验证：Debug x64 编译 0 错误（36 条既有 MVVMTK0045 AOT 警告）；上述 UI 与主题色效果待人工确认。

## 最新变更（第二十轮，2026-11-04）

- 提示统一：删除设置 / 安装 / 语言 / 概览 / 服务页的常驻 `InfoBar`，成功 / 警告 / 错误一律走顶层 `ToastHost`（成功 3.2 秒、警告 5 秒、错误 6.5 秒，最多 3 条）；`ContentDialog` 只保留卸载、重命名、root 密码、本地导入、MySQL 安装设置、生成密码等必须确认或填写的操作。
- 数据根目录：所选目录只是“存放位置”，程序固定在其下创建并使用 `MyEnvHome`（所选目录本身叫 `MyEnvHome` 则直接使用）；只有目标 `MyEnvHome` 已存在且非空（忽略 `data-root.json`）时才拒绝切换。
- 下载中心：概览后新增“下载”一级菜单，徽标显示运行中 + 已暂停任务数；页面支持暂停 / 继续、取消 / 移除、失败重下；概览页显示最多 3 条正在下载（`OverviewDownloadItemLimit = 3`）。
- MySQL 详情精简：不再显示可执行文件、文件版本、初始化服务器版本、root 连接范围、连接命令；“修改进程名”仅 Nginx 显示。
- root 密码：合并为单个“root 密码”按钮；只读展示已保存密码并支持复制；“仅保存记录”只更新 DPAPI 与安装记录，“同步修改数据库密码”会真正改库（服务停止时自动启动，完成后恢复停止）。
- 自动刷新：新增 `Pages/IRefreshablePage`；主窗口订阅安装记录与任务状态事件，在 UI 线程只刷新当前页面，概览 / 服务 / 语言页已实现。
- 验证：Debug x64 0 错误；上述 UI 流程仍待人工确认（见文末）。

## 功能现状

- 基础框架：无边框主窗口、NavigationView 分组为“概览 / 数据库 / Web 服务 / 文件服务 / 语言 / 下载”，主题（浅色 / 深色 / 跟随系统）/ 材质（云母 / 亚克力）、设置即时生效、侧栏与内容双向联动、托盘、全局快捷键、单实例唤醒、可选的“退出时停止所有服务”（含进程内文件服务器）、默认菜单按组件 `IsAvailable` 生成；设置入口为面板底部 32×32 齿轮按钮。
- 文件服务：FTP / WebDAV 为进程内服务（参考 daen-env），无需下载安装；支持启停、端口 / 监听地址 / IPv6 / 根目录、FTP 连接数 / 空闲超时 / 被动端口、WebDAV 路径前缀 / 匿名只读、多账号与按用户根目录 / 只读权限、原始 JSON 配置编辑（保存失败自动回滚）、日志查看、复制连接信息；配置与日志在数据根目录内，默认文件根在 `file-servers/{ftp,webdav}/root`。
- 数据目录：单一根目录 + 固定 `MyEnvHome` + 整树迁移（同盘移动重试、跨盘复制、失败回滚）；旧布局首次启动自动迁移并可重试。指针位于 exe 同级，因此不会产生第二个 `MyEnvHome`；迁移时可选择让 exe 在退出后自动搬到新位置并重启，单文件发布版可用。
- 安装体系：`InstallJobManager` 按“组件 + 版本”后台并发安装，离开页面不中断，支持暂停 / 续传 / 取消（取消会删除该任务的下载缓存，“关闭 / 移除”保留缓存）；多下载源（Nginx 官方；Java OpenJDK / Microsoft / Adoptium；Node.js 官方；MySQL 仅官方 CDN；PostgreSQL 仅 EnterpriseDB 官方二进制；Redis 社区构建经 gh-proxy）；本地导入先检测版本，可选“复制到安装目录”或“直接使用原目录”；下载后核对程序文件版本；分段并发下载（最多 8 连接）+ `.part` 续传 + 停滞重试 + 单连接回退。版本数超过 5 个的语言（当前为 Java、Node.js）在安装页使用倒序分页、版本号搜索与已安装 / 未安装筛选。
- Nginx：安装、启停、端口修改与冲突进程识别、配置编辑（include 递归发现、格式化、`nginx -t` + reload）、错误 / 访问日志、卸载、中文安装目录启动、进程重命名。
- MySQL：支持 5.7.44 / 8.4.13 / 9.7.4；初始化设置按版本草稿（端口、连接范围、DPAPI 密码）；端口留空自动分配，安装完成后版本行显示实际端口；root 密码查看 / 仅保存 / 同步修改；常用配置可勾选“仅保存账号记录”只同步本机密码记录；逐行解析 `my.ini`；启动时增量监控错误日志并快速失败；配置读取时归一化编码；非 ASCII 路径提前提示；多实例 `mysqlx` 与端口冲突处理；连接命令带 `-P`。
- PostgreSQL：支持 18.7 / 17.12 / 16.16 / 15.20（EnterpriseDB 官方 Windows x64 二进制）；首次安装 initdb 初始化 `data`，默认创建 postgres 超级用户（名称可在安装设置中修改）并设置密码（DPAPI），已有 `data` 的本地导入保留原数据与密码；端口、连接范围（本机 / 任意主机）按版本独立设置；启停、端口修改、“超级用户密码”查看 / 仅保存 / 同步修改、常用配置表单（可重命名超级用户，勾选“仅保存账号记录”时只同步本机账号记录）、配置编辑、日志查看、卸载；`postgresql.auto.conf` 同名键同步；所有支持版本要求 ASCII 安装路径。
- Redis：支持 6.2.24 / 7.4.11 / 8.10.3（`redis-windows` 社区 Windows 构建，下载经 `gh-proxy` 代理）；安装时生成或修补 `redis.conf` 并创建 `logs` / `data`；启停、端口修改、“Redis 密码”查看 / 修改 / 清除、配置编辑（保存并重启）、日志查看、打开安装目录、卸载；`redis-cli PING` 判定启动就绪，`SHUTDOWN` 优雅停止；日志与数据默认以相对路径写在安装目录内。
- Java：支持 9.0.4 / 11.0.2 / 17.0.2 / 21.0.2 / 22.0.2 / 23.0.2 / 25.0.2（25.0.2 推荐；9.0.4 为官方 tar.gz 归档包）；多源安装、本地导入、用户级环境切换（直接写 HKCU，系统 PATH 抢占时切换后给出警告）、当前版本标记、卸载清理用户级环境变量；安装列表倒序分页、版本号搜索、已安装 / 未安装筛选。
- Node.js（JavaScript）：官方 ZIP 20 个版本、本地导入、用户级 PATH 切换（切换前检测系统 PATH 抢占并引导手动清理，不提权）、npm 随版本切换；展示运行中 npm 版本（读不到时回退随包版本）；查看 / 切换 npm 安装源（官方、淘宝、腾讯、华为、清华、自定义）；安装列表倒序分页、版本号搜索、已安装 / 未安装筛选；当前版本标记、卸载清理 PATH。
- 配置编辑器：独立窗口；`RichEditBox` + 按组件策略高亮；include 文件发现与“未加载”徽标；格式化；保存并重载（Nginx）/ 保存并重启（MySQL、PostgreSQL、Redis）；每文件草稿、光标与撤销历史；纯文本复制粘贴；滚动位置保持；自定义滚动条。
- 日志查看器：独立窗口、自动刷新、向上翻看时保持滚动位置。
- 提示与图标：`ToastHost` 浮动提示、`HintIcon`、组件 favicon（缺失回退字体图标）；应用图标为压暗后的浅蓝绿渐变圆角方形 + 深青 `>_`，标题栏、任务栏、托盘与 exe 共用。
- 版本校验与展示：服务页显示程序文件版本、MySQL 初始化服务器版本与带端口的连接命令。
- 模块化：服务 / 语言注册表 + MySQL 版本策略；配置高亮 / 发现 / 格式化 / 编辑均为策略模式。

## 关键决策

- 免安装单文件发布，不写系统级环境；牺牲体积换零依赖分发。
- 托盘菜单固定使用 `SecondWindow`（XAML MenuFlyout 由透明窗口承载），菜单项必须绑定 Command；PopupMenu 模式只执行 Command 且样式是旧式 Win32，已废弃。
- 构建 / 清理脚本放在仓库根，以 `%~dp0` 为仓库根，发布 `MyEnv\MyEnv.csproj` 到根目录 `build\`；`clean.bat` 保留 `build/MyEnvHome`，避免误删用户数据。
- 版本号规则：除非用户明确要求修改，版本号永不修改；版本号只在 `MyEnv\MyEnv.csproj` 的 `<Version>` 维护，`build.bat` 读取后输出 `build\MyEnv-<版本号>.exe`（不加 `v` 前缀）；用户要求改版本号时在 `updateLog\` 写中英文更新日志。
- 数据只保留一个根目录，五个子目录固定派生，便于整体备份；指针文件固定在 exe 同级 `data-root.json`，不再放在 `MyEnvHome` 内，从根上避免出现第二个只有指针的 `MyEnvHome`。切换时整树迁移，避免记录与文件分离。
- 运行中的 exe 无法移动：需要“程序随数据一起走”时，只登记迁移计划，退出后由隐藏 PowerShell 辅助进程移动并重启；不是立即移动，也不能在应用运行时完成。单文件发布版才允许自动迁移，多文件版移动单个 exe 会丢失依赖 dll。
- 数据迁移和 exe 迁移必须“先数据、后 exe、失败不回滚数据”：exe 调度失败只给警告，因为数据已经安全迁移；反过来先搬 exe 再搬数据失败会让程序和数据分离且无法回退。迁移前先预检 exe 目标，避免走一半才发现 exe 搬不了。
- 数据根目录选择使用“所选目录下的固定 `MyEnvHome`”，用户可以选任意已有文件夹，MyEnv 数据与用户文件天然隔离；只有 `MyEnvHome` 自身非空时才拒绝。
- 旧布局迁移采用“移动 + 重试 + 失败回滚”，完成判断以 `MyEnvHome\config` / 指针存在为准，不破坏性删除，失败后下次启动可继续。
- 成功提示用窗口内顶层浮动 Toast，而不是系统通知；错误也必须自动消失且不改变页面布局。页面内 InfoBar 会挤动内容并配合滚动定位导致跳页，已全部移除。
- Java 与 Node.js 的切换统一为“只写用户级变量 + 系统级只读检测”：系统 PATH 存在抢占条目时先弹窗列出条目与手动删除步骤，用户删干净并点“重新检测”通过后才切换；不请求管理员权限、不修改系统注册表。旧版“UAC 同步系统 `JAVA_HOME`”已移除：系统 PATH 写死其他 JDK 路径时它解决不了问题，还会出现“界面已切换、cmd 没变”的半完成状态。
- Node.js 只维护用户 PATH，不引入 `NODE_HOME` 等自定义变量，也不提权：官方 Windows ZIP 直接平铺 `node.exe` / `npm.cmd`，PATH 已足够；切换前检测系统 PATH 中真实包含 node.exe 的其他目录（含 nvm 符号链接目录），列出后由用户手动删除，删干净才切换，避免出现“标记成功但实际未生效”。
- npm 安装源不走 `npm config set` 子进程，而是直接编辑 `%USERPROFILE%\.npmrc`：没有安装 Node 时也能切换，避免 PATH 未生效导致写到别处；保留其他配置行，只维护 `registry`，新行追加在末尾（npm 取最后一次出现的值）。
- 版本分页 / 搜索 / 筛选只在“版本数 > 5”的组件出现，且只对这一类组件按版本号倒序显示；MySQL 等小版本量组件保持原有目录顺序和“推荐”优先，避免一次改动影响所有组件。
- Nginx / MySQL 都不注册 SCM，按安装目录匹配进程；停止 / 卸载不误杀其他实例。MySQL 数据、tmp、配置、日志、DPAPI 凭据全部在安装目录内，删目录即零系统残留；MyEnv 自身管理数据保留，MySQL 卸载时额外清除该版本的初始化草稿。
- MySQL root 密码用 DPAPI（当前用户）加密；连接范围只有“仅本机”（删除 `root@'%'`）和“任意主机”（创建并授权 `root@'%'`）两个固定分支，不接受界面传来的任意 SQL。
- MySQL 8.4 / 9.7 需要纯 ASCII 安装路径，**不再使用临时盘符映射**（用户明确拒绝盘符出现在资源管理器 / 任务管理器）；安装前提示更换目录、迁移 `MyEnvHome` 或坚持使用当前目录，初始化时再次校验并给出明确错误。
- PostgreSQL 也走“安装目录内一切”的零系统痕迹模型，但启动方式与 MySQL 不同：用前台 `postgres.exe -D <data>` 常驻，便于重定向输出、按安装目录绑定进程；停止用 `pg_ctl stop -m fast -w`，超时才按“进程名 + 主模块路径”强杀。`initdb` 与 `--pwfile` 在非 ASCII 路径下不可靠，因此所有支持版本统一要求 ASCII 安装路径，不做部分版本放行。
- PostgreSQL 配置写入必须同时考虑 `postgresql.auto.conf`：它优先于 `postgresql.conf`，只改主文件会出现“表单显示已保存、实际不生效”。只在 auto.conf 已存在同名键时同步，不主动往 auto.conf 写新键，避免改变 PostgreSQL 自身的配置分层。
- PostgreSQL 密码使用 DPAPI 保存在 `data` 内；连接范围只通过 `listen_addresses` + `pg_hba.conf` 的“仅本机 / 任意主机”固定组合实现。服务页改密码不改变范围，常用配置也不接受任意 SQL。
- 常用配置的账号 / 密码修改提供“仅保存账号记录”开关：用户已在外部工具改过账号时，只更新 DPAPI 与安装记录，不连接数据库、不启动服务；PostgreSQL 勾选后用户名也按用户声明写入记录，后续 psql 操作可能因实际账号不存在而失败，因此成功提示必须明确风险。
- PostgreSQL 超级用户名由 MyEnv 记录并用于所有 psql 管理操作，默认 `postgres`；旧记录为空时按默认值处理。改名不能以当前账号编辑自己，统一采用“创建随机临时超级用户 → 由临时账号在事务中改名并验证 → 删除临时账号”的流程；失败必须还原名称、密码和安装记录，临时账号删除失败要在结果中明确提示用户手动清理。
- MySQL / PostgreSQL 共用通用数据库初始化对话框、ASCII 路径对话框和密码生成对话框，产品名、账号名、连接范围说明、默认端口由调用方传入；不为两个数据库复制两套近乎相同的界面。
- 默认安装与运行产出必须位于数据根目录内；单个服务可选择数据根目录之外的自定义安装目录，该目录由 MyEnv 独占管理（`IsCustomInstallPath`），卸载可删除，且不能与数据根目录互相包含。
- 每个 MySQL 版本单独生成 `my.ini`：5.7 用 `mysql_native_password` + `utf8mb4_unicode_ci`；8.x / 9.x 用 `caching_sha2_password` + `utf8mb4_0900_ai_ci`，写 `mysqlx=0`，文件固定 ASCII、UTF-8 无 BOM、CRLF。
- MySQL 配置统一“逐行读取 + 按 MySQL 语义取最后一次出现的选项”，不用带 `$` 锚点的整段正则；端口替换覆盖所有 `port=` 行，缺失才补写。
- MySQL 启动是否成功以错误日志为准、TCP 探测为辅：`ready for connections` 给出实际端口，端口一致才算成功；日志持续有新增时不触发快速失败，避免误判 InnoDB 崩溃恢复。
- 配置编辑器抽象 `IConfigService`：Nginx 多文件 + `nginx -t` + 重载；MySQL 单文件 + “保存并重启”，8.x / 9.x 保存后先 `--validate-config`，失败自动还原。
- MySQL 只保留官方 CDN 一个下载源：8.4.13 / 9.7.4 用 GA 直链，5.7.44 用官方 archives；没有可信第三方源。
- Redis 官方不提供 Windows 版本，唯一来源是社区仓库 `redis-windows/redis-windows`；界面明确标注“社区维护的 Windows 构建”，不冒充官方支持。GitHub Release 直链在部分网络环境经常不通，Redis 下载统一走 `gh-proxy` 代理，来源显示名带代理后缀。
- 下载代理采用独立模型：`DownloadSource.Name` 只放来源自身名称，`Proxy` 描述代理站，`DisplayName` 自动追加“ · 代理名”，`ResolveDownloadUrl` 自动给原始地址套代理前缀。这样新增 GitHub 源时只需指定 `Proxy`，新增代理站只需在 `DownloadProxies` 增加配置，界面名称和实际下载地址不会各写各的。
- Redis 密码沿用原生 `requirepass` 明文存放在 `redis.conf`，不用 DPAPI：外部客户端和 `redis-cli` 都必须直接读取该配置；`CONFIG SET requirepass` 能让运行中的实例立即生效，但配置文件仍是唯一持久化来源，所以先写文件、再改运行实例，失败还原文件。
- Redis 的 `logfile` / `dir` 默认写成相对安装目录的 `./logs/redis.log` / `./data`，启动时工作目录设为安装目录：数据根目录迁移或 exe 迁移后绝对路径不会失效。
- Redis 安装收尾强制 `daemonize no`：Windows 构建以前台进程运行才能按“进程名 + 主模块路径”绑定安装目录并可靠停止；用户配置里的 `daemonize yes` 会被改写并给出警告。
- Redis 启动是否成功以 `redis-cli PING` 返回 `PONG` 为准，不只看进程和 TCP 端口；停止优先 `SHUTDOWN`，超时才按安装目录强杀，避免误伤其他实例。
- Redis 密码认证通过 `REDISCLI_AUTH` 环境变量传递，不出现在命令行；允许空密码表示取消密码，上限 128 字符并禁止控制字符。
- 新增服务 / 语言组件要同步提升 `MenuCatalogVersion`：老用户 `EnabledServiceIds` / `EnabledLanguageIds` 是持久化列表，只改 `IsAvailable` 不会自动出现在菜单里；迁移后立即写盘，避免每次启动重复追加。版本号按“服务 + 语言”共用，v4 用于加入 Node.js；迁移必须按历史版本逐级判断，否则升级时会把用户此前关闭的旧组件重新加入。
- Nginx 中文路径用“安装目录作为工作目录 + 相对 `-p .` / `-c conf/nginx.conf`”解决；限制只存在于中文绝对 `-p` 参数，不要再用 junction。
- 下载缓存按 URL 哈希区分；缓存清理必须同时删 `.part.json` / `.part.json.tmp`。
- “取消”与“关闭 / 移除”语义分离：取消表示用户放弃这次下载，必须清掉安装包和断点缓存；关闭进度区域或移除失败任务只是收起界面，保留下载缓存供续传或重新下载，避免误删。运行中取消必须等下载流退出后再删文件。
- 托盘图标用嵌入资源，保证单文件发布后可用。
- 设置分两类：下拉框 / 勾选 / 排序 / 目录选择 / 颜色圆点后立即写入并应用；文本输入（应用名、快捷键）需点“应用”确认。
- 设置入口使用 `PaneFooter` 中的独立按钮，而不是 `FooterMenuItems`：NavigationView 整行菜单的悬停高亮无法只作用于图标，独立按钮才能做到“只有设置按钮变色”；悬停 / 按下背景必须用自定义模板分层，不能依赖默认 Button 模板的主题资源。自定义模板的 `Normal` 状态必须显式把悬停 / 按下层透明度归零（并恢复按钮整体不透明度），否则鼠标移出后高亮可能残留，按钮看起来一直“亮着”。设置页选中态的强调色底放在按钮外层的 `Border` 上，按钮模板只负责交互反馈，避免相互覆盖。
- 应用图标采用程序化绘制（圆角方形 + 渐变 + 圆头终端符号），不使用带黑边的位图底；多尺寸 ICO 每档单独渲染，避免从 1024 缩小时细节糊掉。
- 单实例采用“命名互斥量 + Ready 事件 + 广播注册消息”；第二进程不初始化 `AppHost`，避免并发写配置；所有窗口消息共用 `WindowMessageRouter`。
- 语法高亮 / 配置发现 / 格式化均采用策略模式，按组件 Id 注册，规则“先命中优先”，颜色按明暗主题解析。
- 提示信息收敛：说明文字用 `HintIcon`（自行控制 `ToolTip.IsOpen` 以绕开系统约 1 秒延迟）；动态状态（端口、进度、错误）保持可见。
- 本地导入采用“校验 → 目标父目录 staging → 递归复制 → 整体改名”，不移动源目录；拒绝源=目标、目标在源内部。“直接使用原目录”用 `IsInPlace` 标记，卸载只删记录。
- 删除自定义下载源：自定义源需要用户提供 ZIP 直链、校验弱；本地导入已覆盖“已有安装包”的需求。
- 日志查看器、配置编辑器使用独立 `Window` 而不是 ContentDialog：ContentDialog 由窗口内 Popup 承载、无独立 HWND、不可拖动；独立窗口也解决了对话框内滚动回弹问题。
- Nginx 配置发现以主配置所在目录为基准（与 nginx `conf_prefix` 一致），支持绝对路径、`*`/`?` 通配符、多级 include；未加载文件只扫描建议目录中的 `.conf`，非递归、限数量。
- 配置格式化：Nginx 按花括号层级缩进、压缩指令间空白、压缩连续空行；引号、`#` 注释、指令顺序原样保留；未知格式原样返回。
- 多实例区分采用“重命名主程序”而非设置进程显示名（Windows 无公开 API）；Nginx 的 `-s` 信号依赖 pid 文件，改名安全；改名只动主程序，不改配置 / 日志 / PID。
- 滚动条修复用“自定义 ScrollViewer 模板 + 代码显式赋值”，并保留 `ScrollingIndicatorStates`；不要依赖窗口级隐式样式。
- 下载采用 A（分段多连接）+ B（缓冲 / HTTP 调优）+ E（停滞重连）；不做 C（多源测速，增加启动延迟）和 D（BITS，COM 复杂、受组策略限制）。
- 分段下载采用“探测 → 预分配单文件 → 按偏移并发写入”：`Range: bytes=0-0` 探测，`.part` 预分配，`RandomAccess.WriteAsync` 按偏移写；比“分段临时文件再合并”省一次读写与双份磁盘。
- 分段可用性以实际响应为准：返回 200 / 416 / `Content-Range` 不符即判定断点失效，清空重来一次后回退单连接；`If-Range` 只用强 ETag 或 Last-Modified。
- 安装任务由 `InstallJobManager` 统一持有，页面只订阅显示；任务 key 为“组件 + 版本”，允许并发；`Generation` 丢弃暂停 / 取消后的旧回调。
- 下载源按“来源”建模，每个 `DownloadSource` 有自己的版本列表；`ComponentDefinition.Versions` 只是 UI 去重合集；已开始任务固定使用创建时的来源。
- 配置编辑器采用“每文件草稿 + 关闭时统一保存”：切换文件不弹框，关闭时列出所有脏文件批量保存；刷新列表前必须先 `CaptureCurrentFileState`。
- 撤销 / 重做使用自定义“编辑前快照 + 分组”栈，而不是 RichEditBox 原生栈；原生撤销会被语法着色污染，且 `UndoLimit = 0` 后仍须在 `PreviewKeyDown` 拦截。
- 配置编辑器未保存状态只由“实际文本与保存基准的差异”决定；文本变更经低优先级同步合并，文件列表就地合并而不是 `Clear()` 重建。
- 选择文本时不读全文、不无条件着色；`SelectionChanged` 只记录光标与“正在选择”标记，着色由 `_isHighlightPending` 控制。
- 数据根目录切换、root 密码拆分、下载中心不做历史、自动刷新统一订阅等决策见“最新变更”对应条目。
- MySQL 初始化设置采用“单文件 + 按版本记录”的草稿（`config/mysql-setup-drafts.json`）；密码只存 DPAPI Base64，解密失败按无密码处理，不存明文。
- MySQL 设置改为“每次安装弹窗 + 每版本草稿”：点击安装按版本读取草稿，确认后的选项被任务捕获；已有 `data` 的导入只确认端口。
- MySQL 初始化设置全部可选：端口留空自动分配；密码留空生成 16 位加密随机密码并弹窗确认（先复制到剪贴板），不用空密码或固定默认密码。
- 安装页采用“单卡片 + 行内来源下拉框”，来源作为版本的筛选条件；MySQL 设置入口在版本行内，优先复用已保存设置。
- MySQL 设置弹窗保持 `ContentDialog` 居中，不改可拖动窗口；只有长文本编辑（配置、日志）使用独立 Window。
- 配置编码在读取时统一归一化，而不是只在生成时保证；每次读取都去 BOM 并重写为 UTF-8 无 BOM。
- `--validate-config` 提前到初始化之前，避免初始化到一半失败留下 `data`；5.7 不支持则跳过。
- 版本正确性采用“文件版本 + 服务器版本”双校验：下载 / 解压 / 导入后读程序文件版本；MySQL 初始化后 `SELECT VERSION()`，不一致则清理本次 `data`。
- 模块与策略边界：管理器只负责跨组件通用流程（下载、端口、版本核对、进度），组件差异进 `IServiceModule` / `ILanguageModule`，MySQL 版本差异进 `IMySqlVersionPolicy`。
- MySQL 本地版本检测读取 PE 版本资源，不执行 `mysqld --version`（中文路径会截断非 ASCII argv[0]）；Nginx 无版本资源，仍执行 `nginx -v`。
- 多实例连接歧义交给界面表达：显示文件版本、初始化版本、监听端口和带 `-P` 的连接命令，并提示省略端口可能连到另一个实例。
- 代码里动态改色的画笔统一走 `ThemeBrushes.Resolve(element, key)`（第四十九轮）：主题切换应用在窗口根元素上，按 `element.ActualTheme` 从 `App.xaml` 的自定义 `ThemeDictionaries` 取色，才能保证切换后颜色正确；不要再用 `Application.Current.Resources` 查含主题变量的画刷。XAML 里能静态确定的颜色直接写 `{ThemeResource ...}`；运行 / 停止这类二态圆点用双 `Ellipse` + 可见性切换，不再用转换器。
- 运行状态批量检测用共享进程快照（`ProcessSnapshot` + `ServiceManager.GetRunningStatesAsync`，第四十九轮）：轮询场景按进程名只枚举一次进程；启停等关键操作仍用实时 `IsRunningAsync`，避免缓存陈旧导致“停止错进程 / 判定未停止”这类风险。

## 踩过的坑

### 构建 / 发布
- 单文件发布体积异常：`build\MyEnvHome` 位于项目目录内时会被 MSBuild 默认 glob 扫描，发布从 97 MB 膨胀到 570 MB。csproj 必须加 `<DefaultItemExcludes>$(DefaultItemExcludes);build\**</DefaultItemExcludes>`。
- 从 csproj 用 `for /f "tokens=2 delims=<>"` 取 `<Version>` 会得到 `Version`：csproj 里该行有前导空格，而空格不在 `delims` 中会进入第一个 token；必须写成 `delims=<> `（末尾带空格）。
- 单文件 exe 改名后启动报 `MainWindow..ctor` 的 `XamlParseException`：WinUI 单文件发布把内容解压到 `%TEMP%\.net\<exe 文件名>\<hash>\`，运行时按 exe 文件名查找同名 PRI（默认 `$(TargetName).pri` = `MyEnv.pri`）；只改输出文件名会导致找不到资源。发布时用 `-p:ProjectPriFileName=MyEnv-<版本号>.pri` 让 PRI 与改名后的 exe 同名，并在发布前删掉 `bin\x64\Release` 下残留的旧 `*.pri`（残留文件会被一并打进单文件包）。
- 构建输出路径不同：带 `-p:Platform=x64` 输出到 `bin\x64\Debug`，普通 `dotnet build` 输出到 `bin\Debug`；测试数据只存在于对应路径。`build.bat` 固定带 x64 并用 `-o` 指定发布目录。
- 生成图标脚本不要用无 BOM 的 UTF-8：Windows PowerShell 5.1 会按 ANSI 读取，中文注释会破坏语法并报“缺少右括号”。脚本保存为 UTF-8 with BOM 即可。
- ICO 不能直接用 PNG 帧：`System.Drawing.Icon` / GDI+ 无法解码 PNG 压缩帧，托盘图标会渲染成彩色噪点（资源管理器可能正常，但 H.NotifyIcon 走 GDI+）。必须写 32 位 DIB（`BITMAPINFOHEADER` + BGRA 倒序 + AND 掩码）。另外 `Icon(path, 256, 256)` 可能只返回 128×128，不能拿它判断 ICO 是否包含 256 帧。
- `x:Bind` 用到的公开属性类型会触发生成构造代码：`DownloadTaskItem.Job` 为 public 时，编译器为带 required 成员的 `InstallJob` 生成初始化并报 CS9035；只供代码使用的属性必须标 `internal`。
- `x:Bind` 把空字符串绑到 `Image.Source` 不会得到 null，而是抛 `ArgumentException`，且绑定在 `MeasureOverride` 中执行会直接终止应用（即使 `Image` 已 `Collapsed`）。必须用转换器返回 `null`，SVG 用 `SvgImageSource`。
- `Border` 只能有一个子元素，图标同时放 `Image` 和 `FontIcon` 会报 `WMC0035`，需用 `Grid` 包住再二选一。
- WinUI `Window` 不是 `FrameworkElement`：Window XAML 的 DataTemplate 里用 `{x:Bind ..., Converter=...}` 会报“无法从 Window 转换为 FrameworkElement”，改为在视图模型暴露 `Visibility`。
- `AppWindow.Closing` 弹未保存确认框时必须先把 `args.Cancel = true`，否则事件已放行、窗口直接关闭；还要用标志防止重复弹框。
- WinUI 3 的 `Colors` 类在 `Microsoft.UI` 命名空间，而 `Color` 仍在 `Windows.UI`；只写 `using Windows.UI` 会报 CS0103（找不到 `Colors`）。
- 横向 `StackPanel` 里的 `Border` 默认会被拉伸到整行高度，内部 `TextBlock` 因此贴顶；“推荐 / 已安装”这类胶囊标签要固定 `Height` + `VerticalAlignment=Center`。
- WinUI 3 项目中 `[ObservableProperty]` 用字段写法会报 MVVMTK0045（AOT 不兼容），应使用 partial property 写法；partial property 不允许初始化器，默认值必须放进构造函数。CommunityToolkit.Mvvm 8.4+ 支持该写法（需 C# 13+）。
- `MSB3774 找不到 SDK“Microsoft.UniversalCRT.Debug”` 是 Visual Studio 未安装 UWP C++ / Universal CRT Debug 组件导致的环境警告，与代码无关，可忽略。

### 窗口 / 控件 / 绑定
- 页面内 `InfoBar` + `ScrollViewer.ChangeView` 会让“报错”表现成“整页跳到顶部”；提示移到窗口顶层浮层后滚动位置才不受影响。
- 当前 SDK 的 `InfoBadge` 没有 `Severity` / `InfoBadgeSeverity`，只能设 `Value`；写 Severity 会报 CS0117 / CS0103。
- `[ObservableProperty]` 属性在 `x:Bind` 中默认 `OneTime`，必须显式 `Mode=OneWay` 才会更新（`IsDirty` / `IsLoaded` / `PortText` 都踩过）。
- 设置页初始化下拉框会触发 `SelectionChanged`，没有 `_isLoading` 守卫会把默认值写回配置；侧栏滚动联动必须做防抖 + 程序滚动抑制，否则选中项会跳。
- 两个功能都要子类化主窗口 WndProc（快捷键、单实例）时不能各自 `SetWindowLongPtr`，后装的会覆盖前一个；统一用 `WindowMessageRouter`。
- H.NotifyIcon 2.4.1 的 `SecondWindow` 菜单在高 DPI 下用 `RasterizationScale=1.0` 测量，表现为菜单变窄、文字不全、出现滚动条；2.5.0-beta.3 修复，不要降级。
- 自动化模拟拖动在受限会话中无效，不能用“窗口没移动”判断标题栏有问题；`ValuePattern.SetValue` 也可能只改文本不提交（NumberBox 需聚焦、Ctrl+A、输入、Tab），测试应回读值。
- `{ThemeResource FocusVisualPrimaryBrush}` 会让应用启动即抛 `XamlParseException`（白屏闪退）：`FocusVisualPrimaryBrush` 只是 `Control` 的属性名，不是资源键。模板聚焦描边要用 `FocusStrokeColorOuterBrush`（或其别名 `SystemControlFocusVisualPrimaryBrush`）。
- 显式 `Style` 不写 `BasedOn` 时，Button 仍会拿到主题默认样式里的 `HorizontalAlignment=Left` / `VerticalAlignment=Center`，放进固定尺寸容器后按钮只有内容大小（实测 14.4×14.4），悬停高亮只包住图标且图标靠左。自定义图标按钮必须显式设 `Stretch` 撑满容器。
- 受限会话里 `SetCursorPos` / `GetCursorPos` / `CopyFromScreen` 会失败（光标不动、屏幕捕获“句柄无效”），不能靠真实鼠标验证悬停。可临时用 `VisualStateManager.GoToState(button, "PointerOver", false)` 驱动状态，并沿可视化树读取模板层 `Opacity`，配合 `PrintWindow` 截图像素对比来验证。
- 主题切换后代码取色失真：`Application.Current.Resources.TryGetValue("SystemFillColorSuccessBrush")` 按应用级主题解析，而本应用把 `RequestedTheme` 设在窗口根元素上，浅色 / 深色切换后会拿到另一套颜色（甚至取不到）。动态改色必须按 `element.ActualTheme` 查自定义 `ThemeDictionaries`（第四十九轮 `ThemeBrushes`）；代码构建的弹窗文字颜色优先用带 `ThemeResource` 的 `Style`，避免无父级元素时无法解析主题。
- 自动化在 ContentDialog 打开时再次点击底层按钮会抛“Only a single ContentDialog can be open at any time”，这是模态层的正常阻挡，不是产品缺陷。
- WinUI `ContentDialog` 默认模板的内容区 `ContentScrollViewer` 是 `VerticalScrollBarVisibility="Disabled"`（滚动被禁用），内容高于窗口时不会出现滚动条，而是直接裁掉底部；内容长的对话框必须自己包一层 `ScrollViewer`，并按 `XamlRoot.Size` 限制高度（第四十二轮 `DatabaseInstallSettingsDialog` 已修复）。
- `HintIcon` 若设置 `IsTabStop=True` 并处理 `GotFocus` 打开 ToolTip，会成为窗口打开时第一个获得焦点的控件，提示因此自动弹出，看起来像常驻说明。只做鼠标悬停提示时不要让它参与 Tab 焦点。

### 配置编辑器 / 日志
- `RichEditBox.Document.GetText` 用单个 `\r` 表示换行，末尾总附加段落标记；处理时先统一 `\r\n`/`\r`→`\n`，再只去掉最后一个 `\n`，否则保存多空行、着色错位。`SetText` 前也统一成 `\n`。
- 不能在打开时拿磁盘原文当保存基准：控件往返差异会让文件一打开就显示“未保存”。正确做法是 `SetText` 后从控件读回文本作为 `_baselineText`。
- 语法高亮要先恢复全文默认前景色再应用规则，否则旧颜色残留；规则按“先命中优先”跳过已着色区间，避免注释 / 字符串里的关键字二次着色。
- 着色 / 整段 `SetText` 会重置内部 ScrollViewer 偏移，必须记录并恢复；`TextChanged` 里不要 `GetText`，大文件着色要设上限。首次着色要等布局完成，但不要在 `SetText` 后同步 `UpdateLayout` 阻塞首帧，改为低优先级排队（第三十四轮）。
- 日志查看器每次刷新重设 `TextBox.Text` 会把滚动位置重置。内容未变直接跳过；变化时用内部 ScrollViewer 的 `VerticalOffset / ScrollableHeight` 判断是否在底部，在底部才跟随，否则恢复偏移。判断底部不能用 `SelectionStart`。
- 覆盖式 ScrollBar“末端差一块”源于默认模板布局，修复必须让 `ScrollContentPresenter`、垂直条、水平条跨满 2 行 2 列；自定义模板不能省略 `ScrollingIndicatorStates`，否则滚动条一直不可见。
- 控件模板内部的 ScrollViewer 不保证命中窗口 / 页面资源里的隐式 `Style`，必须在取到后显式赋值，并在首次布局完成后取。
- 默认 `SelectionFlyout` 是带粗体 / 斜体 / 下划线的 `TextCommandBarFlyout`，只在 XAML 删按钮无效，必须整体设为 `null`；需要右键编辑则自建 `ContextFlyout`。
- `RichEditBox` 失焦后的选区默认是透明色（模板里的 `SelectionHighlightColorWhenNotFocused` 为 Transparent）。搜索框持有焦点时，编辑器里 `SetRange` 选中的命中文字完全看不见；必须显式把该属性设为主题选区画刷，搜索命中才会像 IDE 一样保持选中。
- `RichEditBox.Document.UndoLimit = 0` 不能阻止控件消费 `Ctrl+Z`，自定义撤销必须挂 `PreviewKeyDown` 并 `e.Handled = true`。
- `RichEditBox.KeyboardAccelerators` 会在按键时弹出系统快捷键提示浮层（本次的 Ctrl+Shift+Z 悬浮窗）；自定义撤销已在 `PreviewKeyDown` 处理时不要再注册加速器。
- 撤销栈不能保存“提交后的当前状态”，否则下一次撤销会继续往前跳，表现为一次撤光；必须保存编辑前快照并分组（停顿 500ms、Enter/Tab、点击、粘贴等为边界，每组最多 50 个状态）。
- `RichEditBox` 默认粘贴会解析富文本 / 图片，曾导致 `WinUIEdit.dll` 原生崩溃（`c0000005`）；改为 `Paste` 事件自读纯文本、限制长度。
- Nginx 的 `#` 注释只认 `\n`，WinUI TextBox 可能只留 `\r`，注释会吞掉后续配置；保存前统一 CRLF。
- 配置 include 解析必须先去掉 `#` 注释且只认行首（允许缩进），否则指令值里的 `include` 会被误判；通配符展开前只对第一个通配符之前的目录调用 `Path.GetFullPath`。
- Nginx 相对 include 的基准是主配置文件所在目录（`conf_prefix`），不是 `-p` 安装目录；`include mime.types;` 解析到 `conf/mime.types`。
- “只改行首缩进”的格式化在已对齐文件上看不出变化，必须同时规范化行内空白、压缩连续空行。
- 配置编辑器首次着色不能在 `SetText` 后同步 `UpdateLayout()` + 全文着色：第三十三轮这样做消除了“先黑后绿”，但把打开文件卡在首帧之前；第三十四轮已改为首帧后低优先级着色。正则匹配放 `Task.Run`，UI 线程只复用单个 `ITextRange` 写颜色，应用前重新读取文本确认未变化；`_isApplyingHighlight` 只包住短暂时格式写入，后台计算用独立标记，避免吞掉用户输入的 `TextChanged`。
- 文件列表 `Clear()` 重建会丢选中并闪烁；改为就地合并（复用对象、更新 `IsLoaded`、移动 / 插入 / 删除）。
- 配置草稿在列表重建 / 重新读盘时丢失：切换前先 `CaptureCurrentFileState`，`LoadFileAsync` 优先恢复 `_drafts`；保存单个文件只更新该文件的 `BaselineText`。

### 下载 / 安装任务
- 安装页不能在 `OnNavigatedFrom` 里取消 `CancellationTokenSource`：页面销毁不代表用户取消安装；页面只解除订阅，取消必须用户明确点击。
- 任务完成后会从 `InstallJobManager` 移除，不能靠任务列表判断“已安装”；版本行应以 `AppRepository.IsVersionInstalled` 为准。
- 并发安装时端口检测有竞态：`FindFreePortAsync` 必须串行化并登记“已预留但未写入记录”的端口，在 `finally` 释放。
- 端口建议只看安装记录会漏掉正在下载 / 暂停的版本；必须同时排除预留端口和任务捕获的端口。
- `.part` 被预分配为完整长度，绝不能用 `FileInfo.Length` 当已下载字节；有 `.part.json` 的是分段预分配，没有才是旧单连接断点。
- 探测 `Range: bytes=0-0` 返回 206 不代表后续每个 Range 都成功；每个分段仍要检查状态码与 `Content-Range`，异常回退单连接。
- `If-Range` 只接受强校验器，弱 ETag（`W/`）会被服务器返回 200 完整内容；没有强 ETag 用 Last-Modified，两者都没有就不发。
- 下载慢先区分单连接限速与本地开销：本机单连接约 1.9 MB/s，4 条 Range 约 13.8 MB/s；增大缓冲区突破不了单连接上限。
- 解压失败重下 / 换源必须同时删 `.part.json` 与 `.part.json.tmp`，否则会带旧进度续传导致文件不一致。
- 官网压缩包通常多一层版本目录（`nginx-1.30.6\`、`jdk-21.0.2\`），本地导入必须选包含可执行文件的根目录；复制用 staging 再整体 `Directory.Move`，拒绝源=目标、目标在源内。
- 本地导入若用 `Directory.Move` 直接移动会破坏用户文件；必须复制，失败清理 staging。
- MySQL 下载地址不能凭规律猜：`archives/mysql-8.4/...8.4.13...zip` 实测 404，GA 包在 `Downloads/MySQL-8.4/...`；新增版本必须实际请求确认。
- GitHub Release 直链在部分网络环境经常不通，可用 `gh-proxy.org` 这类前缀代理（把原始地址直接拼在代理域名后）。代理地址本身仍是合法的 HTTPS URL；下载缓存按完整 URL 哈希，换源后会生成新的缓存文件，不会误用旧直链的 `.part`。
- `Path.GetExtension("xxx.tar.gz")` 只返回 `.gz`：下载缓存不能直接用它拼扩展名，否则 tar.gz 会被当成普通 ZIP 走错解压分支；必须单独识别 `.tar.gz` / `.tgz` 并保留完整扩展名。
- 解压 ZIP 统一用 `ZipFile.ExtractToDirectory`，tar.gz 用 `GZipStream` + `System.Formats.Tar.TarFile.ExtractToDirectory`（.NET 内置，避免依赖外部 tar.exe）；两者共用 staging 目录 + 单层根目录剥离逻辑。

### Java 环境
- “Java 切换后 cmd 版本不变”不是写入失败，而是 Windows 进程 PATH 永远“系统在前、用户在后”；必须同时读 HKLM 的 `Path` / `JAVA_HOME` 并展开 `%JAVA_HOME%` 才能还原真实优先级。
- 系统 PATH 写死其他 JDK 的 bin（如 `...\languages\java\21.0.2\bin`、Oracle `javapath`）时，提权同步系统 `JAVA_HOME` 也覆盖不了——这是旧 UAC 同步机制被移除的原因。现在统一在切换前只读检测、列出冲突条目让用户手动删除，程序不碰系统级变量。
- 检测系统 PATH 抢占只认“目录里真实存在 node.exe / java.exe”的条目，不要按目录名猜：nvm 的 `D:\develop\nvm\nodejs` 表面是“nvm 的链接”，实际就是一个含 node.exe 的目录，会被正确识别为 Node 抢占条目。

### Node.js 环境
- Windows 版官方 ZIP 解压后没有额外的 `nodejs` 外层目录内容差异：`node.exe`、`npm.cmd`、`node_modules` 全在版本目录根，因此 PATH 只需要这一个目录，不要拼接 `bin`。
- npm 版本查询不能靠 `npm.cmd --version` 的 PATH 解析（未激活时可能调到系统 node / npm）；直接用所选版本的 `node.exe` 执行 `node_modules/npm/bin/npm-cli.js --version`。
- 换 npm 源不要调用 `npm config set`：未安装任何 Node.js 或 PATH 未生效时会失败或写到非预期位置；直接改 `.npmrc` 才能始终只影响当前用户。
- 用户 PATH 无法覆盖机器 PATH 中写死的 node 路径；切换前必须检测系统条目并引导用户手动删除，删干净才切换。只弹“切换成功但可能不生效”的警告会让界面状态与 cmd 实际结果矛盾。
- 卸载 / 取消激活时只能删除本程序写入的 Node.js 路径（含 `languages/javascript/` 下的旧受管路径），不能按“含 node.exe”盲删用户自己的路径。
- 官方 logo SVG 在当前网络下拉取失败（网页与 CDN 均不可达）；先使用本地绘制的简化图标，不要因为图标缺失阻塞功能。

### 安装页分页 / 搜索
- 分页数据必须保留完整 `_items`，只把过滤后的子集放进绑定集合；若直接改写绑定源，搜索框输入或取消筛选后无法恢复。
- 两个状态筛选框是“异或”语义：都不选或都选 = 全部，只选一个才过滤；不要写成“选了几个就交集几个”，否则默认状态会变成空列表。
- 搜索 / 筛选变化要重置到第 1 页；安装完成刷新列表时也要重算页数和当前页，避免停留在已不存在的页码。
- `OrderByDescending` 本身已经会反转顺序；如果再传一个“反向比较器”会变成升序（最旧版本在前）。排序用普通升序比较器 + `OrderByDescending` 即可。

### MySQL
- 中文安装目录问题：8.4 / 9.7 读取非 ASCII 的 basedir / datadir 会失败，junction 也会因 reparse point 失败；历史盘符映射方案（`DefineDosDevice` / `subst`）已彻底移除，不要再实现。改为安装前提示更换目录 / 迁移 `MyEnvHome` / 坚持安装，初始化时明确报错。
- 只把 `--basedir` / `--datadir` 换成虚拟路径还不够：`ProcessStartInfo.FileName` 若是中文路径的 `mysqld.exe`，MySQL 会在非 ASCII 的 argv[0] 处截断，后续参数全部丢失，`data` 被初始化到盘符根目录。日志里 `(mysqld x.y.z) starting` 前的 argv[0] 可用来判断是否截断。
- `my.ini` 带 BOM 会报 `Fatal error in defaults handling`（`Found option without preceding group ... line 1`）；UTF-16 同样触发。只保证生成时无 BOM 不够，每次读取都要检测并归一化为 UTF-8 无 BOM。
- 同一错误还有第二种成因：目录规范化去掉结尾分隔符后手工拼 `my.ini` / `data`，得到 `.../9.7.4my.ini`；凡是传给外部程序的目录参数都要先保证结尾分隔符。
- 用带 `$` 锚点的正则处理 CRLF 会静默失败（行尾残留 `\r`）；表现是改端口后文件多出一个 `[mysqld]`、旧端口仍生效。必须逐行解析。
- MySQL 对重复 `[mysqld]` / `port` 取最后出现的值；读取和替换都必须按此语义，不能只改第一处，也不能“找不到就插入新段”。
- 生成的 `my.ini` 不能带 BOM 或中文注释；5.7 按 ANSI 读取，8.x 兼容性也不一致。路径由命令行传入，不写死。
- 初始化前不能只判断 `data` 是否存在（流程会先建空目录），要判断 `data\mysql` 系统库是否生成。
- 多实例同时运行会争用 X Plugin 默认的 33060，8.x / 9.x 配置写 `mysqlx=0`，主端口交给端口分配器。
- MySQL 客户端参数顺序有硬性要求：`--no-defaults` 必须第一个，`mysqladmin shutdown` 必须最后一个；密码走 `MYSQL_PWD`。空密码用 `--password=`，避免交互提示。
- 5.7 的 `IDENTIFIED WITH mysql_native_password` 不能套到 8.4 / 9.7（9.x 已移除该插件），root SQL 必须按主版本分支生成。
- 正常启动不能传 `--console`（Windows 上会抑制错误日志文件），改为 `--log-error=<运行根>/data/<计算机名>.err`，并与 `GetLogFiles` 共用命名规则；`--console` 只用于初始化和校验。
- 进程存在不等于就绪：`mysqld.exe` 要初始化 InnoDB、加载系统库后才监听。服务页轮询若只看进程会先显示“运行中”再弹失败；启动 / 停止期间必须暂停轮询。
- 增量日志监控必须在启动进程之前记录文件末尾偏移，否则会把上次的 `ready for connections` 当成本次成功；读取用 `FileShare.ReadWrite | FileShare.Delete`，并保留未完成的半行。
- Windows 上 MySQL 9.7 会同时有父子两个 `mysqld.exe`，真正监听的是子进程；不能因看到两个进程就误判重复启动。
- 日志窗口是 Nginx / MySQL 共用的，标题不能写死 `Nginx`。
- 多实例同时运行时 `mysql` 客户端不写 `-P` 会连 3306，图形工具也可能保存同一端口；出现“两个库查到同一版本”先确认连接端口，不要先怀疑下载 / 初始化。
- MySQL 本地版本检测不能执行 `mysqld --version`（argv[0] 截断可能退化成启动服务器），用 `FileVersionInfo` 读 PE 版本资源；`nginx.exe` 没有版本资源，不能套用。
- `FileVersionInfo.FileVersion` 返回四段（`8.4.13.0`），用户填写三段；比较前用 `VersionText` 规范化，显示时去掉为 0 的 Revision，否则会把正确文件误判为版本不符。
- 安装页“按版本保存草稿”不能在 `SelectionChanged` 里用当前 `SelectedItem` 作保存键（事件触发时已是新版本）；必须先保存 `_mySqlDraftVersion` 再加载，程序化加载时用 `_isUpdatingMySqlDraft` 阻止反向保存。
- `OnNavigatedFrom` 在窗口直接关闭时不一定触发；MySQL 草稿还需在页面 `Unloaded` 和开始安装前各保存一次。
- DPAPI 加密失败只能丢弃密码字段并记录警告，绝不能把明文写进 `mysql-setup-drafts.json`。
- 数据目录必须固定在安装目录的 `data` 下，`my.ini` 也不能把日志 / 数据 / 临时文件写到安装目录外，否则“删目录即卸载”不成立；Windows 版 mysqld 未配置 `tmpdir` 时会使用 `TMPDIR` → `TEMP` → `TMP` → `C:\Windows\Temp`，因此生成的配置必须显式写安装目录内的 `tmpdir`。卸载只允许删除“服务安装根目录”内的路径。

### Redis
- redis-windows 的 ZIP 实际目录结构本轮未能联网实测（代理未启用）：`ArchiveInstaller` 只会剥掉唯一顶层文件夹，因此要求包根或唯一顶层目录下直接存在 `redis-server.exe`；若包内多套一层，安装会报“未找到 redis-server.exe”，需要按真实结构调整。
- Windows 构建带 msys2 运行时依赖 dll，必须整目录安装，不能只保留 `redis-server.exe` / `redis-cli.exe`。
- 不配置 `logfile` 时 Redis 日志只输出到 stdout，应用内日志窗口会一直是空的；安装收尾必须补齐 `logfile`。`dir` 缺失时 `dump.rdb` 会落在工作目录，需显式写 `./data`。
- Redis 配置与 MySQL 一样是“后面同名指令覆盖前面”，读取必须按行取最后一次出现的值，不能只改第一处；值可能带双引号，需要去引号并处理转义。
- 修改端口不能依赖 `CONFIG SET port`：Redis 不支持运行时切换监听端口，必须停止实例、改配置再启动；因此端口修改限定在停止状态。
- `redis-cli -a <密码>` 会把密码暴露在进程命令行，统一改用 `REDISCLI_AUTH` 环境变量。
- 启动就绪不能只看 TCP 端口：Redis 监听后仍可能因配置错误拒绝命令，必须 `PING` 得到 `PONG`；密码错误时 `PING` 返回 `NOAUTH`，可据此报出“密码不匹配”。
- `daemonize yes` 会让进程脱离应用的管理关系，Windows 构建上还可能直接启动失败；安装收尾统一强制 `daemonize no`。
- Redis 版本检测执行 `redis-server --version`，输出形如 `Redis server v=8.10.3 sha=...`，正则必须匹配 `v=` 前缀，不能套用 Nginx / Java 的格式。

### PostgreSQL
- EDB 的 Windows 二进制 ZIP 顶层是 `pgsql`，`ArchiveInstaller` 会剥掉唯一顶层目录，因此安装根下必须直接出现 `bin/postgres.exe`；若包结构变化，需要同步调整解压规则，否则会报“未找到 bin/postgres.exe”。
- `initdb` 要求目标 `data` 为空；判断“已有实例”不能只看 `data` 是否存在（流程会先建空目录），要看 `data\PG_VERSION`。`data` 非空但没有 `PG_VERSION` 时必须拒绝并提示，避免把用户文件当成可初始化目录清掉。
- `initdb --pwfile` 的路径和内容都不能带 BOM / 非 ASCII；密码文件放在安装目录内的临时位置，写完 UTF-8 无 BOM，用完在 `finally` 里删除，不能留在磁盘上。
- `postgres.exe` 必须以前台进程启动并重定向 stdout/stderr；不要用 `pg_ctl start` 常驻，否则拿不到启动错误输出，也难以按安装目录绑定进程。停止用 `pg_ctl stop -m fast -w`，`-w` 会等待真正关闭；没有 `-w` 就强杀有损坏数据文件的风险。
- `postgresql.auto.conf` 的优先级高于 `postgresql.conf`。只改主文件会出现“界面显示已保存、服务器仍用旧值”；必须读取 auto.conf，若其中已有同名键则一起更新。反过来也不能主动把所有键写进 auto.conf，否则用户之后用 `ALTER SYSTEM` 修改会被悄悄覆盖。
- `listen_addresses` 只能重启生效；改连接范围时 `postgresql.conf` 的 `listen_addresses` 与 `pg_hba.conf` 必须一起改。`pg_hba.conf` 当前由 MyEnv 整体生成（头部注明 Generated by MyEnv），用户手工添加的规则会在下一次切换范围时被覆盖，这是已知取舍。
- `log_min_duration_statement` 的单位是毫秒，`-1` 关闭、`0` 记录全部；界面不要按秒接收，否则 0.5 秒这类值会被截断成 0。
- 日志收集默认关闭，且 `logging_collector` 不会替应用创建 `log_directory`；安装 / 启动前必须自己创建 `data/log`，并写入 `log_directory='log'`、`log_filename='postgresql.log'`，否则日志窗口永远为空。
- 日志轮转参数名是 `log_truncate_on_rotation`（truncate，不是 truncation）。拼错后 PostgreSQL 把它当成未知参数，启动时直接以退出代码 1 结束，而且错误发生在配置解析阶段，`lc_messages` 还没生效，最容易表现为“启动立即退出 + 乱码”。
- PostgreSQL 子进程在中文 Windows 上默认按 CP936 输出。统一给子进程设置 `LANG` / `LC_MESSAGES` / `LC_ALL` = `C`，并给 psql 设置 `PGCLIENTENCODING=UTF8`，比按系统代码页猜测编码稳定；否则错误输出会和 UTF-8 读取方式冲突，显示成 ``。
- `psql` 默认会交互式提示密码，后台调用必须加 `-w`（永不提示），密码走 `PGPASSWORD` 环境变量，不能拼进命令行；加 `-X` 忽略用户 `.psqlrc`，`-A -t -q` 才能得到干净的单值输出。
- `postgres --version` 的输出是 `postgres (PostgreSQL) 18.7`，版本号在右括号之后，正则要匹配 `PostgreSQL\)`，不能套用 Java / Redis 的 `version` 格式。
- 首次安装完成前的版本校验用 `SHOW server_version;`，不要用 `SELECT version()`（输出带平台编译信息，难比较）。校验失败时只清理本次新建的 `data`，不能删除导入前就存在的目录内容。
- PostgreSQL 不允许当前会话用户重命名自己：用 `postgres` 账号执行 `ALTER ROLE "postgres" RENAME TO ...` 会返回 `ERROR: session user cannot be renamed`。必须另建一个具有 SUPERUSER 权限的临时角色，由它执行改名；临时密码随机生成、只走 `PGPASSWORD`，完成后立即 `DROP ROLE`。
- `initdb -U` 只设置首次初始化的超级用户名；对已有 `PG_VERSION` 的导入实例不会再执行 initdb，因此安装设置中的名称只作为记录，不能假设改名已经发生。导入时若名称填错，后续密码等管理操作会连接失败。
- 超级用户名会进入 SQL 标识符和 `initdb` 参数：限制为 63 字节以内、只允许 `[a-z_][a-z0-9_]*`，并拒绝 `public` / `pg_` 前缀，避免大小写折叠、引号转义和内置角色冲突；写 SQL 时仍统一使用双引号标识符转义。
- 常用配置的密码字段语义是“要设置的新密码”，不是“当前密码”。密码在外部被修改后直接填入新值，程序会用已保存的旧密码验证而失败；MySQL / PostgreSQL 现已提供“仅保存账号记录”复选框来只同步本机记录，服务页密码入口仍支持填写当前密码同步修改。

### 数据迁移 / 其他
- 运行中的 exe 不能被 `File.Move` 覆盖；必须等进程退出后由外部进程移动。辅助进程必须等待父进程真正消失再重试移动，并在移动后启动新 exe；只移动文件不重启，用户会以为程序“消失”了。
- 辅助脚本由 PowerShell 5.1 执行：`.ps1` 必须写成 UTF-8 with BOM，否则中文注释会按 ANSI 解析报错；路径不要拼进脚本，全部通过环境变量传递，避免中文路径和引号转义问题。
- 判断是否单文件发布版不能检查 `Assembly.Location`：使用 `IncludeAllContentForSelfExtract=true` 时，单文件版会把 dll 解压到 `%TEMP%\.net\...` 再加载，`Assembly.Location` 指向临时目录，会被误判为多文件版。唯一可靠依据是 exe 同级是否存在 `MyEnv.dll`；存在说明是开发 / 多文件发布，移动单个 exe 会缺少依赖。
- 辅助进程等待父进程退出不能设置固定的 120 秒上限：安装可能持续更久，超时后它会在应用仍运行时尝试移动 exe，失败后删除计划，退出时反而不会迁移。应持续等待，并同时检查计划文件是否已被取消；取消迁移时靠结束辅助进程和删除计划收尾。
- exe 已移动但新 exe 启动失败时，不能写“FAILED”并尝试启动旧 exe（旧文件已不存在）；应单独记录“已移动但启动失败”，提示用户手动运行新路径。
- 数据根目录切换会取消之前登记的 exe 迁移计划；不取消的话，用户再次修改目录后，退出时 exe 会被搬到已经作废的旧目标。
- 数据根目录指针在 exe 同级时，exe 目录可能不可写（如 Program Files）：迁移到非默认目录前必须先探测写权限，否则数据搬完后指针写不进去，下次启动会按默认目录找数据。
- 数据根目录“非空”判断必须忽略 `data-root.json` 指针文件，否则默认 `MyEnvHome` 因记录了自定义位置而永远无法切回。
- 迁移时先 `CreateDirectory` 目标子目录会导致 `Directory.Move` 因“目标已存在”失败；应先移动、再补齐空目录。
- 不能用“`MyEnvHome` 是否存在”判断迁移完成：失败后应用仍会创建 `cache/logs`；应检查 `MyEnvHome\config` 或指针，并支持向已存在目录合并。
- 迁移中 `JsonFile.Load` 读损坏 JSON 会调用 `AppLog`，提前创建 `MyEnvHome` 导致 `Directory.Move` 失败；迁移必须用不写日志的静默读取，损坏文件备份到旧目录。
- 服务 / 语言目录移动失败曾被静默忽略，导致“迁移成功但部分数据留在旧布局”；核心目录必须移动成功，否则回滚；杀毒软件可能短暂占用目录，需重试。
- 移动整个发布目录后，settings 与安装记录里保存的绝对路径会指向旧位置；需重新选择目录或重新安装。
- 端口占用漏判：Windows 允许 `0.0.0.0` 与已监听的 `127.0.0.1` 同时 Bind；Bind 前必须先查系统监听表。
- Mica / Acrylic 在远程桌面、虚拟机或部分显卡下即使 `IsSupported()` 为 true，视觉上也可能回退纯色；不要用截图判断 API 是否生效。
- Nginx 中文路径曾被误判为“完全不支持”，真实限制只是中文绝对路径传给 `-p` 参数；把安装目录设为工作目录、传相对参数即可。
- 旧配置编辑用 ContentDialog 承载 RichEditBox 会滚动回弹；独立 Window 内用 Grid 星号行承载即可避免对话框自适应尺寸影响。
- 托盘菜单用 PopupMenu 模式时不触发 `Click`、只执行 Command，且会转成旧式 Win32 菜单；必须用 SecondWindow。

- FTP / WebDAV 默认监听 `127.0.0.1`、默认账号 `admin / admin`，密码以明文保存在数据根目录 `config/*.json`（Basic / FTP 认证需要明文校验）；WebDAV 绑定非本机地址可能受 Windows URL ACL 限制需要管理员权限（第五十五轮）。
- 进程内文件服务器（FTP / WebDAV）没有独立安装版本，不进入 `installed-services.json` 和安装页；菜单开关 / 排序仍统一由 `EnabledServiceIds` / `ServiceOrder` 管理。

## 待办事项

- 实现 Python、Rust 多版本环境管理。
- 下载校验：为每个版本提供 SHA256 并校验下载文件。
- 可选：下载中心保留已完成 / 已取消任务的历史（当前只展示运行中、暂停和失败）。
- 可选：迁移成功后清理旧 `config` 备份目录。
- 可选：开机自启、服务自动启动、代码签名、自动更新。
- 可选：多源测速 / 自动切换（方案 C）、BITS 后台传输（方案 D），均暂不实施。
- 不处理：防火墙入站提示（用户明确保持现状；若以后要消除，优先改为仅监听 `127.0.0.1`）。

## 待人工验证

- 第四十三轮（Node.js）：在安装页打开 Node.js，确认版本倒序、每页 5 条、页码和总数正确；搜索版本号（如 `24`）并切换已安装 / 未安装筛选，确认结果与页数同步、清空后恢复；安装 26.13.1 后确认语言页显示 node 与 npm 版本、环境卡片显示 PATH 中 node / `node -v` / `npm -v`，切换版本后新开终端 `node -v` 生效、npm 随之切换；系统 PATH 中存在其他 node 时确认出现警告；切换 npm 源到淘宝 / 腾讯 / 华为 / 清华再切回官方，确认 `%USERPROFILE%\.npmrc` 只改 `registry` 行、其他配置保留；卸载当前版本后确认 PATH 清理、语言页状态正确；本地导入一个已解压的 Node.js 目录，确认版本识别和 npm 展示正常。
- 第四十轮（仅保存账号记录）：分别打开 MySQL / PostgreSQL 常用配置，勾选“仅保存账号记录”并填入与数据库不一致的密码，确认保存后提示“未修改数据库”，重启 MyEnv 后重新打开表单显示新记录，且用旧密码仍能连接数据库（确认实际密码未变）；不勾选时输入新密码保存，确认数据库密码真正改变；勾选并同时修改端口 / 参数，确认配置改动生效、账号只写本机；PostgreSQL 同时改超级用户名并勾选仅保存，确认安装记录显示新名称但数据库角色未重命名（旧名称仍可连接），再把记录改回实际名称。
- 第三十八轮（PostgreSQL 超级用户名）：在安装设置中把超级用户名改为自定义名称（如 `myadmin`），完成安装后用该账号和密码通过 psql 登录，确认 `current_user` 为新名称；打开常用配置确认显示实际超级用户名，改名并保存，确认服务重启后旧名称无法登录、新名称可登录，再次打开常用配置显示新名称；改名时填写错误的新密码或让新账号验证失败，确认名称和密码自动还原、安装记录同步回滚；本地导入一个已有 `data` 的实例，填写实际超级用户名，确认数据保留且后续密码操作使用该名称。
- 第三十六轮（PostgreSQL）：用 EnterpriseDB 源安装 18.7，确认 ZIP 解压后 `bin/postgres.exe` 能被识别、`initdb` 成功、`data` 下生成 `PG_VERSION` / `postgresql.conf` / `pg_hba.conf`，安装完成能用 postgres 密码通过 psql 登录且 `SHOW server_version` 与安装记录一致；启动 / 停止后确认没有残留 `postgres.exe`，日志窗口能读到 `data/log/postgresql.log`；修改端口、常用配置（含 shared_buffers 等内存参数）并保存，确认服务重启后实际生效；故意写错内存值 / 时区 / 端口被占用，确认被拦截或回滚；在中文路径下选择安装 / 导入，确认弹出 ASCII 路径提示且不能继续；本地导入已有 `data` 的实例，确认数据与密码保留、只改端口；卸载后确认整个安装目录被删除，安装记录与 `postgresql-setup-drafts.json` 中该版本记录消失；服务页“postgres 密码”分别验证仅保存记录与同步修改数据库密码。
- 第三十五轮（搜索选中 / 提示）：在配置编辑器按 `Ctrl+F` 输入关键词，确认焦点仍在搜索框时编辑器中的命中文字保持可见选中，继续输入时选中位置随结果更新；打开 MySQL / Redis 常用配置，确认不再自动弹出顶部说明，只有鼠标悬浮小问号时才显示，且 MySQL 文案已简化。
- 第三十四轮（导航 / Redis 规则 / 打开速度 / MySQL 对话框）：进入安装页后直接点击左侧当前组件菜单，确认立即回到该组件主页；刚安装完 Redis 打开常用配置，确认端口、密码在第一行、端口检测可用，RDB 区默认展示 `3600 1 / 300 100 / 60 10000` 三行，单条新增 / 删除并保存后 `redis.conf` 的 `save` 行为符合预期（全部删除时应写入 `save ""`）；确认重复规则与空输入会被拦截；打开较大的 Nginx / MySQL / Redis 配置文件，确认打开明显变快且高亮仍然出现；MySQL 初始化设置输入 `123456`，确认密码长度提示完整显示；更换 MySQL 安装目录未选目录时“继续安装”为灰色，选择含中文的父目录后立即出现带路径的提示且按钮保持灰色。

- 第三十三轮（常用配置窗口 / 提示 / 换行 / 高亮）：打开 MySQL 与 Redis 的“常用配置”，确认窗口可拖动、可缩放，标题栏拖动不误触按钮；把窗口缩窄后确认管理按钮自动换行且不被裁掉，并确认“常用配置”排在“修改配置文件”之前；在 Redis 常用配置中修改端口，分别验证停止状态保存、运行中自动停止→启动→监听新端口，以及端口被占用 / 新配置启动失败时能还原原端口并恢复运行；确认所有字段说明只在小问号中显示，顶部没有重复的密码说明；打开任意配置文件，确认打开速度正常且高亮能正常出现（第三十四轮已改为后台着色，不再要求首帧即带颜色）。
- 第三十二轮（缓存 / 搜索 / redis-cli / 常用配置）：把“缓存”改为“立刻删除”并重启，确认 `MyEnvHome\cache` 下旧安装包、`.part` 和进度文件被清理、已安装服务不受影响，且主界面启动不被阻塞；在 Nginx / MySQL / Redis 配置编辑器中按 `Ctrl+F`，确认大小写不敏感、循环查找、Enter / Shift+Enter 与 Esc 行为；Redis 运行中点击“redis-cli”，确认控制台自动连接、任务管理器命令行中没有密码明文、关闭控制台不影响服务；分别修改 MySQL / Redis 常用配置，确认运行中的服务会重启并生效、仅改 Redis 密码可在线生效、输入非法值（如错误端口、非法字符集）会被拦截；导入实例缺少旧密码时修改 MySQL 密码应给出明确提示；修改过程中让新配置启动失败，确认旧配置被还原且服务恢复原来的运行状态。
- 第三十一轮（取消清缓存）：下载中 / 已暂停时分别点“取消”，确认 `MyEnvHome\cache\<组件>\` 下该地址对应的安装包、`.part`、`.part.json` 全部消失；暂停 / 失败进度行点“关闭”、下载页失败任务点“移除”后确认缓存仍在；运行中取消后确认任务不再显示、重新安装会从头下载。
- 第三十轮（Redis gh-proxy）：网络可用时安装 Redis 任一版本，确认下载实际走 `https://gh-proxy.org/...`、下载页 / 安装记录来源名为 `redis-windows · gh-proxy`，并确认下载器分段 / 断点续传对代理站工作正常；若代理站不可用，只需替换 `DownloadProxies.GhProxy.BaseUrl`。
- 第二十九轮（Redis）：用 `redis-windows` 源安装 8.10.3 / 7.4.11 / 6.2.24，确认 ZIP 解压后的 `redis-server.exe` 位置能被 `ArchiveInstaller` 识别、安装记录版本与 `redis-server --version` 一致；启动后 `logs/redis.log` 有内容且日志窗口可看；改端口后重启监听新端口；设置 / 查看 / 清除密码后 `redis-cli` 用新密码可连、重启后仍生效；配置编辑器保存后重启生效；卸载后安装目录（含 `data` / `logs` / `redis.conf`）被删除；同时安装多版本时启停互不影响。

- 第二十七轮：安装 MySQL 后确认 `my.ini` 含 `tmpdir="<安装目录>/tmp"`、`tmp` 目录存在，执行排序 / 临时表操作时在 `%TEMP%` 和 `C:\Windows\Temp` 中不再出现该实例的新文件；用旧版本安装目录启动，确认缺少 `tmpdir` 时自动补一行且自定义 `tmpdir` 不被覆盖；卸载后确认 `config/mysql-setup-drafts.json` 中该版本记录消失、加密 root 密码不再保留。
- 第二十六轮：在 MySQL 中文路径流程勾选同步迁移并开始下载后，切到下载页确认顶部提示写明组件和版本、说明 exe 要等任务完成；暂停任务确认提示追加“已暂停”；同时启动另一个安装后确认后续文案；安装失败 / 取消后确认提示仍在且说明退出后迁移；设置页发起的迁移不应在下载页出现该提示。
- 第二十五轮：用 `build.bat` 单文件产物在 MySQL 中文路径流程勾选同步迁移，确认“继续安装”后出现二次确认，选“只迁移数据”不移动 exe、选“同步迁移”后安装完成约 2 秒自动退出并重启；确认重启后 exe 已在新目录、数据可正常读取；让安装耗时超过 2 分钟（或暂停等待）确认辅助进程不会提前失败；安装失败 / 取消时确认不会自动退出，手动退出后 exe 仍会迁移。
- 第二十三轮：确认旧 `build\MyEnvHome\data-root.json` 启动后自动升级为 exe 同级 `data-root.json` 且旧目录被清理；设置页“迁移…”对话框路径、复选框和“立即重启”流程；勾选同步迁移 exe 后退出应用，确认 exe 被移动、应用自动重启且数据仍可读取；仅迁移数据（不勾选 exe）时确认不再出现第二个 `MyEnvHome`；“程序位置 → 迁移程序”独立流程；MySQL 中文路径对话框勾选同步迁移后安装可继续、退出后 exe 移动（第二十五轮已改为安装完成后自动重启）。注意开发版（多文件）会禁用自动迁移，需用 `build.bat` 的单文件 exe 验证。
- 第二十二轮：已自动验证启动无异常、按钮 32×32、悬停 / 按下 / 复位、无 ToolTip、选中态与返回概览；仍需人工确认视觉效果是否符合预期（logo 放大与背景加深的观感、MyEnv 字号是否与“概览”一致、悬停颜色深浅是否合适、设置页外观卡片只剩颜色模式与窗口材质）。
- 第二十一轮：设置齿轮按钮的悬停 / 选中是否只影响按钮；下载菜单是否位于语言分组之后；新图标在标题栏、任务栏、托盘和资源管理器中的观感；MySQL 自动分配端口安装完成后是否显示实际端口；配置编辑器按 Ctrl+Shift+Z 是否不再出现悬浮提示；“推荐 / 已安装”标签文字是否居中。
- 第二十轮：各页面错误 / 警告是否都以浮动提示出现并自动消失；选择非空目录报错是否不再跳到设置顶部；所选目录下是否正确创建 `MyEnvHome`；下载页暂停 / 继续、取消 / 移除、失败重下；root 密码“仅保存记录” / “同步修改数据库密码”；安装完成后当前页（含概览）是否自动刷新。
- 长期项：托盘 SecondWindow 菜单在 125% / 150% 缩放下的实际尺寸与点击；Mica / Acrylic 在普通本地桌面的观感；数据根目录跨盘切换与 Java 重新激活的完整 UI 流程。
- MySQL：8.4.13 / 5.7.44 的 UI 安装、配置编辑器“保存并重启”、修改 root 密码；本地导入已有 `data`、AnyHost、端口冲突分支；中文路径三种选择、自定义安装目录、按版本设置恢复。
- 下载器：应用内安装 Java 的实际速度、暂停后关闭应用再继续、完成后无 `.part` 残留（隔离测试已通过逻辑验证）。
- 配置编辑器重复项：`nginx -t` / `-s reload` 真实链路、拖选手感、批量保存 / 放弃。
