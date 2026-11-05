> 该文件是项目的“长期记忆”，每次完成一轮需求后都要更新。

# JOB

## 项目理解

MyEnv 是一个面向 Windows 的本地开发环境管理工具，使用 WinUI 3 + Windows App SDK 2.5.1 开发，目标用户是需要在 Windows 上搭建本地开发环境的开发者。产品形态是免安装、自包含的单文件 exe，不依赖目标机器预装 .NET 或 Windows App SDK 运行时。

本轮范围：完成基础框架、全部界面、托盘、设置，并落地 Nginx、MySQL 与 Java 三条完整功能线；Redis、Python、Rust 仅保留菜单入口。

## 技术架构

- 目标框架：`net10.0-windows10.0.19041.0`，最低 Windows 10 1809，x64。
- UI：WinUI 3，无边框窗口 + 自定义标题栏 + NavigationView 动态二级菜单。
- MVVM：CommunityToolkit.Mvvm 8.4.2。
- 托盘：H.NotifyIcon.WinUI 2.5.0-beta.3，`ContextMenuMode.SecondWindow` 承载 WinUI MenuFlyout；2.4.1 在高 DPI 下会用错误缩放比例测量第二窗口，导致菜单过窄、显示不全并出现滚动条，必须保留 2.5.0-beta.3 及以上版本。图标从 exe 内嵌资源读取。
- 主题：`Application.RequestedTheme` + MicaBackdrop / DesktopAcrylicBackdrop。
- 发布：`PublishSingleFile` + `SelfContained` + 资源自解压 + 压缩，输出单文件 `build\MyEnv.exe`。
- 仓库：Git 根目录为工作区 `my-env-workspace`；源码位于 `MyEnv/`，素材位于 `素材/`，`build.bat`/`clean.bat`、`README.md`、`AGENTS.md`、`JOB.md` 位于根目录；构建产物输出到根目录 `build/`（不提交）；`.gitignore` 排除 `MyEnv/bin`、`MyEnv/obj`、`build/`、`.tmp/`、`.trash/` 与 `AGENTS.local.md`。
- 数据：只配置一个“数据根目录”，默认是 exe 同级的 `MyEnvHome`；`config`、`cache`、`logs`、`services`、`languages` 固定由它派生，不再单独配置。自定义根目录记录在默认 `MyEnvHome\data-root.json` 中，避免“配置里记录配置位置”的循环依赖；切换根目录时整体迁移整棵数据目录树。JSON 仍分文件存储。
- 模块化：服务与语言分别通过 `IServiceModule` / `ILanguageModule` 注册表分发，`ServiceManager` / `LanguageManager` 只负责通用编排；组件特有的安装、启停、卸载、版本检测差异放在各自模块与策略中。MySQL 的版本差异（配置、认证插件、校验能力）由 `IMySqlVersionPolicy` 按主版本选择。
- 提示：所有成功、警告、错误统一使用主窗口顶层的浮动 `InfoBar`（`Controls/ToastHost`），自动消失且不影响页面滚动位置；`ContentDialog` 只用于必须确认或填写的操作（卸载、重命名、root 密码、本地导入、MySQL 安装设置）。
- 语言环境切换：默认只修改当前用户注册表 `HKCU\Environment` 中的 `JAVA_HOME` / `PATH`。Windows 的进程 PATH 始终是“系统在前、用户在后”，所以当系统 PATH 通过 `%JAVA_HOME%` 抢占时，会请求管理员权限把系统 `JAVA_HOME` 同步到所选版本；用户取消 UAC 则整次切换失败，不会只改一半。

## 核心模块

| 模块 | 职责 |
| --- | --- |
| `Core/AppRepository` | 数据根目录解析与切换、五类子目录派生、设置与安装记录读写 |
| `Services/DataRootManager` | 设置页 / 安装页共用的数据根目录切换编排：活动安装任务与运行中服务检查、整树迁移、Java 重新激活 |
| `Core/DataRootMigrator` | 切换数据根目录时整体迁移整棵目录树（同盘移动重试、跨盘复制删除、进度与失败回滚） |
| `Core/LegacyLayoutMigrator` | 旧版 `config/services/languages` 布局到 `MyEnvHome` 的首次启动迁移 |
| `Core/AppPaths`、`AppConstants` | 新旧路径、目录名与全局常量 |
| `Controls/ToastHost` | 顶部浮动提示，自动淡出并限制同时显示数量 |
| `Controls/HintIcon` | 小问号提示图标（`Assets/help-64.png` 缩放到 14×14 显示），悬停显示说明，替代页面长提示 |
| `Core/SingleInstanceService` | 命名互斥量禁止多开；就绪事件 + 广播注册消息唤醒已运行实例 |
| `Services/WindowMessageRouter` | 主窗口唯一的 WndProc 钩子，分发给全局快捷键与单实例消息 |
| `Services/ConfigHighlighting` | 按组件区分的配置语法高亮规则、调色板与策略注册表 |
| `Services/ConfigEditing` | 配置发现（Nginx include 递归、通配符、绝对/相对路径）与格式化策略注册表 |
| `Services/VersionDetection` | 安装前后的版本检测策略：Nginx `-v`、Java `-version`，MySQL 读取 `mysqld.exe` 的 PE 版本资源而不启动进程；带超时与策略注册表 |
| `Core/VersionText` | 版本号规范化与比较（`8.4.13`、`8.4.13.0`、构建号等视为同一版本） |
| `Core/ProtectedSecretStore` | DPAPI 加密小段敏感文本；支持文件与 Base64（写入 JSON）两种形式，失败绝不退回明文 |
| `Core/FileSystemHelper` | 安全删除、路径判断、打开资源管理器、旧目录联接清理 |
| `Services/DownloadService` | HTTP 下载：分段并发（最多 8 连接）、暂停/续传（Range/206/416）、`.part` + `.part.json` 进度、停滞重连与退避重试、单连接回退 |
| `Services/DownloadCache` | 按源 URL 的 SHA256 前 10 位区分缓存文件 |
| `Services/InstallJobManager`、`Models/InstallJob` | 后台安装任务调度：任务独立于页面生命周期，按“组件 + 版本”保存进度，支持同组件多版本并发、逐任务暂停/继续/取消与完成提示 |
| `Services/ServiceManager` | 服务安装/卸载的通用编排（版本核对、端口分配带并发预约、模块分发） |
| `Services/NginxService` | Nginx 启动、停止、端口检测、配置校验/保存、日志、中文安装目录启动、进程重命名 |
| `Modules/IServiceModule`、`ServiceModuleRegistry` | 服务模块抽象与注册表：Nginx、MySQL 各自封装安装、启停、配置、卸载 |
| `Modules/ILanguageModule`、`LanguageModuleRegistry` | 语言模块抽象与注册表：Java 安装、卸载、环境激活 |
| `Modules/MySql/IMySqlVersionPolicy` | MySQL 版本策略：5.7 / 8.x / 9.x 的配置、认证插件与校验命令差异 |
| `Services/MySqlService` | MySQL 安装初始化、普通进程启停、端口/配置、root 密码与连接范围、DPAPI 凭据、日志 |
| `Services/MySqlSetupDraftStore`、`Models/MySqlSetupDraft` | MySQL 初始化设置按版本持久化（端口、连接范围、DPAPI 密码、保存时间） |
| `Core/ComponentIcon` | 组件图标统一入口：优先使用 Assets 下的官网 favicon，文件缺失时回退到字体图标 |
| `Services/ConfigEditing/IConfigService` | 配置编辑窗口的服务抽象：Nginx 多文件重载、MySQL 单文件重启 |
| `Services/PortService` | 端口可用性检查（Bind + 系统监听表双重判断） |
| `Core/SystemEnvironment` | HKCU / HKLM 环境变量读写、`WM_SETTINGCHANGE` 广播、提权子进程命令（设置 / 清除系统 `JAVA_HOME`） |
| `Services/LanguageManager` | 语言安装/卸载的通用编排（版本核对、模块分发） |
| `Services/JavaEnvironmentService` | Java 环境检测、用户级 JAVA_HOME/PATH 切换与清理、系统 PATH 抢占分析与系统 `JAVA_HOME` 同步 / 恢复 |
| `Services/HotkeyService` | RegisterHotKey 全局快捷键 |
| `Services/ThemeService` | 主题与窗口材质应用 |
| `Pages/*` | 概览、下载、服务、语言环境、安装、设置 |
| `Pages/IRefreshablePage` | 后台数据变化（安装完成等）后自动刷新当前页面的接口，由主窗口统一分发 |
| `ViewModels/DownloadTaskItem` | 下载任务行视图模型：状态文案、进度、详情与按钮可用性 |
| `Pages/DownloadPage` | 下载中心：集中查看运行中 / 已暂停 / 失败任务，支持暂停继续、取消移除、重新下载 |
| `Dialogs/*` | 独立配置编辑窗口（多文件、格式化、保存并重载）、本地导入确认、日志查看器、MySQL 默认密码确认 |
| `ViewModels/*` | 版本列表项、安装进度、配置文件列表项、菜单设置项 |
| `MainWindow` | 导航、标题栏、托盘、快捷键、关闭行为、主题协调 |

## 最新变更（2026-11-04 第二十轮：全局浮动提示、MyEnvHome 选择、下载中心、root 密码与自动刷新）

- 提示统一：设置、安装、语言、概览、服务页的常驻 `InfoBar` 全部删除，成功 / 警告 / 错误一律走主窗口顶部浮动 `ToastHost`（成功 3.2 秒、警告 5 秒、错误 6.5 秒自动消失，最多同时 3 条）；`ContentDialog` 只保留必须确认或填写的操作（卸载、重命名、root 密码、本地导入、MySQL 安装设置、生成密码）。
- 数据根目录选择（需求 1/3/4）：用户选中的目录只是“存放位置”，程序固定在其下创建并使用 `MyEnvHome`（若选中的目录本身就叫 `MyEnvHome` 则直接使用，避免 `MyEnvHome\MyEnvHome`）。所有下载、安装、配置、日志都在这个 `MyEnvHome` 内；父目录里有其他文件不影响。只有目标 `MyEnvHome` 已存在且非空（忽略 `data-root.json` 指针）时才拒绝切换，并通过顶部浮动提示报错。设置页删除了 InfoBar 和滚动定位，报错不再把页面拉到顶部。默认位置提示改为与具体机器无关的“exe 所在目录下的 MyEnvHome”。
- 下载中心（需求 5，按用户选择新增一级菜单）：导航在“概览”之后新增“下载”，菜单徽标显示运行中 + 已暂停的任务数量；新增 `Pages/DownloadPage` 集中展示所有任务，支持暂停 / 继续、取消 / 移除、失败后重新下载；概览页新增“正在下载”区块（最多 3 条，超出引导到下载页）。`InstallJobManager` 新增 `GetAllJobs()`，`AppConstants.OverviewDownloadItemLimit = 3`。
- MySQL 详情精简（需求 7）：MySQL 详情不再显示可执行文件、程序文件版本、初始化服务器版本、root 连接范围、本机连接命令，相关控件已删除；“修改进程名”仅 Nginx 显示，可执行文件与程序文件版本也仅 Nginx 显示。
- root 密码（需求 6）：原“查看 root 密码 / 修改 root 密码”合并为一个“root 密码”按钮。对话框只读展示已保存密码并支持一键复制；可“仅保存记录”（只更新 DPAPI 凭据和安装记录，不连接数据库，适用于用户已在其他工具改过密码）或“同步修改数据库密码”（真正修改数据库；服务未启动时自动启动，完成后恢复停止状态）。`MySqlService.StoreRootPassword` 负责仅保存记录；对话框不再提供连接范围，沿用已记录的值（Unknown 按 LocalOnly 处理）。
- 安装完成自动刷新（需求 8）：新增 `Pages/IRefreshablePage`，主窗口订阅 `InstalledServicesChanged` / `InstalledLanguagesChanged` 与安装任务状态事件，在 UI 线程只调用当前页面的 `RefreshFromExternalChangeAsync()`；概览、服务页、语言页已实现，安装完成后无需手动切页。
- 踩坑：本 SDK 版本的 `InfoBadge` 没有 `Severity` / `InfoBadgeSeverity`，只能设置 `Value`；`DownloadTaskItem.Job` 若为 public，XAML 类型信息生成器会为带 required 成员的 `InstallJob` 生成对象初始化代码并报 CS9035，必须标为 `internal`。
- 验证：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64 --nologo` 0 错误（仅既有 MSB3774 警告）；悬浮提示、下载中心交互、root 密码两种保存方式、安装后自动刷新仍需人工确认。

## 最新变更（2026-10-28 第十九轮：MySQL 路径拼接修复、设置可见性与 root 密码查看、组件图标接入）

- MySQL 迁移到 ASCII 目录后仍报 `Fatal error in defaults handling. Program aborted!` 的根因：`EnsureRuntimeRoot` 返回的是 `NormalizeDirectory` 处理过的路径（**没有结尾分隔符**），`BuildRuntimeArguments` 直接拼 `my.ini` / `data`，实际得到 `.../services/mysql/9.7.4my.ini`、`.../9.7.4data` 这种不存在的路径；`--log-error` 同样受影响。新增 `ToMySqlDirectory`（统一正斜杠并保证结尾 `/`），`--defaults-file`、`--basedir`、`--datadir`、`--log-error` 全部改走它。中文路径本身仍由前置检查拦截，与本错误无关。
- MySQL 设置“再次打开看不到内容”：
  - 版本行“设置”按钮打开对话框时，端口原样显示草稿里保存的值，不再因为端口暂时被占用就静默替换成“建议端口”；被占用时只在对话框内用警示色说明，真正安装时再确认。
  - 对话框顶部新增“已载入设置：端口 · 连接范围 · 密码状态（保存时间）”，版本行摘要改为“已保存：…”，一眼可确认设置还在。
  - `MySqlSetupDraftSnapshot` 增加 `UpdatedAt`，用于显示保存时间。
- 服务页新增“查看 root 密码”（仅 MySQL）：从安装目录的 DPAPI 凭据读取并以只读文本框展示，支持一键复制；未保存时说明常见原因并引导使用“修改 root 密码”。安装设置对话框的密码提示同步改为“安装后可在服务页查看”。
- 组件图标接入：`ComponentDefinition.IconSource` 指定 Assets 下的官网 favicon；`Core/ComponentIcon` 负责存在性检查与图片 / 字形回退。二级菜单使用 `ImageIcon`，设置页菜单、概览运行服务卡、服务页与语言页标题都会优先显示组件图标；下载源图标也使用同一套 favicon。已通过本机代理下载 Nginx / MySQL / Redis / Python 的官方 ICO 与 Rust 官方触控图标 PNG（Rust 官网 `/favicon.ico` 已 404，改用 `/static/images/apple-touch-icon.png`），原始素材同步保存到 `素材/`。Java 沿用已有 OpenJDK 图标；文件缺失时自动回退到字体图标，不影响使用。
- 验证：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 与 `build.bat` 单文件发布均 0 错误，`build\MyEnv.exe` 约 97.5 MB，图标已打进 Assets。MySQL 迁移后安装成功与否、设置对话框恢复效果、查看密码流程仍需人工确认。

## 最新变更（2026-10-28 第十八轮：安装页单卡片重构、MySQL 版本行内设置与 my.ini 编码修复）

- 安装页改为单卡片紧凑布局：卡片第一行是“下载安装 / 本地导入”单选，右侧同行放下载源下拉框（`SourceComboBox`，条目 = 图标 + 名称 + 来源站点）；下面依次是来源说明与官网链接、本地导入面板、`可用版本` 列表。删除了原来的 `SourceList` 双列来源卡片和 `MySqlVersionHint` 长提示，来源与版本的因果关系一眼可见。
- MySQL 初始化设置从“每次点击安装必弹窗”改为“版本行内预配置”：
  - 每个 MySQL 版本行显示该版本自己的设置摘要（端口 / 连接范围 / 密码状态），右侧新增“设置”按钮，打开 `MySqlInstallSettingsDialog` 的“保存设置”模式，只保存草稿、不开始安装。
  - 点击“安装”时先读该版本草稿：已保存且端口可用 → 直接使用，不再弹窗；从未保存过、或保存的端口已被其他程序 / 版本占用时才弹出设置对话框，并在对话框中用警示色说明端口被占用、已预选新端口。
  - `InstallVersionItem.CanEditMySqlSettings` 保证已安装、安装中、暂停中的版本不能改设置，避免与任务创建时捕获的选项不一致。
  - 密码留空仍会生成 16 位随机密码并弹窗确认复制；生成的密码写回该版本草稿。
- 端口预选修正：`ServiceManager` 新增 `GetReservedPorts()`，`SuggestMySqlPortAsync` 把“已预留但未写入安装记录”的端口一并排除，两个版本同时安装不会拿到同一个端口。
- MySQL 安装报 `Fatal error in defaults handling. Program aborted!` 的根因是 `my.ini` 带 UTF-8 BOM（MySQL 报 `Found option without preceding group in config file ... at line 1`）。新增 `MySqlService.ReadConfigContentAsync`：识别 UTF-8 BOM / UTF-16 LE / UTF-16 BE，去掉 BOM 后按 UTF-8 无 BOM 重写；启动、改端口、保存配置、补齐端口四条读取路径全部走它，用户手动改坏的文件在下次启动时会被自动修正。
- 8.x / 9.x 在 `--initialize-insecure` 之前先执行 `--validate-config`，配置不合法直接取消安装并清理本次生成的目录，不再留下半初始化的 `data`；配置校验失败与初始化失败的错误文案都补充了“另存为 UTF-8 无 BOM”的排查提示。
- 设置对话框保持 WinUI `ContentDialog` 居中弹窗：ContentDialog 由窗口内 Popup 承载，没有独立 HWND，本身不支持拖动；需要可拖动应改用独立 `Window`（与配置编辑器一致），本轮按用户确认保持居中弹窗。
- 验证：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 0 错误（仅既有 MSB3774 / MVVMTK0045 警告）。单卡片布局、行内设置保存 / 跳过弹窗 / 端口冲突弹窗、BOM 文件自动修复仍需在正常桌面人工确认。

## 最新变更（2026-10-26 第十七轮：移除虚拟盘符、路径选择与每版本安装设置）

- 彻底移除 Y/Z 虚拟盘符方案：删除 `Services/MySqlRuntimeDrive`、`Services/MySqlLegacyDrive` 与 `InstalledService.MySqlRuntimeDrive` 字段，不再用 `DefineDosDevice` / `subst` 创建映射、启动 MySQL 或清理旧映射。启动、初始化、`--validate-config`、`mysql.exe` / `mysqladmin.exe` 全部直接使用真实安装目录，用户在任务管理器与错误日志中看到的路径与安装目录一致；进程识别也只匹配真实安装路径，不再兼容旧映射路径。
- 删除 `IServiceModule.CleanupRuntime` 通用钩子，卸载流程不再执行任何 MySQL 盘符清理；Nginx 旧目录联接清理并入其 `StopForUninstallAsync`，不影响其他组件。
- 非 ASCII 路径改为“提示 + 选择”：`IMySqlVersionPolicy.RequiresAsciiPath` 标记 8.4 / 9.7 需要 ASCII 路径（5.7 不限制）。默认安装目录包含中文时，`Dialogs/MySqlAsciiPathDialog` 提供三种选择：更换安装目录（父目录 + 版本号）、迁移整个 MyEnvHome、仍然使用当前目录安装。第三种不阻断安装，初始化阶段会给出明确错误，不再自作主张映射盘符。
- 自定义安装目录：`ComponentInstallOptions.InstallDirectory` 传给 `ServiceManager`，安装记录用 `IsCustomInstallPath` 标记；自定义目录必须位于数据根目录之外，且不能与数据根目录互相包含；卸载只允许删除 MyEnv 创建的自定义目录，盘符根目录或数据根目录本身仍拒绝删除。
- 数据根目录迁移复用：新增 `Services/DataRootManager`，设置页与安装页共用“活动安装任务检查 + 运行中服务检查 + 整树迁移 + Java 重新激活”流程。安装页选择“迁移整个 MyEnvHome”后会先完成迁移，再按新位置的默认目录继续安装；迁移失败则取消本次安装。
- MySQL 初始化设置改为“每次安装弹窗、每版本独立”：移除安装页共享设置卡，新增 `Dialogs/MySqlInstallSettingsDialog`。点击某个版本的安装按钮时读取该版本草稿并弹出对话框；端口、密码、连接范围按版本保存，任务启动时选项被捕获，之后修改其他版本不会影响正在进行的安装。已有 data 的本地导入只确认端口，并原样保留该版本草稿中的密码与连接范围。
- 端口预填：草稿端口可用则沿用；被其他已安装服务、运行 / 暂停任务或系统占用时，安装前自动换成从 3306 开始的空闲端口。暂停中的版本不再允许点击“安装”，避免重新弹窗后实际继续旧任务、造成设置不一致。
- 本地“直接使用原目录”导入非 ASCII 路径时只警告、不阻断；该模式不能更换路径，导入后需要手动移动到英文目录才能启动。
- 验证：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 0 错误（仅既有 MSB3774 / MVVMTK0045 警告）。路径对话框、MyEnvHome 迁移、自定义目录安装 / 卸载、按版本设置恢复仍需在正常桌面做 UI 流程人工确认。

## 最新变更（2026-10-26 第十六轮：MySQL 按版本设置、版本校验与模块化）

- MySQL 初始化设置按版本保存：新增 `Models/MySqlSetupDraft` 与 `Services/MySqlSetupDraftStore`，草稿写入 `config/mysql-setup-drafts.json`，每个版本一条记录（端口、连接范围、DPAPI 加密后的 root 密码），并记录 `LastVersion`。进入安装页时恢复上次选择的版本与设置；切换版本时先按旧版本键保存，再加载目标版本；控件变更、离开页面、页面卸载、开始安装前都会保存。密码用 DPAPI 加密后以 Base64 写入 JSON，加密失败只清空该字段，绝不退回明文。
- 初始化设置全部可选：端口留空时由端口分配器从 3306 起自动寻找空闲端口，填写后若冲突则取消安装并显示占用进程；root 密码留空时用加密安全随机数生成 16 位强密码，通过 `Dialogs/GeneratedPasswordDialog` 弹窗显示并先复制到剪贴板，用户确认后才开始安装（取消则整次安装不启动）。确认密码与密码不一致、只填确认框等情况会阻止安装。连接范围默认“仅本机”。
- 版本正确性校验与展示：
  - 下载 / 解压 / 本地导入完成后，统一调用 `LocalVersionDetectorRegistry` 核对程序文件版本，与请求版本不一致时取消安装并清理本次生成的目录。
  - MySQL 初始化设置 root 密码后，用新密码复登并执行 `SELECT VERSION()`，与安装记录比较；不一致立即失败并清理本次初始化的 `data`，安装记录写入 `MySqlActualVersion`。
  - 服务页新增“程序文件版本”（读取 exe 版本资源）与“初始化服务器版本”（`MySqlActualVersion`）两行，二者与记录不一致时用红色提示。
- 版本混淆问题结论：本机两个 MySQL 二进制文件版本分别为 8.4.13.0 / 9.7.4.0，安装记录端口为 3309 / 3308，`auto.cnf` 的 UUID 不同，错误日志也分别显示 8.4.13 与 9.7.4，未发现下载或初始化错版本。进一步用 TCP 连接读取 MySQL 握手包验证：3308 返回 9.7.4，3309 返回 8.4.13。随后观察到 Navicat 进程同时建立了两个到 127.0.0.1:3308 的连接、没有连接 3309，因此两次查询都显示 9.7.4。问题在客户端的连接端口配置，不在安装或初始化；服务页已显示带完整路径的连接命令（含 `-P <端口>`），并提示不指定端口可能连到本机另一个 MySQL 实例。
- 服务页对比：`DetailFileVersionValue`、`MySqlServerVersionPanel`、`MySqlConnectionPanel`；文件版本异步读取，重命名程序后会重新读取；MySQL 连接命令使用安装目录内 `bin\mysql.exe` 的完整路径。
- 模块化重构：
  - 服务：`Modules/IServiceModule` + `ServiceModuleRegistry`，`NginxServiceModule` / `MySqlServiceModule` 封装各组件的安装、启停、配置、卸载；`ServiceManager` 只保留通用编排、端口预约与版本核对。
  - 语言：`Modules/ILanguageModule` + `LanguageModuleRegistry`，`JavaLanguageModule` 封装 Java 安装与卸载，`LanguageManager` 只做通用流程。
  - MySQL 版本策略：`Modules/MySql/IMySqlVersionPolicy` + `MySqlVersionPolicyRegistry`，按主版本选择认证插件、默认字符集、配置文件内容与 `--validate-config` 能力（5.7 / 8.x / 9.x），`MySqlService` 不再散落版本判断。
- 本地导入检测：MySQL 不再执行 `mysqld --version`，改为读取 `mysqld.exe` 的 PE 版本资源（`FileVersionInfo`）。原因是中文安装路径下 MySQL 会在非 ASCII 的 argv[0] 处截断命令行，`--version` 可能丢失并退化成“按默认配置启动服务器”。Nginx / Java 仍执行各自的版本命令。
- 验证：Debug x64 `dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 0 错误（仅既有 MSB3774 / MVVMTK0045 警告）；已确认 8.4.13 / 9.7.4 的 exe 版本资源存在。安装页草稿恢复、默认密码弹窗、服务页版本显示与连接命令仍需在正常桌面人工确认。

## 最新变更（2026-10-25 第十五轮：默认菜单、MySQL 端口识别与快速失败）

- 首次默认菜单：`AppSettings.EnabledServiceIds` / `EnabledLanguageIds` 改为从 `ComponentCatalog` 中所有 `IsAvailable` 的组件生成。新用户第一次打开应用时，服务菜单包含 Nginx 与 MySQL、语言菜单包含 Java，设置页对应项也全部默认勾选；Redis / Python / Rust 仍标记为不可用，不进入默认菜单。已有 `settings.json` 不做迁移，保留用户自己的勾选与排序。
- MySQL 启动假失败根因：端口替换与读取使用带 `$` 锚点的正则，而 `my.ini` 是 CRLF，`port=3306\r` / `[mysqld]\r` 匹配不到 `$`。`ReplacePortInConfig` 因此误以为文件里没有端口，在文件头又插入一个 `[mysqld]` + `port=3308`，原 `[mysqld] port=3306` 仍然保留。MySQL 对重复选项取“后者生效”，实际监听 3306；界面按 3308 等待，60 秒后报“未检测到端口 3308”。修复：端口替换与读取改为逐行解析（兼容 CRLF、去掉 `#` / `;` 注释），`TryGetServerPort` 按 MySQL 语义取最后一次出现的 `port`（优先 `[mysqld]` 段），`ReplacePortInConfig` 替换所有 `port=` 行、仅在缺失时补写，不再制造重复段。
- 快速失败：启动等待期间每 250ms 增量读取错误日志，只读“启动进程之后新增”的部分。出现 `ready for connections` 立即成功，并从日志读取实际端口；实际端口与配置不一致、端口为 0（`skip-networking` / `port=0`）、出现 `Aborting` / `Fatal error` / `unknown variable` 等致命行、或进程提前退出时立即失败；连续 20 秒日志无新增且端口未监听也提前失败。60 秒只作为最终上限。
- 界面状态修复：`ServicePage` 的定时轮询在 `_isBusy` 时暂停。此前 mysqld 进程一出现就被判定为“运行中”，随后又弹出启动失败；现在启动 / 停止结束后再补一次刷新。
- 数据修复：用户 `build/MyEnvHome/services/mysql/9.7.4/my.ini` 中的重复 `[mysqld]` 和 `[client] port=3306` 已修正为 3308；原文件备份在 `.trash/build/MyEnvHome/services/mysql/9.7.4/my.ini.20261025-214541`。安装记录端口保持 3308。
- 验证（Release 单文件，UIA）：端口 3308 / 3309 均能按配置启动；3308 启动 1.84s、3309 启动 1.53s；注入 `skip-networking` 时约 1.8s 返回失败提示（旧逻辑需等满 60s）；恢复配置后最终 3308 启动 3.92s、停止 3.08s，监听 `::3308`，停止后无 mysqld 进程、无残留虚拟盘映射；Debug x64 编译 0 错误。端口为 0 的分支在中间构建中实测过，最终构建只复测了 3308 成功启动 / 停止。

## 最新变更（2026-10-25 第十四轮：MySQL 9.7.4 与安装目录修复）

- 版本调整：MySQL 9.7.2 升级为 **9.7.4（LTS）**，与 8.4.13 一样标记为 LTS；下载地址改用 GA 直链 `https://cdn.mysql.com//Downloads/MySQL-9.7/mysql-9.7.4-winx64.zip`（实测 HTTP 200，344,052,123 字节）。
- 安装失败（数据被写到盘符根目录）根因（历史记录，第十七轮已移除盘符方案）：启动 / 初始化 / 配置校验虽然把 `--basedir`、`--datadir` 换成了虚拟盘路径，但 `ProcessStartInfo.FileName` 仍是中文安装目录下的 `mysqld.exe`。MySQL 在 Windows 上解析命令行时在非 ASCII 的 argv[0] 处截断，后面的参数全部丢失，退回默认 basedir，把 `data` 初始化到了 `E:\data`。当时的修复是可执行文件本身也通过虚拟盘启动；现在直接使用真实安装目录，并在安装前阻止用户落入不支持的路径。
- 目录约束（长期规则）：MyEnv 安装的软件及其产出必须全部位于数据根目录（默认 `MyEnvHome`）内。MySQL 的 `data`、`my.ini`、错误日志、DPAPI 凭据固定在 `services/mysql/<版本>/` 下；不得在盘符根目录、系统目录或用户目录创建任何 MySQL 文件。
- 日志修复：正常启动不再传 `--console`（Windows 上它会抑制错误日志文件），改为 `--log-error=<运行根>/data/<计算机名>.err`；`GetLogFiles` 与启动参数共用同一命名规则。日志窗口标题原来写死为 `Nginx`，现改为当前组件的显示名。
- 验证：Debug x64 编译 0 错误；应用内（中文数据根目录）完成 9.7.4 安装、启动、停止、卸载全流程。`data` 位于安装目录内，进程为 `Z:\bin\mysqld.exe --basedir=Z:/ --datadir=Z:/data --log-error=Z:/data/<计算机名>.err`，`SELECT VERSION()` 返回 9.7.4，仅存在 `root@localhost`；错误日志落在 `data` 内且能在日志窗口显示；停止后进程与 `Z:` 映射均消失，卸载后目录 / 记录移除、系统服务无新增、`E:\data` 始终未出现。Release 单文件已重新发布。

## 最新变更（2026-10-25 第十三轮：MySQL 适配）

- 支持版本与来源：8.4.13（GA，`https://cdn.mysql.com//Downloads/MySQL-8.4/mysql-8.4.13-winx64.zip`）、9.7.4（LTS，GA 直链）、5.7.44（官方 archives）。用户提供的 `archives/mysql-8.4/mysql-8.4.13-winx64.zip` 实测 404，因此 8.4 使用 GA 地址。未找到可信的第三方 Windows 二进制源，仍只保留官方 CDN，等待用户决定是否补充。
- 运行模型：MySQL 作为普通用户进程，**不执行 `mysqld --install`、不注册 Windows 服务、不使用 `net start`**；启动 = `mysqld --defaults-file=... --basedir=... --datadir=... --console`，停止优先 `mysqladmin shutdown`（密码走 `MYSQL_PWD`），超时后强制结束进程树。“不依赖 Windows”指不依赖服务管理器（SCM），不是不用 Windows。
- 零残留：`data`、`my.ini`、错误日志、DPAPI 凭据全部位于安装目录；卸载先停服务再删除安装目录，不写注册表 / 环境变量 / 服务。直接使用原目录的本地导入只删记录，绝不删用户文件。
- 版本差异：
  - 5.7：`mysql_native_password` + `utf8mb4_unicode_ci`，无 `--validate-config`。
  - 8.4 / 9.7：默认 `caching_sha2_password` + `utf8mb4_0900_ai_ci`，启用 `--validate-config`；生成的 `my.ini` 写入 `mysqlx=0`，避免多实例同时占用 33060。
  - 生成的 `my.ini` 为纯 ASCII、UTF-8 无 BOM；避免 5.7 按 ANSI 读取和 8.x 对 BOM 的兼容问题。
- 安装流程：分配空闲端口 → 下载/导入/解压 → 生成或更新 `my.ini` → `mysqld --initialize-insecure` → 临时启动 → 用 `mysql.exe` 经 stdin 执行 root SQL（`ALTER USER`；AnyHost 额外创建并授权 `root@'%'`，LocalOnly 删除 `root@'%'`）→ 用新密码复登验证 → DPAPI 保存密码 → 停止临时实例 → 写入安装记录。
- 界面：
  - 安装页新增 MySQL 设置卡：root 密码 + 确认、连接范围（仅本机 / 任意主机），下载安装必填；本地导入有 `data` 时沿用原密码、可跳过。MySQL 允许本地目录没有 `my.ini`（`ConfigIsGenerated`）。
  - 服务页隐藏“修改进程名”，显示 root 连接范围与凭据状态，新增“修改 root 密码”（当前密码 / 新密码 / 范围；版本差异由 `MySqlService` 处理）。密码修改在服务停止时临时启动、完成后恢复停止。
  - 配置编辑器改为依赖 `IConfigService`：MySQL 单文件、无“未加载”概念、按钮为“保存并重启”（保存后校验，运行中则停止再启动）；Nginx 保持多文件与“保存并重载”。
- 非 ASCII 路径（历史方案，已于第十七轮移除）：8.4 / 9.7 无法在中文安装目录下启动。当时 `MySqlRuntimeDrive` 用 `DefineDosDevice`（失败退回 `subst`）临时映射盘符。现在的做法是安装前提示用户更换目录或迁移 MyEnvHome，不再创建映射。
- 验证（`.tmp/mysql-test` 手工执行与代码一致的命令）：
  - 8.4.13：`--validate-config` 通过（服务运行中也通过）；`--initialize-insecure` 成功；经虚拟盘启动；AnyHost / LocalOnly SQL 均成功；新密码复登成功；`mysqladmin shutdown` 正常退出；系统服务列表无 MySQL。
  - 9.7.4：生成配置校验、初始化、虚拟盘启动、root 密码/`root@'%'`、复登与关闭全部成功。
  - 5.7.44：初始化、虚拟盘启动、`IDENTIFIED WITH mysql_native_password`、`root@'%'`、复登与关闭全部成功。
  - `QueryDosDevice` 返回 `\??\E:\...`，去掉前缀后与安装路径一致，确认映射复用 / 释放判断有效。
- 构建：`dotnet build MyEnv.csproj` 通过，0 错误（仅既有 MSB3774 / MVVMTK0045 警告）。

## 最新变更（2026-10-25 第十二轮：Java 切换生效、配置编辑撤销与卡顿）

- Nginx 修改进程名按钮：`RenameExecutableButton` 不再因为服务运行而置灰，只在 `_isBusy` 时禁用；运行中点击会弹出“请先停止服务”，避免用户面对灰按钮却不知道原因。
- Java 切换后 `cmd` 版本不变（根因 + 修复）：
  - 根因：Windows 进程 PATH 由“系统 PATH + 用户 PATH”组成，系统部分永远在前。本机系统 PATH 含 `%JAVA_HOME%\bin`，且系统 `JAVA_HOME` 是 21.0.2，所以只改 HKCU 的 `JAVA_HOME` / PATH 无法覆盖 21.0.2。
  - 新增 `Core/SystemEnvironment`：集中 HKCU / HKLM 环境变量读写、广播与提权命令。主进程通过 `--set-system-java-home "<path>"` / `--clear-system-java-home` 启动自身的管理员实例；`App.OnLaunched` 在单实例检查之前识别命令并直接退出，不创建窗口。
  - `JavaEnvironmentService.ActivateAsync` 先做 `AnalyzeSystemPathShadow`：`None` 直接写用户变量；`SyncRequired`（系统 PATH 用 `%JAVA_HOME%` 指向别的版本）先提权同步系统 `JAVA_HOME`，成功后再写用户变量；`Blocked`（系统 PATH 写死了其他 Java 路径）仍写用户变量但返回警告，提示用户手动移除。
  - 全有或全无：UAC 取消 / 同步失败时直接返回失败，不修改任何用户变量，避免界面显示“已切换”而 `cmd` 仍旧。
  - 同步前把系统 `JAVA_HOME` 原值备份到 `RuntimeState`（`HasMachineJavaHomeBackup` / `MachineJavaHomeBackup` / `MachineJavaHomeManagedPath`）；卸载该版本时自动恢复原值（原值不存在则清除）。
  - 修复卸载顺序的边界：如果先卸载了“备份原值”指向的版本，备份会失效；`DropStaleSystemJavaHomeBackup` 会在卸载时清掉指向该版本的备份与同步目标记录，避免之后卸载当前版本时把系统 `JAVA_HOME` 恢复到已删除的目录。
  - `DetectEnvironmentAsync` 改为按作用域展开 `%JAVA_HOME%`，并按“系统 PATH 在前、用户 PATH 在后”查找第一个 `java.exe`，界面展示与实际 `cmd` 一致。
- 下载源图标：从 GitHub / Microsoft Learn / jdk.java.net 下载到 `素材/`，再复制到 `MyEnv/Assets/`（`github.svg`、`microsoft.ico`、`openjdk.ico`），随程序打包，运行时不再访问网络；无图标的来源继续使用字体图标。安装页图标区域改为 `Grid` 承载图片与字体图标（`Border` 只能有一个子元素）。
- 修复打开 Nginx 安装页 / 点击安装导致应用退出：`Image.Source` 直接绑定字符串 `IconSource`，Nginx 官方源没有图片（空字符串）时 `x:Bind` 抛 `ArgumentException: The value cannot be converted to type ImageSource`。新增 `AssetPathToImageSourceConverter`：空值返回 null，`.svg` 用 `SvgImageSource`，其余用 `BitmapImage`；`App.xaml` 注册 `AssetPathToImage`，安装页改为带转换器的绑定。
- Java 下载源改名：`jdk.java.net` 的 GA 归档并不是“官方源码”，改为 `OpenJDK`（Provider 保持 `jdk.java.net`，说明为“OpenJDK 官方参考实现，未附加厂商补丁”）。已安装记录里的 `SourceName` 是历史快照，不会自动改写。
- 配置编辑器撤销模型重做：
  - 撤销栈改为保存“编辑前”快照，而不是“提交后的状态”。第一次文本变化时压入一份快照并开启分组，后续输入归入同一组；撤销一次只回退一组，不再出现“撤销把整段修改全部撤掉”的情况。
  - 分组边界：输入停顿 500ms、Enter / Tab、鼠标点击、粘贴 / 剪切 / 复制行 / 格式化、切换文件。每组最多保留 50 个状态。
  - 修复 `Ctrl + Shift + Z`：`PreviewKeyDown` 同时用 `InputKeyboardSource` 和 Win32 `GetKeyState` 判断 Shift，并补充 `KeyboardAccelerator`（`Ctrl+Shift+Z`、`Ctrl+Y`）作为兜底。
  - 未保存圆点不再“先假设已修改”：只有低优先级同步真正比较出文本变化才置脏，撤销回保存版本时自动消失；圆点颜色由棕黄色（`SystemFillColorCautionBrush`）改为主题强调色（`AccentFillColorDefaultBrush`）。
  - 字段切换闪烁：文件列表改为 `ReconcileFileItems` 就地合并（复用对象、更新 `IsLoaded`、移动 / 插入 / 删除），不再 `Clear()` 整列重建；`ConfigFileItem.IsLoaded` 改为可观察属性，列表图标与徽标使用 `Mode=OneWay`。
  - 选中卡顿：`SelectionChanged` 只记录光标位置和“正在选择”标记，不再读取全文、不再无条件重新着色；语法着色只在 `_isHighlightPending` 为 true 时执行。文本同步合并到低优先级队列，同一批输入只 `GetText` 一次。
- 验证：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 通过，0 错误（仅既有 MVVMTK0045 与 UniversalCRT 警告）。Java 提权同步、编辑器撤销 / 重做 / 圆点 / 选中手感仍需在正常桌面人工验证。

## 最新变更（2026-10-25 第十一轮：下载提速——分段并发、停滞重试）

- 背景与实测：本机通过本地 HTTP 代理下载 GitHub 上的 JDK 21（约 190 MB），单连接约 1.9 MB/s，4 条 Range 连接合计约 13.8 MB/s；nginx.org 直连仅约 37 KB/s、走代理约 0.5~1 MB/s。确认瓶颈是“单连接被限速”，不是缓冲区大小。
- `DownloadService` 重写：
  - 下载前用 `Range: bytes=0-0` 探测总长度、是否支持 Range、ETag / Last-Modified。
  - 文件 ≥ 2 MB 且支持 Range 时走分段：分段大小 = `clamp(总长 / 8, 1 MB, 4 MB)`，最多 8 个工作任务从同一队列取分段（快的连接自动接手剩余分段，避免均分导致慢连接拖尾）。
  - `.part` 先 `SetLength` 预分配到完整大小，各分段用 `RandomAccess.WriteAsync(handle, buffer, offset)` 写入自己的偏移；完成后直接 `File.Move`，不需要合并、不占双份磁盘。
  - 每个分段发送 `If-Range`（只接受强 ETag 或 Last-Modified）并校验 `Content-Range` 的起点与总长；服务器返回 200、416 或区间信息不符时判定断点失效，清空后重来一次，仍失败则退回单连接。
  - 单连接路径保留，作为小文件、不支持 Range 与分段失败时的兜底；缓冲区 80 KB → 1 MB（`ArrayPool` 复用）。
  - 停滞检测：每次读取 15 秒无数据即超时重连；可重试错误（超时、IO、网络、408/429/5xx）最多重试 5 次，退避从 800ms 起逐次加倍（上限 10 秒）。
  - 进度：分段共享计数器每 200ms 汇总上报；`.part.json` 每 2 秒原子写盘（临时文件 + 改名），暂停 / 取消 / 失败时也会保存，退出应用后可续传。
  - HTTP 客户端：`AutomaticDecompression = None`（安装包已压缩，避免按压缩后长度切分导致文件损坏）、连接池上限 10、HTTP/2 允许多连接、保活 ping。
- 缓存清理：`ArchiveInstaller.DeleteCachedArchive` 同时清理 `.part.json` 与 `.part.json.tmp`。
- 新增常量：`DownloadBufferSize`（1 MB）、`DownloadMultiConnectionThresholdBytes`（2 MB）、`DownloadMaxConnections`（8）、`DownloadChunkSizeBytes`（4 MB）、`DownloadMinChunkSizeBytes`（1 MB）、`DownloadStallTimeoutSeconds`（15）、`DownloadMaxRetryAttempts`（5）、`DownloadRetryBaseDelayMilliseconds`（800）、`DownloadStateSaveIntervalMilliseconds`（2000）。
- 验证（隔离测试工程直接编译 `DownloadService.cs`，本机代理）：
  - nginx 1.30.6 zip（2.77 MB）：分段下载完成，3.9 秒，zip 45 个条目校验通过。
  - GitHub JDK 21（204 MB）：4 秒时取消（模拟暂停），进度文件记录 23.4 MB；继续后 23 秒完成，平均约 7.9 MB/s（单连接实测约 1.9 MB/s），zip 573 个条目校验通过，完成后无 `.part` / `.part.json` 残留。
  - 本地 Node 服务器：完全忽略 Range → 自动单连接，6 MB 文件 SHA256 一致；只对探测返回 206、其余返回 200 → 放弃分段并回退单连接，SHA256 一致。
- 用户选择的是 A（分段多连接）+ B（低成本调优）+ E（停滞重试）；C（多源测速）与 D（BITS）本轮不实现。

## 最新变更（2026-10-25 第十轮：后台并发安装、多下载源与配置编辑草稿）

- 安装任务脱离页面：新增 `InstallJobManager`（`AppHost` 单例），按 `组件Id + 版本号` 持有 `InstallJob`。安装页只订阅 `JobStateChanged` / `JobProgressChanged` 显示状态，`OnNavigatedFrom` 不再取消任务；离开页面后下载、解压、写安装记录继续执行，完成后由管理器 toast 提示。重新进入页面时从 `GetJobs` 恢复正在运行 / 暂停 / 失败的任务与进度。
- 并发安装：去掉全局 `_isInstalling`，同一组件的多个版本可同时安装，每行独立暂停 / 继续 / 取消；取消或失败后任务移出管理器，暂停任务保留以便续传。Java 同时完成多个版本时用队列依次弹出切换询问，避免多个 `ContentDialog` 冲突。
- 并发安全：`AppRepository` 为服务 / 语言列表加锁并提供快照读取（`GetAllInstalledServices/Languages`），各页面与 `ServiceManager` 改用快照；`ServiceManager` 的端口分配加 `_portReservationGate` 与预留端口集合，避免两个服务同时安装选到同一端口。
- 多下载源：新增 `DownloadSource`（Id、名称、Provider、说明、图标、类型、主页、默认标记、版本列表）与 `DownloadSourceType`（Official / Vendor / GitHub / Mirror）；`ComponentDefinition.Versions` 改为所有来源的版本合集去重。Nginx 目前只有 `nginx.org` 官方源；Java 配置官方 `jdk.java.net`、Microsoft OpenJDK（21.0.2）、Adoptium Temurin GitHub（21.0.2 / 17.0.2）。`InstallSourceSelection` 增加 `SourceId`，`InstallSourceKind.Official` 改名为 `Download`。
- 安装页来源 UI：改用“图标 + 名称 + 来源站点 + 类型徽标”的列表（`SourceList`），下方显示来源说明和主页链接；切换来源后逐版本更新“该源暂无”。本地导入仍是独立入口，不与下载源混在一起。打开页面时优先选中正在运行 / 暂停 / 失败任务使用的来源。
- 配置编辑器快捷键：`KeyDown` 改为 `PreviewKeyDown`（RichEditBox 会先消费 Ctrl+Z，普通 KeyDown 收不到）；新增 `Ctrl + Shift + Z` 重做，`Ctrl + Z` 撤销、`Ctrl + S` 保存、`Ctrl + D` 复制行保留。撤销 / 重做使用文本 + 选区快照，新编辑会清空重做栈。
- 去掉富文本选择浮层：`ConfigEditor.SelectionFlyout = null`（XAML 同时写 `{x:Null}`），选中文字不再出现粗体 / 斜体 / 下划线；右键改为自建纯文本菜单（撤销、重做、剪切、复制、粘贴），粘贴与键盘共用 `PasteFromClipboardAsync`。
- 未保存标记：删除底部“● 有未保存的修改”，改为 `ConfigFileItem.IsDirty` 驱动的左侧列表彩色圆点，保存后自动消失；底部只保留文件路径。
- 切换文件不再提示保存：新增 `FileEditState` 草稿字典，按路径保存文本、保存基准、光标 / 选区和独立的撤销 / 重做历史；`LoadFileAsync` 优先恢复草稿。刷新 / 新建 / 删除也不再触发保存询问。关闭窗口时统一列出所有有未保存修改的文件，提供“全部保存 / 放弃修改 / 取消”，全部保存依次调用 `SaveConfigFileAsync`，任一失败则保持窗口打开。
- 验证：Debug x64 构建 0 错误（仅既有 MVVMTK0045 警告）；后台安装、来源切换、配置草稿与关闭批量保存需在正常桌面人工验证。
- 下载提速方案已在第十一轮按用户选择落地（分段多连接 + 低成本调优 + 停滞重试）。

## 最新变更（2026-10-25 第九轮：退出停服、配置列表刷新与编辑快捷键）

- 设置新增“退出应用时停止所有正在运行的服务”，默认关闭：`AppSettings.StopServicesOnExit`（默认 `false`），设置页勾选后立即保存生效。关闭时退出后服务继续在后台运行，下次启动可直接接管。
- 退出停服实现：`ServiceManager.StopAllRunningAsync` 逐个检查并停止所有已安装服务，收集失败项；`MainWindow.OnAppWindowClosing` 只在真正退出时（托盘“退出”或关闭行为为“退出”）拦截关闭，异步停止完成后再调用 `Close()`；最小化到托盘不算退出，不会停服。单个服务停止失败不阻塞退出，只写日志。
- 保存配置后刷新文件列表：保存成功后以 `reloadFile: false` 重新执行配置发现，立即更新“未加载”徽标；刷新只重建左侧列表和当前项绑定，不重新读取文件，避免覆盖保存期间正在输入的内容。为此从 `LoadFileAsync` 拆出 `UpdateCurrentFileTexts`。
- 底部信息栏改为两列：左侧文件路径（`CharacterEllipsis`），右侧“● 有未保存的修改”（`NoWrap`、独立 Auto 列），路径过长时省略，不再与提示重叠。
- 复制 / 剪切更顺畅：`Ctrl + C` / `Ctrl + X` 不再走 RichEditBox 的富文本剪贴板路径，改为自行读取 `selection.Text`、转成 CRLF 纯文本后写入 `DataPackage` 并 `Clipboard.Flush()`；拖动选择期间推迟语法着色，选择结束后再重新排队，避免着色重排打断选择。
- 编辑快捷键：`Ctrl + Z` 撤销、`Ctrl + D` 复制当前行（有选中内容时复制选中范围覆盖的整行并插入到下方，选区落到副本上）。RichEditBox 原生撤销会被语法高亮的格式变更污染，因此设置 `Document.UndoLimit = 0` 关闭原生撤销，改为编辑器自管快照：输入停顿 500ms 后记录文本 + 选区，最多 50 个状态；保存、格式化、切换文件时提交或重置历史。
- 新增常量：`AppConstants.ConfigUndoSnapshotDelayMilliseconds`（500）、`ConfigUndoMaxStates`（50）、`ClipboardLineEnding`（`\r\n`）。
- 验证：Debug x64 构建 0 错误（21 条既有 MVVMTK0045 警告）。复制手感、撤销 / 行复制、退出停服和保存后徽标刷新需在正常桌面人工确认。
- 踩坑：`Ctrl + D` 的光标可能停在文档最末端（最后一个段落标记之后，`start == rawText.Length`），直接 `LastIndexOf('\r', start - 1)` 会得到无效行首；先把位置夹回 `rawText.Length - 1` 再计算行边界。

## 最新变更（2026-10-24 第八轮：配置编辑体验、进程重命名与滚动条修复）

- 配置编辑器提示改为浮动 Toast：删除底部状态 `InfoBar`（不再占一行布局），保存、新建等结果统一用 `ToastHost` 浮动显示并自动消失；格式化成功的两条提示（“已重新缩进并统一空白…写入文件”和“格式化完成”）直接删除，仅保留失败提示。
- 修复打开配置无高亮 / 打开卡顿：根本原因是首次着色在模板尚未完成布局时执行，RichEditBox 的字符格式不生效；现在文件加载后按 `DispatcherQueuePriority.Low` 排队，先应用滚动条样式、`UpdateLayout()`，再着色。`ApplyHighlight` 使用 `BatchDisplayUpdates/ApplyDisplayUpdates` 合并重绘，只有着色成功才更新 `_lastHighlightedText`，并保留着色前后的滚动偏移。
- 配置列表展示未加载文件：`ConfigFileEntry` 增加 `IsLoaded`（默认 true）；`NginxConfigFileDiscovery` 在 include 扫描后，非递归扫描推荐的配置目录（如 `conf`）里的 `*.conf`，去重并受 `ConfigDiscoveryMaxFiles` 限制，加入 `IsLoaded: false` 条目。列表用警告图标 + “未加载”徽标表达，页脚说明未加载文件需加入 include 才生效；新建文件若未被 include，也按未加载项展示。
- 新增“修改进程名”：服务详情显示 `ExecutableFileName`；`InstalledService.ExecutableFileName` 持久化到安装记录。`NginxService` 新增 `GetExecutableFileName`、`ValidateExecutableFileName`（自动补 `.exe`、长度与非法字符校验）和 `RenameExecutableAsync`（运行中拒绝、检查原名/目标存在、`File.Move`、更新安装记录）；启动、停止、`nginx -t`、日志、进程匹配全部改用配置的文件名。服务页新增“修改进程名”按钮，运行中禁用，ContentDialog 输入名称（只填主体，自动补 `.exe`）。
- 滚动条“差一块”修复：自定义 `FullLengthScrollViewerStyle` 的模板让内容 `ScrollContentPresenter` 跨 2 行 2 列，垂直条 `Grid.RowSpan="2"`、水平条 `Grid.ColumnSpan="2"`，并补齐完整的 `ScrollingIndicatorStates` 视觉状态（否则覆盖式滚动条一直停留在 `NoIndicator`，看起来不可见）。由于控件模板内部的 ScrollViewer 不一定命中窗口级隐式样式，改为在代码里显式赋值：配置编辑器 `ApplyFullLengthScrollViewerStyle`，日志查看器 `GetLogScrollViewer`（并缓存结果）；两处窗口级隐式样式已删除。
- 验证（Debug x64，UIA + 日志）：编辑器打开即高亮；文件列表显示 7 项，其中 `conf/extra.conf`、`conf/fastcgi.conf` 带“未加载”徽标；临时写入诊断日志确认编辑器内部 `ScrollViewer` 高 417.6 DIP、垂直条高 416 DIP、父 Grid `RowSpan=2`，日志窗口内部 `ScrollViewer` 高 348.8 DIP、垂直条高 346.4 DIP、`RowSpan=2`（滚动条轨道已到末端），验证后删除诊断代码；重命名流程 `nginx.exe → nginx-8080.exe → nginx.exe` 文件与安装记录同步，启动后任务管理器显示两个 `nginx-8080.exe` 进程，停止后进程清零；测试配置与临时进程已清理。

## 最新变更（2026-10-23 第七轮：配置编辑与日志查看体验修复）

- 安装页本地导入按钮文案由“选择目录并检测版本”改为“选择文件夹”，相关注释和提示同步更新。
- 修复配置编辑器“未修改却提示未保存”：原因仍是 RichEditBox 的 `GetText` 段落标记与文件原文往返差异。不再用文件原文当基准，而是在 `SetText` 后从控件读回文本作为 `_baselineText`；切换/关闭判断改用 `_isDirty` 标记，输入停顿、着色完成后再与基准精确比对（撤销回原文时提示会自动消失）。
- 配置编辑器滚动回弹：着色时先记录 RichEditBox 内部 ScrollViewer 的偏移，着色结束、布局完成后恢复；格式化也保留当前滚动位置。内容未变化时跳过着色，避免反复操作。
- 修复“格式化没有变化”：原格式化器只调整行首缩进，对已经大致对齐的配置几乎不产生可见变化。现在同时把指令之间的连续空格 / 制表符压缩成一个空格、去掉行首行尾空白、压缩连续空行；引号和 `#` 注释内容保持原样，指令顺序不重排。
- 粘贴卡死/退出加固：`RichEditBox` 的 Paste 事件改为自行读取剪贴板纯文本并插入，绕开富文本 / 图片解析路径；单次粘贴超过 100 万字符直接拒绝。`TextChanged` 中不再调用 `GetText`；着色超过 20 万字符自动跳过；重叠判断从 O(匹配数²) 改为 O(字符数)，避免大段粘贴时长时间占用 UI 线程。
- 日志查看器回弹：根因是每次自动刷新都重设 `TextBox.Text`，赋值会把滚动位置重置。现在内容未变化时直接跳过；内容变化时，停留在底部附近则跟随最新日志，否则恢复原来的滚动偏移。判断是否在底部改用 TextBox 内部 ScrollViewer 的 `VerticalOffset / ScrollableHeight`，不再依赖选择位置；切换日志文件时默认滚到底部。
- 其他健壮性调整：格式化、未保存对话框增加异常兜底；主题切换后重新着色并重置缓存的内部 ScrollViewer；定时器 Tick 改为具名方法并在窗口关闭时解绑；新增 `VisualTreeUtilities.FindDescendant<T>` 供两个窗口复用。
- 验证（隔离测试实例，Debug x64）：打开文件后无“未保存”提示；未修改切换文件不弹框；粘贴纯文本成功且只插入一次；格式化对乱缩进 / 多空格配置产生可见变化，长文件（280 行）格式化后滚动位置完全不变；日志窗口在向上翻看时追加新日志，滚动偏移保持 743.04 不变，停留在底部时继续跟随末尾；新增内容均可见。

## 最新变更（2026-10-23 第六轮：数据根目录、本地导入与配置编辑器）

- 数据目录收敛为单一“数据根目录”：设置页只保留一个可配置项，默认 exe 同级 `MyEnvHome`；`config/cache/logs/services/languages` 固定由它派生，不再单独配置。自定义根目录记录在默认 `MyEnvHome\data-root.json`，避免“配置记录配置位置”的循环依赖。切换根目录时由 `DataRootMigrator` 整体迁移整棵目录树（同盘 Move 重试、跨盘复制+删除），有服务运行时会拒绝切换；切换成功后重新激活当前 Java 环境。`LegacyLayoutMigrator` 同步改为只判断数据根目录指针或默认 config 是否存在。
- 本地导入改为“检测后确认”：选择目录后先调用 `LocalVersionDetector`（Nginx `-v`、Java `-version`）识别版本，再弹 `LocalImportDialog`；可确认检测到的版本（不在清单中的本地版本也允许导入），并选择“复制到安装目录”或“直接使用原目录”。直接使用模式不复制文件，安装记录标记 `IsInPlace`，卸载只移除记录不删除原目录；Nginx 仍会向原目录配置写入分配到的端口。安装页不再在选择目录后显示路径。
- 安装进度内联到版本行：删除底部独立进度卡片，每个版本行自己维护进度标题、百分比、详情、暂停/继续、取消/关闭；完成态标题统一为“安装完成 / 导入完成”，不再残留“正在安装”，并修正标题前的空格对齐。
- 配置编辑器改为独立 `ConfigEditorWindow`：可自由拖动、调整大小、最大化；左侧自动发现主配置及 include 引用文件，支持相对/绝对路径、`*`/`?` 通配符、嵌套 include、去重和数量上限；支持新建、删除、刷新文件，未保存时切换/关闭会提示。右侧保留语法高亮，新增按服务策略的格式化、保存、保存并重载（`nginx -t` 通过后 `-s reload`）、Ctrl+S；独立窗口解决了原 ContentDialog 内向下滚动自动回弹的问题（后续仍存在的“着色/整段赋值导致回弹”在第七轮单独修复）。旧 `ConfigEditorDialog` 已备份到 `.trash` 并移除。
- 新增策略接口：`IConfigFileDiscovery`（Nginx 实现 + 单文件兜底）与 `IConfigFormatter`（Nginx 花括号缩进 + 纯文本兜底），以后 MySQL/Redis 可各加一套；`NginxService` 新增 `SaveConfigFileAsync`（任意配置文件写盘 + 整份校验 + 失败还原/删除新文件）和 `ReloadAsync`。
- README 中英文同步更新：单一数据根目录与整体迁移、本地导入检测与两种文件处理方式、版本行内进度、独立配置编辑器（文件发现/格式化/保存并重载/未保存提示）、目录布局改为 `data-root.json` 以及对应已知限制。
- 验证：Debug x64 编译 0 错误；本地导入、内联进度、独立配置窗口、include 扫描、新建/删除、格式化、保存并重载需在正常桌面做 UI 实测。

## 最新变更（2026-10-23 第五轮：交互细节优化）

- 本地导入：选择“从本地导入”只切换安装来源面板，不再自动弹出目录选择器；用户点击“选择目录”后才打开文件夹选择器。
- 问号提示加速：`HintIcon` 改为创建 `ToolTip` 对象并自行控制 `IsOpen`，指针进入或键盘聚焦时立即显示，指针离开、失焦、控件卸载时关闭，绕开系统约 1 秒的默认悬停延迟。
- 日志查看器：由 `ContentDialog`（`LogViewerDialog`）改为独立窗口 `LogViewerWindow`，使用自定义标题栏，可拖动移动、可调整大小（默认 960×640，最小 720×460，不可最大化），保留日志文件 / 行数 / 自动刷新 / 立即刷新和错误提示；主窗口关闭时通过 `CloseAll()` 一并关闭日志窗口，避免进程残留。`AppConstants` 新增 `LogViewer*` 窗口尺寸常量。
- 1.0.0 版本排查：语言页和服务页出现的 1.0.0 不是程序默认值，而是 2026-10-19 迁移测试遗留的 `svc-test` / `lang-test` 安装记录（Debug 输出目录 `MyEnvHome/config` 与旧 `config` 各一份，安装目录里只有 10 字节的假 exe）。已清空两处 `installed-*.json` 并删除假安装目录，原文件备份在 `.trash`；代码中没有默认版本逻辑，版本列表完全来自 `installed-services.json` / `installed-languages.json`。
- 验证：Debug x64 编译 0 错误；UI 冒烟验证日志窗口可打开（960×640，独立顶层窗口，标题栏为 `AppWindow Custom Title Bar`，能读取测试 error.log）。当前会话无法把窗口置前，模拟鼠标拖动对主窗口和日志窗口都无效，拖拽手感需在正常桌面人工确认。

## 最新变更（2026-10-23 第四轮：提示与安装来源优化）

- 问号提示精简：设置页 `HintIcon` 从 9 处减到 3 处（配置目录、服务安装目录、语言安装目录），删除应用名称、关闭行为、目录总览、全局快捷键和菜单设置处冗余提示；安装页 2 处、语言页系统环境 1 处提示删除；语言页副标题“安装多个 OpenJDK 版本，并通过用户级 JAVA_HOME 一键切换”删除。
- 问号图标换素材：`HintIcon` 由 `FontIcon` 改为 `Assets/help-64.png`（素材 `帮助x64.png`，64×64，显示为 14×14，高 DPI 下清晰）。未使用 32px 版本，因为 14 DIP 在高缩放下需要 64px 源图。
- 官方下载页：`ComponentDefinition.Website` 改名 `DownloadPageUrl`；安装页“官方源”展示可点击的官方下载地址，删除“官方源来自……下载地址。”文案。服务页左侧 Nginx 名称旁新增官网按钮（`HyperlinkButton`，跳 `https://nginx.org/en/download.html`），并删除“高性能 HTTP 服务器与反向代理”描述；详情标题改为“Nginx 版本详情”。
- 版本解释词：删除 `SupportedVersion.Note` 及“最新稳定分支，推荐使用”“成熟稳定版本，兼容旧项目”等文案，版本行只保留“推荐 / 已安装”标记。
- 安装来源重构：彻底删除自定义下载源（`DownloadSourceKind` → `InstallSourceKind`，`DownloadSourceSelection` → `InstallSourceSelection`，移除安装记录的 `SourceUrl`），改为“官方源 / 从本地导入”。
- 本地导入：`FolderPickerHelper`（`Core/`）统一非打包窗口的 `InitializeWithWindow`；安装页选择已解压的组件根目录后校验 `nginx.exe` 或 `bin\java.exe`，服务、语言管理器通过 `ArchiveInstaller.ImportDirectoryAsync` 在目标父目录建立 staging、递归复制后整体 `Directory.Move`。源目录只读不移动；拒绝源=目标、目标位于源内部，避免递归复制。安装进度使用新增的 `InstallPhase.Importing`，此时不显示暂停按钮。
- 安装页“安装来源”卡片：官方源面板显示下载地址链接；本地导入面板显示“目录规范”提示（根目录直接包含可执行文件、版本一致、导入为复制）。选择本地导入会自动弹出目录选择器，校验失败会清空选择。
- README 中英文同步：安装来源说明、Nginx 官网按钮、提示图标调整、已知限制更新。

## 最新变更（2026-10-20 第三轮）

- 设置页全面改为即时生效：移除底部“保存设置”按钮；关闭行为、主题、材质、菜单显隐/排序选择后立即写入 `settings.json` 并刷新主窗口；目录选择后立即切换/应用；应用名称与全局快捷键保留独立“应用”按钮。设置写入统一走 `AppRepository.SaveSettings → SettingsChanged`，主窗口实时更新标题、主题、材质、菜单与快捷键。
- 修复材质切换无效：`ThemeService` 在材质变化时先清空 `SystemBackdrop` 再赋新对象，强制系统重建材质控制器；设置页不再等保存。
- 设置页外观只保留“颜色模式”“窗口材质”两个中文下拉框，删除全部说明文本；其他页面的常驻长提示改为 `HintIcon` 问号，悬停显示。
- 设置第二侧栏与内容双向联动：点击分类滚动到对应卡片；滚动停止后按视口顶部自动选中对应分类；点击卡片本身也会选中侧栏项。用 120 ms 防抖 + 700 ms 程序滚动抑制避免选中项跳动。
- 新增单实例：命名互斥量 `Local\MyEnv.SingleInstance`；第二进程等待 Ready 事件后 `RegisterWindowMessage + HWND_BROADCAST` 唤醒已运行窗口；新增 `WindowMessageRouter` 统一 WndProc 钩子，解决快捷键与单实例各自子类化冲突。
- 标题栏移除“开发环境管理工具”后缀，只显示应用图标与可配置名称。
- 托盘右键菜单去掉快捷键文字；升级 `H.NotifyIcon.WinUI` 到 2.5.0-beta.3 修复高 DPI 菜单变窄/滚动条，并给托盘 `MenuFlyoutPresenter` 设置 180 最小宽度。
- 配置编辑器由 `TextBox` 改为 `RichEditBox`，新增按组件选择的高亮策略：Nginx（指令、变量、开关值、数字、字符串、注释）、MySQL（节名、等号左键名、布尔值、数值/单位、三种注释）、Redis（行首指令、布尔值、数字、字符串、行首注释）；规则按声明顺序“先命中优先”，注释/字符串内的关键字不会二次着色；浅色/深色主题分别取色；输入停顿 180 ms 后重新着色。
- 安装页、语言页的常驻提示改为问号，网络/缓存/目录说明合并到对应图标；`ServicePage` 的端口状态提示属于动态反馈，保留。

## 最新变更（2026-10-20 第二轮）

- 构建脚本移入 `scripts/`：以脚本上一级为仓库根目录，使用绝对路径发布；`build.bat` 检测 `dotnet`、.NET 10 SDK 和正在运行的 `MyEnv.exe`，`clean.bat` 保留 `build/MyEnvHome` 运行时数据。已在无 `bin/obj/build` 的干净目录模拟全新克隆，`scripts/build.bat` 成功产出约 93 MB 单文件 exe；`clean.bat` 验证不会删除 `MyEnvHome`。
- 设置页第二菜单从横向 `SelectorBar` 改为左侧竖向 ListView（与服务和语言页的版本列表同款样式），保留点击滚动定位，保存栏固定在右侧内容底部。
- 服务页端口输入框隐藏 NumberBox 上下调节按钮（`SpinButtonPlacementMode=Hidden`）。
- 服务页和语言页的安装目录最多显示两行，超出部分用省略号（`MaxLines=2` + `TextTrimming=CharacterEllipsis`）。
- 托盘右键菜单从 H.NotifyIcon 的 `PopupMenu` 切换为 `SecondWindow`，由透明窗口承载 XAML MenuFlyout，获得 WinUI 3 原生圆角、亚克力和 Segoe Fluent 图标；菜单新增“设置”入口，并在“打开主窗口”右侧显示全局快捷键。
- 防火墙提示：用户确认保持现状，不修改监听范围或防火墙规则。MyEnv 端口检测的通配 `Listen` 和 Nginx 默认 `0.0.0.0` 监听仍会触发 Windows 防火墙“公用/专用网络”提示；这是系统对入站监听的正常询问，本机回环访问不受影响。若以后需要消除，可选“仅监听 127.0.0.1”（无需管理员，放弃局域网访问）或手动允许应用（保留局域网，仅需一次）。（详见下方关键决策）

## 最新变更（2026-10-20）

- 仓库改为方案 A：Git 根目录定在 `MyEnv`，`README.md`、`build/` 与源码同级，构建脚本后来移入 `scripts/`；脚本以 `%~dp0..` 为根，不再依赖工作区父目录。新增 `.gitignore`（排除 `bin/obj/build/MyEnvHome`，故意不写 `services/`、`languages/`，避免大小写不敏感地忽略源码 `Services/`）和 `.gitattributes`（`.bat` 固定 CRLF）。
- 更正 Nginx 中文路径结论：Nginx 本身支持中文安装目录。限制来自命令行 `-p` 传入中文绝对路径（`1113: No mapping for the Unicode character exists...`）。改为把安装目录设为 `WorkingDirectory`，只传相对参数 `-p .` 与 `-c conf/nginx.conf`，启动、停止、`-t` 校验、日志与进程匹配全部使用真实安装目录；删除运行时目录联接创建逻辑，仅保留卸载时清理旧版本遗留的联接。已通过应用 UI 启动中文路径下的 Nginx 1.30.6，HTTP 200，再停止成功。
- 修复单文件发布体积异常：`build\MyEnvHome` 位于项目目录内时会被 MSBuild 默认 glob 扫描，发布体积从 97 MB 膨胀到 570 MB。在 `MyEnv.csproj` 增加 `DefaultItemExcludes=$(DefaultItemExcludes);build\**` 后恢复正常。
- 数据布局改为 `MyEnvHome/{config,cache,logs,services,languages}`；当时五个目录可在设置中分别修改并恢复默认（第六轮已改为只配置一个数据根目录）。新增 `LegacyLayoutMigrator`：首次启动把旧版安装目录整体搬入、复制并改写 JSON 路径、尽量迁移缓存/日志；失败回滚并继续使用旧目录。
- 迁移健壮性补强：目录移动最多重试 6 次（每次 300 ms），应对杀毒软件/资源管理器的短暂占用；服务与语言目录移动失败时中止并回滚，不再静默产生半迁移布局；完成判断改为“`MyEnvHome\config` 或配置指针存在”，失败后下次启动可继续重试；目标目录已存在时合并提交。
- 设置页第二菜单已改为左侧竖向分类列表（详见 2026-10-20 第二轮），只做滚动定位，所有设置仍显示在同一页；目录卡片当时为五行（第六轮已合并为单一数据根目录）。
- 新增 `Controls/ToastHost`：安装成功、服务启停成功、端口修改、切换 Java、卸载完成、设置保存等成功提示改为顶部浮动提示，约 3.2 秒自动淡出，不阻塞操作。
- 托盘右键菜单经历两版：`PopupMenu` 模式只执行 `MenuFlyoutItem.Command`、不触发 `Click`，且是旧式 Win32 菜单；现改为 `SecondWindow` 模式承载 XAML MenuFlyout，菜单项仍统一用 `RelayCommand` 并通过 `DispatcherQueue` 回到 UI 线程。
- 窗口材质继续使用原生 `SystemBackdrop`：Mica 改为 `MicaKind.Base`，Acrylic 使用 `DesktopAcrylicBackdrop`；设置页显示 `MicaController.IsSupported()` / `DesktopAcrylicController.IsSupported()` 结果和回退说明。
- 构建脚本已移入 `scripts/`：UTF-8 / CRLF，双击可用；发布单文件自包含 exe 到仓库根目录 `build/`。
- 新增中英双语 `README.md`：功能、系统要求、目录结构、构建方式、已知限制。
- 修复全局快捷键显示缺少分隔符：`Ctrl + AltM` → `Ctrl + Alt + M`。
- 修复端口冲突漏判：绑定通配地址前先查 `IPGlobalProperties.GetActiveTcpListeners()`，现在能识别占用回环地址的进程并显示名称/PID。
- 修复 nginx.conf 保存后失效：WinUI TextBox 产生孤立 `\r`，Nginx 的 `#` 注释只认 `\n`；保存前统一规范为 CRLF。
- 修复服务侧栏端口不刷新：`PortText` 绑定改为 `Mode=OneWay`。
- 安装进度卡片出现时自动滚动到可见位置。

## 当前进度

已完成：
- 全局提示与数据目录（第二十轮）：所有成功 / 警告 / 错误改为顶部浮动提示并自动消失，页面不再因报错跳回顶部；选择目录固定使用 `<所选目录>\MyEnvHome`，只有该 `MyEnvHome` 非空时才拒绝；默认位置提示改为“exe 所在目录下的 MyEnvHome”。
- 下载中心（第二十轮）：一级“下载”菜单 + 活动任务徽标 + 下载页（暂停 / 继续 / 取消 / 移除 / 重新下载）+ 概览“正在下载”卡片（最多 3 条）。
- MySQL 详情与 root 密码（第二十轮）：MySQL 详情精简为运行状态、端口、来源、安装时间、安装目录；“root 密码”支持查看复制、仅保存记录、同步修改数据库（服务未启动时自动启动并恢复）。
- 自动刷新（第二十轮）：`IRefreshablePage` + 主窗口统一分发，安装完成后自动刷新当前停留的页面（含概览）。
- 基础框架、无边框主窗口、导航、主题/材质、设置页、托盘、全局快捷键。
- Nginx：安装（从下载源、本地导入、暂停/续传）、启动、停止、端口修改与冲突提示、配置编辑与 `nginx -t`、错误/访问日志查看、卸载、中文安装目录启动。
- MySQL（第十三、十四轮）：8.4.13 / 9.7.4 / 5.7.44 安装（下载或本地导入、暂停/续传）、首次初始化与 root 密码/连接范围、普通进程启动停止、端口修改、`my.ini` 单文件编辑与重启、错误日志、修改 root 密码、卸载零残留；非 ASCII 安装目录曾用临时盘符映射，第十七轮已移除，改为安装前的路径提示与目录选择，详见上方最新变更。
- MySQL 端口与启动诊断（第十五轮）：端口替换 / 读取改为逐行解析并按 MySQL“后者生效”语义取值，修复 CRLF 配置下改端口不生效；启动时增量监控错误日志，按实际端口、致命错误、进程退出、20 秒无进展快速失败，并从日志带回真实原因。
- MySQL 按版本初始化设置（第十六轮）：端口、连接范围、root 密码按版本保存到 `config/mysql-setup-drafts.json`，切换页面 / 重启应用后恢复；端口与密码均可留空，留空时自动分配端口或生成 16 位随机密码并要求确认复制。
- MySQL 路径与每版本设置（第十七轮）：移除虚拟盘符；默认安装目录包含中文时提供“更换目录 / 迁移 MyEnvHome / 仍然继续”三种选择；支持数据根目录外的自定义安装目录（带卸载安全标记）；初始化设置改为每次安装按版本弹窗，任务捕获设置后修改其他版本不会影响本次安装。
- 安装页与 MySQL 设置体验（第十八轮）：安装来源与可用版本合并为一张卡片，来源收进单行下拉框；MySQL 版本行显示按版本保存的端口 / 范围 / 密码摘要，行内“设置”可预配置，安装时直接复用已保存设置、只在首次或端口冲突时弹窗；`my.ini` 读取自动去 BOM / 转 UTF-8 无 BOM，8.x / 9.x 初始化前先 `--validate-config`。
- 版本校验与展示（第十六轮）：下载 / 解压 / 本地导入后核对程序文件版本；MySQL 初始化后用 `SELECT VERSION()` 复核服务器版本并写入 `MySqlActualVersion`；服务页显示程序文件版本、初始化服务器版本和带 `-P` 的完整连接命令。
- 模块化（第十六轮）：服务 / 语言改为 `IServiceModule` / `ILanguageModule` 注册表分发；MySQL 5.7 / 8.x / 9.x 差异收敛到 `IMySqlVersionPolicy` 策略。
- 默认菜单（第十五轮）：首次运行的设置默认勾选所有 `IsAvailable` 组件（Nginx、MySQL、Java），已保存的菜单选择保持不变。
- Java：环境检测、安装（多个下载源、本地导入）、切换（JAVA_HOME/PATH）、当前版本标记、卸载并清理环境变量。
- 安装页：多下载源列表（图标 + 名称 + 类型徽标）、版本合集与“该源暂无”、已安装标记、本地导入（先检测版本再确认复制/直接使用原目录）、目录规范提示、失败清理；安装进度内联在对应版本行，支持暂停/继续/取消；任务在后台继续，离开页面不中断，重新进入自动恢复（第六、十轮）。
- 配置编辑器：独立可拖动 / 可调整大小的 `ConfigEditorWindow`，自动列出 include 引用的文件，支持新建/删除/刷新、按服务格式化、保存、保存并重载、未保存提示、Ctrl+S（第六轮）。
- 配置编辑器体验修复（第七轮）：按钮文案改为“选择文件夹”；修复未修改却提示未保存；着色 / 格式化不再重置滚动位置；格式化会统一缩进、行内空白并压缩连续空行；粘贴改为纯文本并加长度上限，降低大段粘贴卡死风险。
- 日志查看器滚动保持（第七轮）：内容未变化不再重设文本；向上翻看时保持位置，停留底部时自动跟随最新日志。
- 配置编辑器体验修复（第八轮）：窗口内提示改为浮动 Toast 并取消格式化成功提示；首次打开即完成高亮，`BatchDisplayUpdates` 降低整篇着色卡顿；左侧额外展示建议目录中未被 include 的 `.conf` 并标记“未加载”；配置编辑器与日志查看器的横向/纵向滚动条都能到达末端。
- Nginx 进程重命名（第八轮）：服务详情显示可执行文件名，停止后可改名（自动补 `.exe`），名称持久化并用于启动、停止、配置校验、日志与进程匹配。
- 退出与编辑体验（第九轮）：设置新增“退出应用时停止所有正在运行的服务”（默认关闭）；保存配置后自动刷新文件列表与“未加载”徽标；底部路径与未保存提示分列显示；配置编辑器新增 `Ctrl + Z` 撤销、`Ctrl + D` 复制行，`Ctrl + C` / `Ctrl + X` 改为纯文本 CRLF 复制，选中期间暂缓语法着色。
- 后台安装与多下载源（第十轮）：`InstallJobManager` 让安装脱离页面生命周期并支持同组件多版本并发；仓库读取加锁、端口分配预留；Nginx / Java 下载源模型化，Java 提供官方、Microsoft、Adoptium 三个来源，安装页用图标 + 名称选择。
- 配置编辑草稿（第十轮）：快捷键改为 `PreviewKeyDown` 并补齐 `Ctrl + Shift + Z` 重做；去掉富文本选择浮层，改用纯文本右键菜单；未保存状态改为文件列表圆点；每个文件独立保存草稿、光标和撤销历史，切换文件不提示，关闭窗口时统一批量保存。
- 下载提速（第十一轮）：`DownloadService` 支持最多 8 条连接的分段并发下载；`.part` 预分配后按偏移写入、进度持久化到 `.part.json`；不支持 Range 或区间异常时自动回退单连接；15 秒停滞重连与最多 5 次退避重试；缓冲区提升到 1 MB 并用 `ArrayPool` 复用。
- Java 切换真正生效（第十二轮）：默认写用户级 `JAVA_HOME` / PATH；系统 PATH 通过 `%JAVA_HOME%` 抢占时，提权同步系统 `JAVA_HOME`，UAC 取消则整次切换失败；卸载时恢复系统原值。安装页来源图标改为随程序打包的 GitHub / Microsoft / OpenJDK 图标，`jdk.java.net` 来源更名为 `OpenJDK`。
- 配置编辑体验（第十二轮）：撤销改为“编辑前快照 + 分组”，连续输入一次撤销；`Ctrl+Shift+Z` / `Ctrl+Y` 重做可用；未保存圆点只在真实文本差异时显示并改为强调色；文件列表就地合并消除切换闪烁；选择文本不再触发全文读取与无条件着色，选中手感更顺。
- 日志查看器：独立可拖动 / 可调整大小的 `LogViewerWindow`，主窗口关闭时自动一并关闭（第五轮）。
- 提示精简与帮助图标替换：设置页仅保留 3 处提示图标，安装页、语言页删除冗余提示；版本列表去掉解释词；Nginx 侧栏新增官网按钮；问号提示改为悬停 / 聚焦立即显示（第五轮）。
- 设置：应用名、关闭行为、单一数据根目录（子目录固定派生，切换时整体迁移）、主题、材质、快捷键录制、菜单启用与排序、设置持久化；左侧竖向分类菜单快速定位（第六轮）。
- 设置实时生效（第三轮）：选项即时写入并应用，输入项独立确认；目录即时切换；侧栏与内容双向联动；外观使用中文下拉框。
- 单实例：重复启动只保留一个进程，第二次启动会唤醒并前置已运行窗口。
- 配置编辑器：`RichEditBox` + 按组件选择的语法高亮策略（Nginx / MySQL / Redis），明暗主题分别取色；配置发现与格式化也改为策略模式。
- 托盘菜单：去掉快捷键文字；升级依赖并固定最小宽度，修复高 DPI 下菜单变窄与滚动条。
- 帮助提示：新增 `HintIcon`，设置、安装、语言页面的长提示改为悬停显示；现在改为立即显示。
- 测试数据：已清理 Debug 运行数据里遗留的 `svc-test` / `lang-test` 1.0.0 安装记录和假安装目录。
- 成功提示：顶部浮动 Toast，自动消失。
- 数据迁移：旧布局 → `MyEnvHome`，自动回滚与旧目录回退。
- 仓库结构：Git 根目录为工作区，源码位于 `MyEnv/`，构建/清理脚本与文档位于根目录，`build/` 存放产物；`.gitignore`/`.gitattributes` 就位，克隆后可直接构建。
- 发布脚本与 README、JOB.md。

已实测：
- 构建脚本（旧结构，脚本位于 `scripts/`）：在不含 `bin/obj/build/.vs` 的临时目录模拟全新克隆，`scripts/build.bat` 成功发布约 93 MB 单文件 exe；`scripts/clean.bat` 删除 `bin/obj` 与发布产物后保留 `build/MyEnvHome` 标记文件。
- Debug 构建启动：使用 `SecondWindow` 托盘模式后应用正常启动，日志无“初始化托盘图标失败”。
- 旧布局迁移：Debug 输出目录构造 `config/services/languages` + 安装记录，启动后目录整体迁入 `MyEnvHome`，settings 与安装记录中的路径正确改写，缓存/日志迁移成功。
- 真实数据迁移：`build\` 下 15 MB Nginx 与 618 MB Java 安装整体迁入 `build\MyEnvHome`，安装记录路径全部改写；目录被文件句柄占用时验证了“中止 + 回滚旧布局”，释放占用后再次启动可继续迁移并成功。
- 设置页第二菜单栏点击“目录”后滚动到目录卡片；保存设置后顶部浮动提示出现，约 3.2 秒后自动消失（UI Automation 验证）。
- `MicaController.IsSupported()` 与 `DesktopAcrylicController.IsSupported()` 均为 True；当前远程桌面会话截图仍呈纯色，无法据此判断材质视觉效果。
- Nginx 安装、启动（HTTP 200）、停止、端口修改、冲突进程识别、配置保存、日志、卸载。
- MySQL 三版本手工验证（第十三轮，使用官方 ZIP 解压目录 + 与代码相同的命令）：8.4.13 / 9.7.2 的生成配置通过 `--validate-config`（含服务运行中）、`--initialize-insecure`、虚拟盘启动、root 密码与 `root@'%'` SQL、新密码复登、`mysqladmin shutdown`；5.7.44 初始化、虚拟盘启动、`mysql_native_password` SQL、复登与关闭；三版本均未创建 Windows 服务。8.4 额外验证 LocalOnly 删除 `root@'%'`。
- 第十四轮 MySQL 9.7.4 应用级回归（Debug x64，UIA，数据根目录含中文）：在安装页填写 root 密码并选“仅本机”后安装成功，解压、初始化、临时改密全部完成；安装目录 `MyEnvHome\services\mysql\9.7.4` 内包含 `data`（24 项，含 `mysql` 系统库）、`my.ini`，`E:\data` 不存在。启动后进程为 `Z:\bin\mysqld.exe --defaults-file=Z:/my.ini --basedir=Z:/ --datadir=Z:/data --log-error=Z:/data/DESKTOP-HH3Q4C4.err`，监听 3306；`data\DESKTOP-HH3Q4C4.err` 被创建并写入启动 / InnoDB / ready for connections 等行，日志窗口标题为“查看日志 · MySQL 9.7.4”且显示日志末尾；用自带 `mysql.exe` 登录成功，`SELECT VERSION()` 为 9.7.4，账号仅有 `root@localhost`。停止后 mysqld 进程为 0、`subst` 无 `Z:` 映射；在卸载确认框中确认后安装目录与安装记录均移除，系统服务列表无新增（现存的 `mysql8` 是用户原有 `d:\server\mysql-8.0.33` 服务，与本应用无关）。9.7.4 下载缓存用 8 段 Range 并发获取，最终 zip 344,052,123 字节与源站一致。
- 第十五轮 MySQL 应用级回归（Release 单文件，UIA）：把端口依次改为 3308 / 3309 后均能按配置启动，不再出现“配置 3309、报错 3306”的错位；3308 启动 1.84s、3309 启动 1.53s。在 `my.ini` 注入 `skip-networking` 后，约 1.8s 即弹出失败提示并说明“没有开启 TCP 监听”（旧逻辑需等满 60s）；恢复配置后最终 3308 启动 3.92s、停止 3.08s，监听 `::3308`，进程与虚拟盘映射均清理干净。Debug x64 编译 0 错误（仅既有警告）。端口为 0 的专门提示分支在中间构建中实测，最终构建未再次构造该环境。
- 第十六轮：Debug x64 编译 0 错误；已确认本机 8.4.13 / 9.7.4 安装目录的 `mysqld.exe` 文件版本分别为 8.4.13.0 / 9.7.4.0，安装记录端口分别为 3309 / 3308，`auto.cnf` UUID 不同，未发现下载或初始化错版本。
- Nginx 中文路径（最终方案）：从 `MyEnv\build\MyEnvHome\services\nginx\1.30.6`（路径含中文）通过应用 UI 点击启动，进程路径正确、HTTP 8081 返回 200；点击停止后残留进程为 0，端口不可访问。另验证 `-p . -c conf/nginx.conf` 与无参数（CWD 为安装目录）均可运行。
- Java 21.0.2 安装、切换、卸载及用户环境变量精确恢复。
- 深色/浅色切换、菜单启用状态持久化。
- 关闭到托盘（进程存活、窗口隐藏）、模拟 `Ctrl+Alt+M` 恢复窗口。
- Release 单文件发布：`MyEnv\build\MyEnv.exe` 97 MB，可从中文路径启动；修正 MSBuild glob 后已排除运行时数据被打包。
- 第四轮 UI 冒烟（Debug x64，UIA + PrintWindow）：安装页标题“安装 Nginx”、副标题“选择需要安装的版本与安装来源”、安装来源卡片、官方源 / 从本地导入、官方链接 `https://nginx.org/en/download.html`、版本行 1.30.6（推荐）/ 1.28.3 均正常，无版本解释词；服务页无 Nginx 描述，存在“打开官方下载页面”链接，详情标题“Nginx 版本详情”。Debug 构建 0 错误。
- 第五轮 UI 冒烟（Debug x64，UIA）：临时写入一条 Nginx 测试安装记录后，服务页可打开独立日志窗口（960×640），标题“查看日志 · Nginx 1.30.6”，日志文件 / 显示行数 / 自动刷新 / 立即刷新齐全，能读取测试 error.log；测试后已还原安装记录并删除测试目录。
- 第六轮 Debug x64 编译 0 错误（`dotnet build`，已包含独立配置窗口 XAML 编译）；旧 `ConfigEditorDialog` 已备份到 `.trash\MyEnv\Dialogs` 并从源码删除。
- 第六轮启动冒烟：启动 Debug 构建后进程正常运行，日志显示数据根目录、config/cache/logs 均解析到 Debug 输出目录下的 `MyEnvHome`，外观应用成功，无异常记录；测试进程已结束。
- 第七轮隔离实例验证（Debug x64，独立 mutex，UIA）：①打开 nginx.conf 后无“未保存”提示；②未做修改直接切换到 mime.types，无未保存对话框；③粘贴纯文本成功、标记只出现一次，应用未崩溃；④带多余空格 / 错误缩进的配置执行格式化后变为规范缩进与单空格；⑤280 行长配置格式化前后滚动偏移均为 1547.28；⑥日志窗口向上翻看时追加日志，偏移保持 743.04，底部跟随模式能显示新行；⑦粘贴/格式化的 UIA 文本读取正常。

- 第八轮验证（Debug x64，UIA）：配置编辑器打开即高亮，保存 Toast 浮动显示且不改变布局；文件列表共 7 项，`conf/extra.conf`、`conf/fastcgi.conf` 显示警告图标与“未加载”徽标（测试用 `zz-test-unloaded.conf` 验证后已删除）；滚动条模板确认 `Grid.RowSpan=2`、垂直条高度等于 ScrollViewer 高度（编辑器 416/417.6 DIP、日志 346.4/348.8 DIP）；重命名流程 `nginx.exe → nginx-8080.exe → nginx.exe` 文件与安装记录同步，启动后任务管理器出现两个 `nginx-8080.exe` 进程，停止后清零，服务详情与按钮禁用状态正确。
- 第九轮验证（Debug x64）：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 成功、0 个错误（仅既有 MVVMTK0045 警告）。
- 第十一轮下载器隔离测试（`.tmp/download-test`，直接链接 `DownloadService.cs` + 最小桩类型，本机代理）：nginx zip 2.77 MB 分段完成且 zip 校验通过；JDK 21 204 MB 暂停（4 秒、23.4 MB）后继续完成，续传平均约 7.9 MB/s，zip 校验通过、无残留文件；不支持 Range 的服务器回退单连接、SHA256 一致；“探测返回 206 但后续 Range 返回 200”的服务器也能回退单连接、SHA256 一致。
- 第十一轮 Debug x64 构建：0 错误（仅既有 MVVMTK0045 警告）。
- 第十二轮 Debug x64 构建：`dotnet build MyEnv/MyEnv.csproj -c Debug -p:Platform=x64` 通过，0 错误（MSB3774 UniversalCRT 与既有 MVVMTK0045 警告）。已用 `reg query` 确认本机系统 `JAVA_HOME` 为 21.0.2、系统 PATH 含 `%JAVA_HOME%\bin`，与用户级 17.0.2 的冲突路径分析一致。
- 安装页崩溃修复验证（Debug x64，UIA）：打开 Nginx 安装页正常显示来源与版本；点击 1.30.6 “安装”后出现“正在下载 nginx-1.30.6.zip…”、暂停 / 取消按钮，进程保持存活，日志无 `ImageSource` 异常；测试下载已取消并清理 `cache/nginx` 测试残留。

未实测 / 待补充：
- 第二十轮需人工确认：各页面错误 / 警告是否都以浮动提示出现并自动消失；选择非空目录时的报错是否不再跳到设置顶部；在所选目录下是否正确创建并使用 `MyEnvHome`；下载页暂停 / 继续、取消 / 移除、失败后重新下载；root 密码“仅保存记录”后重新打开是否读到新记录、“同步修改数据库密码”在服务停止时是否自动启停；安装完成后当前页（含概览）是否自动刷新。
- 第三轮改动（设置即时生效、材质切换、单实例唤醒、侧栏双向联动、RichEditBox 高亮、托盘菜单高 DPI）目前仅完成 Debug x64 编译（0 错误）；测试时用户桌面上已有两个旧版本 MyEnv 实例在运行，为避免干扰其窗口和共享配置，未启动新构建做 UI 实测。
- 托盘 `SecondWindow` 菜单的实际鼠标点击与视觉效果（启动无错误且编译通过，但当前会话未做托盘菜单自动化点击）。
- 托盘右键菜单在高 DPI 下的实际尺寸：根因已按上游修复升级到 2.5.0-beta.3，并加最小宽度，仍需在 125% / 150% 缩放下人工确认。
- 窗口材质的视觉效果：远程/虚拟显示环境下系统回退为纯色，需在普通本地桌面确认 Mica/Acrylic，以及“切换材质立即重绘”是否生效。
- 数据根目录切换的文件夹选择器在锁屏自动化环境下无法弹出（代码路径已实现）。
- 新帮助图标（`help-64.png`）在浅色/深色主题与高 DPI 下的实际观感尚未人工确认。
- 旧 `config` 目录迁移后保留为备份，尚未实现自动清理。
- 第六轮的独立配置窗口、include 扫描（相对/绝对/通配符/嵌套）、新建/删除文件、格式化、保存并重载、未保存提示：第七轮已用隔离实例验证了打开/切换文件、格式化、粘贴和滚动保持；`nginx -t` / `-s reload` 保存链路仍需用真实 Nginx 安装目录做端到端实测。
- 粘贴崩溃在第七轮隔离实例中未复现（原崩溃来自用户桌面的 `WinUIEdit.dll` 原生 AV，无 dump）；纯文本粘贴与减少同步工作量属于针对性加固，仍需用户在日常粘贴大段配置时观察是否还会退出。
- 单一数据根目录切换的完整流程（包含服务运行拦截、同盘移动、跨盘复制、Java 重新激活）尚未做 UI 端到端实测；代码已编译通过。
- 本地导入的“检测版本 + 复制/直接使用”两种模式尚未在正常桌面用真实目录做端到端实测。
- 第九轮改动需人工确认：选择 / 复制的手感、`Ctrl + Z` 连续撤销与选区恢复、`Ctrl + D` 在行首/行尾/选中多行时的行为、退出时停服（含托盘退出与关闭行为为“退出”）、最小化到托盘不停服、保存后“未加载”徽标是否立即消失。
- 第十轮改动需人工确认：安装 Java 后离开页面再进入是否仍在下载 / 自动安装完成；同时安装同一组件多个版本是否互不干扰；暂停任务重新进入页面是否显示“继续下载”；Java 三个来源的下载直链是否可用（Microsoft / Adoptium 需在可访问 GitHub 与 aka.ms 的网络下验证）；`Ctrl + Z` / `Ctrl + Shift + Z` 是否生效、选中文字不再出现富文本工具栏、文件列表圆点是否正确显示与消失、切换文件后草稿是否保留、关闭时批量保存 / 放弃是否正确。
- 第十一轮下载提速需在应用内人工确认：安装 Java 21 的实际速度、暂停后关闭应用再继续能否续传、完成 / 取消后缓存目录是否无 `.part.json` 残留；不同网络与代理环境下收益会不同（隔离测试已覆盖逻辑正确性，但未走完整安装流程）。
- 第十二轮需人工确认：切换 Java 时 UAC 授权后 `cmd` 的 `java -version` 是否立即变化（新开终端）、取消 UAC 时用户变量是否保持不变、卸载已同步版本后系统 `JAVA_HOME` 是否恢复；配置编辑器连续输入后按一次 `Ctrl+Z` 是否只撤销这一组、`Ctrl+Shift+Z` / `Ctrl+Y` 重做、切换文件与删除文件时圆点是否不再闪烁、拖选文本是否明显顺畅。
- MySQL 应用内流程：9.7.4 已在中文数据根目录完成安装、启动、客户端登录、停止、卸载（第十四轮）；8.4.13 / 5.7.44 的 UI 安装、配置编辑器“保存并重启”、修改 root 密码仍待人工验证。本地导入已有 `data`、AnyHost 范围、端口冲突等分支也需覆盖。
- 第十五轮需人工确认：删除 / 重命名 `settings.json` 后首次启动，服务菜单与设置页是否正确默认勾选 Nginx、MySQL、Java；已有配置文件升级后应保持原菜单不变。MySQL 端口不一致、`skip-networking`、致命错误等失败分支中，最终构建只复测了 `skip-networking` 对应提示的中间版本，其他分支建议在真实故障时观察。
- 第十六轮需人工确认：MySQL 设置切换版本 / 离开页面 / 关闭应用后能否原样恢复；留空密码时的生成密码弹窗、复制与取消流程；端口留空自动分配、端口冲突取消安装；下载或本地导入版本不符时是否正确取消；服务页“程序文件版本”“初始化服务器版本”和连接命令；模块化重构后 Nginx / MySQL / Java 的安装、启停、卸载回归。
- 第十七轮需人工确认：中文数据根目录下点击 MySQL 安装是否出现路径对话框，三种选择是否都按预期执行（尤其“迁移整个 MyEnvHome”成功 / 因服务运行被拒绝、迁移后继续安装）；自定义安装目录安装后的启动 / 卸载删除；每次安装弹出的按版本设置对话框、切换版本后草稿恢复；暂停中的版本安装按钮不可点击。
- 第十八轮需人工确认：单卡片安装页在窄窗口 / 高 DPI 下来源下拉框与版本行是否对齐；MySQL 行内“设置”保存后摘要是否立即更新、已安装 / 下载中 / 暂停中是否正确禁用；已保存设置时点击安装是否不再弹窗、端口被占用时是否弹出带警示的对话框；带 BOM 的 `my.ini` 能否在启动时被自动修正并成功启动。

## 待办事项

- 可选：下载中心保留已完成 / 已取消任务的历史记录（当前只展示运行中、已暂停和失败的任务，完成的任务由安装记录体现）。
- 防火墙提示不处理：用户明确选择保持现状。触发原因已定位（端口检测在通配地址 Listen、Nginx 默认监听 0.0.0.0），属于 Windows 正常入站询问；本机访问不受影响。以后若需消除，优先改为仅监听 127.0.0.1，避免引入 UAC 和易失效的防火墙规则。
- 实现 Redis 服务管理（安装、启动/停止、配置、日志、卸载）。
- 实现 Python、Rust 多版本环境管理。
- 下载校验：为每个版本提供 SHA256 并校验下载文件。
- 可选：多源测速 / 自动切换（方案 C）。分段下载已能跑满可用带宽，测速会增加启动延迟，暂不实施。
- 可选：BITS 后台传输（方案 D）。受组策略限制、COM 互操作复杂，暂不推荐。
- 在普通本地桌面完整人工验证第三轮改动：设置即时生效、材质切换重绘、单实例唤醒、侧栏联动、配置高亮、托盘菜单在高 DPI 下的尺寸。
- 托盘图标在深浅色主题下的适配与高 DPI 检查。
- 可选：迁移成功后清理旧 `config` 备份目录。
- 可选：开机自启、服务自动启动、代码签名、自动更新。
- 可选：将 ViewModel 的 `[ObservableProperty]` 字段改为 partial property，消除 MVVMTK0045 AOT 警告。

## 关键决策

- 免安装单文件发布，不写系统级环境；牺牲体积换零依赖分发。
- 托盘菜单必须绑定 Command；这是 H.NotifyIcon PopupMenu 模式的实现约束。PopupMenu 还会把 XAML 菜单转换成旧式 Win32 菜单，无法呈现 Win11 样式；现在固定使用 `SecondWindow` 模式，XAML MenuFlyout 由第二个透明窗口承载，样式与普通 WinUI 菜单一致。
- 构建 / 清理脚本放在仓库根目录，直接以 `%~dp0` 作为仓库根；发布 `MyEnv\MyEnv.csproj` 到根目录 `build\`；`clean.bat` 只删除编译产物，故意保留 `build/MyEnvHome`，避免清理时误删用户已安装的服务、语言和配置。
- 数据只保留一个“数据根目录”，默认 exe 同级 `MyEnvHome`，五个子目录固定派生，方便整体备份和迁移；指针文件固定在默认 `MyEnvHome\data-root.json`，避免“配置里记录配置位置”的循环依赖。切换根目录时整棵目录树一起迁移，不允许只搬其中一部分，避免安装记录与文件分离。
- 旧布局迁移采用“临时目录 + 最后整体改名”：安装目录用 Directory.Move 并重试，JSON 复制并改写路径，缓存/日志尽力迁移；核心目录失败即回滚，不做破坏性删除。完成判断以 `MyEnvHome\config`/配置指针为准，保证失败后仍可重试。
- 成功提示用窗口内顶层浮动 Toast（ElementUI Message 风格），没有采用系统通知，原因是无需注册 AppNotification、样式统一且不受通知权限/勿扰模式影响。
- 托盘菜单项必须绑定 Command，不能依赖 Click；这是 H.NotifyIcon PopupMenu 模式的实现约束。
- Java 环境切换默认只改用户级变量；当系统 PATH 通过 `%JAVA_HOME%` 抢占时，才提权同步系统 `JAVA_HOME`（用户明确选择此方案）。同步前备份原值、卸载时恢复，并保证“UAC 取消即整次切换失败”，避免半完成状态。系统 PATH 写死其他 Java 路径时不强行修改，只返回警告让用户自行处理。
- 不做系统服务注册，Nginx 作为普通进程启动/停止；停止时按安装目录匹配进程，避免误杀其他 nginx。
- MySQL 同样不注册 SCM，数据 / 配置 / 日志 / DPAPI 凭据全部放在安装目录内：删除安装目录即可零残留。root 密码用 DPAPI（当前用户）加密保存，用于 `mysqladmin` 正常关闭和界面改密；本地导入的已有实例若读不到凭据，改密时要求用户填写当前密码。
- MySQL 连接范围只提供“仅本机”和“任意主机”两个固定分支：LocalOnly 会删除 `root@'%'`，AnyHost 会创建 / 更新并授权 `root@'%'`；不接受来自界面的任意 SQL。这样切换范围是真的收回权限，而不只是改显示。
- MySQL 8.4 / 9.7 需要纯 ASCII 安装路径，不再使用临时盘符映射：安装前提示用户更换安装目录或迁移 MyEnvHome，也允许用户坚持用当前目录（不阻断），启动 / 初始化再次校验并给出明确错误。与盘符映射相关的创建、识别、清理代码已全部删除，用户明确拒绝该方案，理由是任务管理器、日志和资源管理器里出现莫名其妙的盘符，体验极差。
- 所有 MyEnv 安装的软件及运行产出默认位于数据根目录（默认 `MyEnvHome`）内：服务在 `services/`、语言在 `languages/`，MySQL 的 data / my.ini / 日志 / 凭据都在对应安装目录。用户也可以为单个服务选择数据根目录之外的自定义安装目录；该目录由 MyEnv 独占管理（`IsCustomInstallPath`），卸载时可删除，并且不得与数据根目录互相包含。任何“默认路径”把文件写到盘符根目录、系统目录或用户目录的实现都视为缺陷，必须修掉而不是让用户手动清理。
- 每个 MySQL 版本单独生成 `my.ini`，而不是沿用官方包（官方 ZIP 不带配置）：5.7 用 `mysql_native_password` + `utf8mb4_unicode_ci`；8.x 用默认 `caching_sha2_password` + `utf8mb4_0900_ai_ci` 并写入 `mysqlx=0`；文件固定 ASCII、UTF-8 无 BOM、CRLF。
- 首次默认菜单由组件清单的 `IsAvailable` 派生，不再手写 Id 列表：以后支持 Redis / Python / Rust 时，只要把清单标记为可用，新用户默认菜单就会自动包含它们。已有 `settings.json` 不迁移，避免覆盖用户自己关掉的菜单。
- MySQL 配置文件解析统一采用“逐行读取 + 按 MySQL 语义取最后一次出现的选项”，不再用带 `$` 锚点的正则匹配整份配置：CRLF、注释、重复段都可能让正则误判。改端口必须以文件里实际生效的值为准。
- MySQL 启动是否成功以错误日志为准、TCP 探测为辅：日志里的 `ready for connections` 能同时给出实际端口，端口一致才算成功；TCP 能连上只作为兜底。快速失败必须在“日志持续有新增”时不触发，避免把 InnoDB 崩溃恢复这类正常慢启动误判为卡死。
- 配置编辑器抽象出 `IConfigService`：Nginx 继续多文件 + `nginx -t` + 重载；MySQL 只有 `my.ini`，没有 include / “未加载”概念，按钮改为“保存并重启”。配置保存后 8.x 先 `--validate-config`，失败自动还原。
- MySQL 只保留官方 CDN 一个下载源：8.4.13 / 9.7.4 用 GA 地址，5.7.44 用官方 archives；没有找到可信、稳定的第三方 Windows 二进制源，等待用户决定是否补充。
- Nginx 中文路径用“安装目录作为工作目录 + 相对 `-p .`/`-c conf/nginx.conf`”解决，不要求用户把工具放到英文路径。早期曾用目录联接，已废弃：限制只存在于中文绝对 `-p` 参数，而不是目录本身；仅保留卸载时清理旧联接。
- Git 仓库曾按方案 A 把根目录设在 `MyEnv` 内部，避免 `素材`、`AGENTS.md`、`.tmp` 等无关内容进入版本库；现已改为以工作区 `my-env-workspace` 为仓库根，源码移入 `MyEnv/`，无关内容通过 `.gitignore` 排除。`.gitignore` 不写 `services/`、`languages/`，防止 Windows 大小写不敏感匹配误伤源码 `Services/`。
- 下载缓存按 URL 哈希区分，避免不同下载源错误续传。
- 托盘图标使用嵌入资源，保证单文件发布后仍可用。
- 设置项分两类处理：选项（下拉框、勾选、排序、目录）在选择后立即写入并应用；文本输入（应用名称、快捷键）必须点“应用”确认。这样既满足实时生效，又避免输入过程中频繁写盘。
- 单实例采用“命名互斥量 + Ready 事件 + 广播注册消息”：第二个进程不初始化 `AppHost`，只等待已运行实例就绪后广播消息，避免两个进程同时读写 `settings.json`。所有窗口消息统一交给 `WindowMessageRouter`，只安装一次 WndProc 钩子。
- 语法高亮采用策略模式：每种配置格式实现 `IConfigSyntaxHighlighter`，规则只声明“正则 + 语义类型”，颜色由 `ConfigSyntaxPalette` 按明暗主题解析；规则按声明顺序先命中优先，新增格式只需加策略并在注册表映射组件 Id。
- 托盘菜单继续使用 `SecondWindow`（WinUI 原生菜单），高 DPI 修复依赖 H.NotifyIcon 2.5.0-beta.3；同时给托盘 `MenuFlyoutPresenter` 固定 180 最小宽度作为兜底。
- 提示信息收敛：常驻的说明文字改为 `HintIcon` 悬停提示；动态状态（端口可否修改、下载进度、错误信息）仍保持可见，避免把必要反馈藏进 tooltip。第四轮进一步只保留配置目录、服务安装目录、语言安装目录三处，重复或界面已能表达的提示直接删除。
- 本地导入采用“校验 → 目标父目录 staging → 递归复制 → 整体改名”的流程，不移动、不修改源目录；拒绝源目录等于目标或目标位于源内部，避免无限递归复制。导入完成后与官方源一样分配端口（服务）、写入安装记录。
- 删除自定义下载源而不是隐藏：自定义源需要用户提供 ZIP 直链，校验弱、失败面大；本地导入把“已有安装包”这一真实需求交给用户自己解压，工具只做结构校验和复制。
- 问号提示不使用系统默认悬停延迟：WinUI 3 没有直接调整 `ToolTipService` 显示延迟的 API，改为在 `HintIcon` 内自行控制 `ToolTip.IsOpen`，指针进入/键盘聚焦即显示，换取更快的响应。
- 日志查看器、配置编辑器改为独立窗口而不是可拖动 ContentDialog：WinUI 3 的 ContentDialog 由窗口内 Popup 承载、没有独立 HWND，无法移动；独立 `Window` 天然支持标题栏拖动和边缘调整大小，也允许用户一边看日志/改配置一边操作主窗口。配置编辑器还因此解决了 ContentDialog 内 RichEditBox 向下滚动自动回弹的问题。
- 配置发现按服务实现 `IConfigFileDiscovery`：Nginx 从主配置的 `include` 出发递归收集；相对路径以主配置所在目录为基准（与 nginx 的 `conf_prefix` 一致），支持绝对路径、`*`/`?` 通配符和多级 include。以后 MySQL/Redis 只需新增策略并注册组件 Id。
- 配置格式化按服务实现 `IConfigFormatter`：Nginx 按花括号层级重排行首缩进，并把指令之间的连续空白压缩成一个空格、压缩连续空行；引号内容、`#` 注释和指令顺序保持原样，注释和字符串里的花括号不参与层级；未知格式使用纯文本策略原样返回，避免改坏配置。
- 本地导入的“直接使用原目录”模式不复制任何文件，安装记录用 `IsInPlace` 标记；卸载只移除记录，避免删除用户自己的安装。服务模式仍会分配端口并写入原目录的配置，导入确认框会明确说明这一副作用。
- 多实例区分采用“重命名主程序”而不是给进程写自定义显示名：Windows 的任务管理器直接显示 exe 文件名，没有逐进程设置显示名的公开 API；调研确认 Nginx 在 Windows 上创建 worker 时通过 `GetModuleFileName(NULL)` 获取自身路径，`-s stop/quit/reload` 只依赖 `logs/nginx.pid` 与 `Global\ngx_<sig>_<pid>` 命名事件，因此重命名主程序安全，且改名后重新启动即可生效。改名只动主程序文件，不改配置、日志和 PID。
- 配置编辑器的提示采用窗口内浮动 `ToastHost`，不再使用占位的底部 `InfoBar`；成功类提示（尤其格式化）不保留常驻提示，避免提示本身改变编辑区高度或吸引注意力。
- 未加载配置文件只扫描 include 解析出的建议目录（主配置同目录及其引用目录），非递归、限制数量、只认 `.conf`，用记录上的 `IsLoaded` 区分；不递归扫描整个安装目录，避免把日志目录或无关文件误当配置。
- 滚动条修复采用“自定义 ScrollViewer 模板 + 代码显式赋值”，而不是窗口级隐式样式：`TextBox`/`RichEditBox` 模板内部的 ScrollViewer 不保证命中窗口资源里的隐式样式，显式设置才能确保两个窗口生效；模板必须保留 `ScrollingIndicatorStates`，否则覆盖式滚动条不显示。
- 下载提速按用户选择采用 A + B + E：分段多连接（突破单连接限速）+ 缓冲区 / HTTP 调优 + 停滞重连。不做 C（多源测速 / 自动切换）：分段下载已经能跑满带宽，测速会额外增加启动延迟；不做 D（BITS）：COM 互操作复杂、受组策略限制、暂停语义与现有任务模型不一致。
- 分段下载采用“探测 → 预分配单文件 → 按偏移并发写入”：先用 `Range: bytes=0-0` 确认服务器支持 Range 并取得总长 / ETag；`.part` 预分配到完整长度，各分段用 `RandomAccess.WriteAsync` 写自己的偏移。相比“每段一个临时文件再合并”，不需要第二次读写、不占双份磁盘，也能直接续传。
- 分段是否可用以服务器实际响应为准，而不是只看 `Accept-Ranges`：真正发 Range 请求后若返回 200 / 416 / `Content-Range` 不符，就判定断点失效，清空重来一次再回退单连接。`If-Range` 只使用强 ETag 或 Last-Modified，避免把不同版本的文件拼接成损坏的安装包。
- 安装任务由 `InstallJobManager` 统一持有，页面只做“订阅显示”：Frame 导航默认不缓存页面，状态放在页面里必然随页面销毁；后台任务也不能在 `OnNavigatedFrom` 里取消。任务按“组件 + 版本”做 key，允许并发；每个任务的 `Generation` 用来丢弃暂停 / 取消后上一轮排队的旧进度回调。
- 下载源按“来源”建模而不是把版本平铺在组件上：每个 `DownloadSource` 有自己的版本列表，`ComponentDefinition.Versions` 只是 UI 用的去重合集；“官方源”只表示软件官网（如 nginx.org / jdk.java.net），厂商构建和 GitHub 仓库单独标注，切换来源不会改变已开始任务的下载地址（暂停续传始终使用任务创建时的来源）。
- 配置编辑器采用“每文件草稿 + 关闭时统一保存”：切换文件只把当前文本、光标、撤销 / 重做栈写回 `FileEditState`，不弹保存框；关闭窗口时列出所有脏文件批量保存，避免用户在多文件间切换时被反复打断。刷新文件列表前必须先 `CaptureCurrentFileState`，否则重建列表会丢失当前草稿。
- 撤销 / 重做使用自定义快照而不是 RichEditBox 原生栈：原生撤销会记录语法着色的格式修改；`UndoLimit = 0` 后仍必须在 `PreviewKeyDown` 拦截，因为控件内部会先消费 `Ctrl + Z`。`SelectionFlyout` 的默认值就是带粗体 / 斜体 / 下划线的 `TextCommandBarFlyout`，设为 `null` 才会消失。
- 撤销模型采用“编辑前快照 + 按编辑分组合并”，而不是“每次提交当前状态”：组内连续输入只记录一次编辑前内容，撤销一次就回到整组之前，和记事本等编辑器的直觉一致；分组边界取输入停顿、换行、点击、粘贴等自然操作点。`FileEditState` 同时持有文本、保存基准、光标、撤销 / 重做栈，切换文件只换引用，不拷贝历史。
- 配置编辑器的未保存状态只由“实际文本与保存基准的差异”决定，不在 `TextChanged` 里乐观置脏；所有文本变更先经过低优先级 `SynchronizeEditorText` 合并，程序化 `SetText` 同步更新草稿，避免加载 / 撤销时圆点闪一下。文件列表刷新采用就地合并而不是 `Clear()`，避免重建容器导致视觉闪烁和选中项丢失。
- 选择文本是高频操作，`SelectionChanged` 只更新光标位置和“正在选择”标记，不读取全文；语法着色由 `_isHighlightPending` 控制，只有内容真正变化才排队。此前每次选择变化都 `GetText` + 重排格式，是拖选卡顿的主要来源。
- 提示统一为窗口顶部浮动 Toast，而不是页面内 InfoBar：错误也必须自动消失且不改变页面布局。页面内 InfoBar 出现时会挤动内容，配合滚动定位会让用户正在看的位置跳走。需要用户明确确认或填写的操作仍用 ContentDialog，其余全部走浮动提示。
- 数据根目录选择采用“所选目录下的固定 `MyEnvHome`”，而不是直接使用所选目录：用户可以选任意已有文件夹存放，不必先清空；MyEnv 数据与用户文件天然隔离，只有 `MyEnvHome` 自身非空时才拒绝。
- 下载中心不做任务历史：完成的安装已经体现在服务 / 语言页，保留历史需要额外的持久化和清理策略；下载页只回答“现在有哪些任务在运行、暂停或失败”。导航徽标只在存在运行中或暂停任务时显示。
- root 密码拆成“仅保存记录 / 同步修改数据库密码”两个动作：用户可能已经用其他工具改过密码，程序无法验证旧密码，也不应强制连接数据库；仅保存记录只更新本地 DPAPI 凭据，返回文案明确说明数据库未被修改。
- 自动刷新采用“主窗口统一订阅 + `IRefreshablePage` 当前页”而不是各页面自行订阅：仓库与安装任务事件只订阅一次，后台页面不重复读盘，也不会出现多个页面同时刷新。

- MySQL 初始化设置采用“单文件 + 按版本记录”的草稿，而不是每个版本一个文件：目前只有端口、连接范围、密码三项，单文件便于一次原子写入；密码只存 DPAPI 加密后的 Base64，解密失败按无密码处理，绝不退回明文。第十七轮起不再记录全局“上次选择的版本”，每次安装直接读取被点击版本的草稿。
- MySQL 初始化设置改为“每次安装弹窗 + 每版本草稿”，而不是安装页常驻共享表单：共享表单在同时下载多个版本时容易把 A 版本的输入带到 B 版本。现在点击安装按钮即按版本读取草稿并弹窗，确认后的选项被安装任务捕获，之后再改其他版本不会影响已开始的任务。已有 data 的导入只确认端口，密码 / 范围原样保留在草稿中。
- MySQL 初始化设置全部可选：端口留空交给端口分配器；密码留空时生成 16 位加密随机密码并强制弹窗确认（先复制到剪贴板），而不是使用空密码或固定默认密码。空密码会让数据库毫无保护，固定默认密码则等于公开凭据；确认密码不一致时拒绝安装，避免用户以为设置成功却记错密码。
- 安装页采用“单卡片 + 行内来源下拉框”，而不是“来源列表卡片 + 版本卡片”两张：来源只是版本的筛选条件，拆成两张卡会出现两个标题、同一信息重复出现，用户还要在视觉上自己建立“当前来源决定哪些版本可装”的联系。下拉框平时只占一行，图标与来源站点仍保留在条目里。
- MySQL 设置入口放在版本行内、安装时优先复用已保存设置：这样“哪些版本装过、用什么端口、密码有没有保存”直接可见，不需要每次安装都重填一遍。只有从未配置或保存的端口被占用时才弹窗，避免把确认变成机械点击；任务创建时捕获选项，之后修改其他版本不会影响已开始的任务。
- MySQL 初始化设置弹窗保持 `ContentDialog` 居中显示，不改成可拖动窗口：ContentDialog 没有独立 HWND，居中与模态是 WinUI 的设计；设置项只有端口、密码、范围三项，不需要边看主界面边填。需要可拖动的长文本编辑才使用独立 `Window`（配置编辑器、日志查看器）。
- 配置文件的编码在读取时统一归一化，而不是只在生成时保证：菜单配置由程序生成（UTF-8 无 BOM），但用户可能用记事本 / VS Code 另存成带 BOM 或 UTF-16，MySQL 会直接拒绝启动。读取入口统一去 BOM 并重写为 UTF-8 无 BOM，既修复历史文件，也保证后续写入始终合法。
- 配置校验提前到初始化之前：`--validate-config` 对不存在的 data 也能执行，先校验可以避免初始化到一半失败、留下需要清理的 `data`；不支持该命令的 5.7 跳过，交给初始化自身报错。
- 版本正确性采用“文件版本 + 服务器版本”双校验：下载 / 解压 / 本地导入后读取程序文件版本，与请求版本不一致立即取消；MySQL 初始化设置密码后执行 `SELECT VERSION()`，与安装记录不一致时清理本次生成的 `data`。只信安装记录或只信压缩包名都不足以避免“记录 9.7.4、实际 8.4.13”。
- 模块与策略的边界：`ServiceManager` / `LanguageManager` 只负责跨组件通用流程（下载、端口、版本核对、任务进度），组件差异放进 `IServiceModule` / `ILanguageModule`；MySQL 各主版本的配置、认证插件与校验差异放进 `IMySqlVersionPolicy`。按组件 Id 注册，避免在通用编排里堆 `if (component == ...)`。
- MySQL 本地版本检测读取 PE 版本资源，而不是执行 `mysqld --version`：中文路径下 MySQL 会截断非 ASCII 的 argv[0]，`--version` 可能丢失并退化成启动服务器；读文件资源既无进程副作用，也不依赖任何路径改写。Nginx `exe` 没有版本资源，仍执行 `nginx -v`。
- 多实例连接歧义交给界面显式表达：服务页同时显示程序文件版本、初始化服务器版本、监听端口与带 `-P` 的完整连接命令，并提示省略端口可能连到本机另一个实例。与其猜测用户“查错库”，不如把区分实例所需的信息直接放在详情里。

## 踩过的坑

- 页面内 `InfoBar` 与 `ScrollViewer.ChangeView` 组合会让“报错”表现成“整页跳到顶部”；把提示移到窗口顶层浮层后，滚动位置完全不受影响，也能自动消失。
- 本 SDK 版本（Windows App SDK 2.3.9 的 WinUI 包）里 `InfoBadge` 没有 `Severity` / `InfoBadgeSeverity`，导航徽标只能设置 `Value`；写 `Severity` 会报 CS0117 / CS0103。
- XAML 类型信息生成器会为 `x:Bind` 用到的公开属性类型生成构造代码：`DownloadTaskItem.Job` 为 public 时，编译器尝试创建带 required 成员的 `InstallJob`，在 `XamlTypeInfo.g.cs` 报 CS9035。只供代码使用的属性必须标为 `internal`（同程序集内仍可访问）。
- 数据根目录的“非空”判断必须忽略 `data-root.json` 指针文件，否则默认 `MyEnvHome` 因为记录了自定义位置而永远无法切回。

- MySQL 的 Y/Z 虚拟盘符映射曾被当作解决中文路径的“透明方案”，但用户资源管理器里会突然多出盘符、任务管理器显示 `Z:\bin\mysqld.exe`，用户无法理解其来源，体验极差。已彻底移除，包括创建、识别与清理旧映射的全部代码：改为安装前明确提示路径问题，让用户选择安装目录或迁移 MyEnvHome，也允许用户坚持安装。
- H.NotifyIcon 默认 `ContextMenuMode.PopupMenu` 只执行 `MenuFlyoutItem.Command`，不会触发 `Click`；托盘菜单写 `Click +=` 看起来正常但永远不执行。必须绑定 `RelayCommand`，并切回 UI 线程操作窗口。该模式还会把菜单转换成旧式 Win32 样式；需要 Win11 观感时必须改用 `ContextMenuMode.SecondWindow`（第二透明窗口承载 XAML MenuFlyout）。
- 迁移时先 `Directory.CreateDirectory` 了目标子目录，导致 `Directory.Move` 因“目标已存在”失败；改为先移动、再补齐缺失的空目录。
- 不能用“`MyEnvHome` 是否存在”判断迁移是否完成：迁移失败后应用仍会创建 `cache/logs`，导致下次启动误以为已迁移。改为检查 `MyEnvHome\config` 或配置指针，并支持向已存在的 `MyEnvHome` 合并提交。
- 迁移过程中 `JsonFile.Load` 读取损坏 JSON 时会调用 `AppLog`，默认日志路径会提前创建 `MyEnvHome`，最终 `Directory.Move` 因目标存在而失败。迁移改用不写 AppLog 的静默读取，损坏文件备份到旧目录。
- 服务/语言目录移动失败曾被静默忽略，结果迁移“成功”但部分数据留在旧布局。现在核心目录必须移动成功，否则抛错回滚；目录重命名可能被杀毒软件短暂占用，加入重试。
- Mica/Acrylic 在远程桌面、虚拟机或部分显卡驱动下即使 `IsSupported()` 返回 true，视觉上也可能回退为纯色；不要用截图判断 API 是否生效，设置页已显示支持状态。
- Windows Nginx 中文路径曾被误判为“完全不支持”：真实限制是把中文绝对路径传给 `-p` 参数，会报 `1113: No mapping for the Unicode character exists...`。实测把安装目录设为工作目录、只传相对 `-p .`/`-c conf/nginx.conf`（或无参数）时，中文目录下启动、停止、`nginx -t`、HTTP 访问全部正常。不要再实现 junction 方案。
- 单文件发布体积异常：`build\MyEnvHome` 位于项目目录内时，MSBuild 默认 `None` glob 会扫描到运行时数据（含 600 MB 级 JDK），发布出的 exe 从 97 MB 变成 570 MB。解决：在 csproj 中加入 `<DefaultItemExcludes>$(DefaultItemExcludes);build\**</DefaultItemExcludes>`。
- 旧 build 数据整体移动后，settings 与安装记录里保存的是绝对路径，会指向旧位置。测试数据需同步改写；正式使用中移动整个发布目录后，也应在设置里重新选择目录或重新安装。
- 端口占用漏判：Windows 允许 `0.0.0.0` 与已监听 `127.0.0.1` 同时 Bind，从而造成误判。解决：Bind 前先查系统监听表。
- WinUI TextBox 换行只保留 `\r`：Nginx 的 `#` 注释以 `\n` 结束，导致注释吞掉后续配置。解决：保存前统一转 CRLF。
- `RichEditBox.Document.GetText` 返回的文本用单个 `\r` 表示换行，且末尾总附加一个段落标记。处理方式：先 `\r\n`→`\n`、`\r`→`\n`，再只去掉最后一个 `\n`；否则保存会多出空行，按字符索引着色也会错位。`SetText` 前同样统一成 `\n`，保证一个换行只占一个字符。
- 语法高亮时必须先把全文恢复成默认前景色再应用规则，否则删掉关键字后旧颜色会残留；规则要按“先命中优先”跳过已着色区间，否则注释和字符串里的关键字会被二次着色。
- 设置页初始化下拉框时会触发 `SelectionChanged`，如果不加 `_isLoading` 守卫，打开页面就会把默认值写回配置；滚动联动如果不做防抖和“程序滚动抑制”，点击侧栏后选中项会在动画中途跳回别的分类。
- 多个功能都要子类化主窗口 WndProc（全局快捷键、单实例唤醒）时，不能各自调用 `SetWindowLongPtr`，否则后安装的钩子会覆盖前一个。必须共用 `WindowMessageRouter`，由它统一分发消息。
- H.NotifyIcon 2.4.1 的 `SecondWindow` 托盘菜单在高 DPI 下会用 `RasterizationScale=1.0` 测量第二窗口，窗口按 DIP 而非物理像素创建，表现为菜单偶尔变窄、文字显示不全并出现滚动条。2.5.0-beta.3 已改用 `XamlRoot.RasterizationScale` 修复；不要降回 2.4.1。
- 自动化测试中在 ContentDialog 打开时再次 Invoke 底层按钮会触发 “Only a single ContentDialog can be open at any time” 异常；正常用户操作被模态层阻挡，不是产品缺陷，但测试时需按对话框按钮位置确认。
- 全局快捷键显示拼接少空格，用户会误读组合键；已修复。
- 构建输出路径差异：带 `-p:Platform=x64` 时输出到 `bin\x64\Debug`，普通 `dotnet build` 输出到 `bin\Debug`；测试数据只存在于对应路径。`build.bat` 固定带 `-p:Platform=x64`，并用 `-o` 指定发布目录，不受中间输出路径影响。
- 全新克隆验证方式：用 tar 复制出不含 `bin/obj/build/.vs` 的干净目录（robocopy 在 Git Bash 下会被路径转换干扰），再执行构建脚本，确认还原、XAML 编译和单文件发布全部成功（旧结构下执行的是 `scripts\build.bat`，该脚本现已移到仓库根目录）。
- 配置目录选择器在锁屏/RDP 会话中无法弹出，自动化只能验证代码路径，需在正常桌面会话人工验证。
- 从官网下载的 Nginx/Java 压缩包解压后通常多一层版本目录（如 `nginx-1.30.6\`、`jdk-21.0.2\`）。本地导入必须选择包含可执行文件的根目录，而不是外层解压目录；界面已用“目录规范”提示说明，校验失败也会清空选择，避免复制出多一层目录导致启动失败。
- 本地导入不能用 `Directory.Move` 直接把源目录移入目标（会破坏用户原文件），也不能在目标已存在时复制；实现上先创建目标父目录下的 `.import-<随机名>` staging，复制完成后再 `Directory.Move`，失败时清理 staging。
- 测试清理：已删除 Debug 构建目录中的测试 Nginx 安装、约 195 MB 下载缓存、测试日志，清空 `installed-services.json`，并移除 `%LOCALAPPDATA%\MyEnv` 下的测试联接；项目根目录的截图和 UIA 文本已移入 `.trash`。当前 `build\` 保留 Nginx/Java 测试数据（位于 `build\MyEnvHome`）；该目录已被 `.gitignore` 排除。
- “默认版本 1.0.0”误判：语言页 / 服务页各出现的 1.0.0 是 2026-10-19 迁移测试写入的 `svc-test` / `lang-test` 记录，不是代码默认值。排查安装记录时要同时检查当前配置目录（通常是 `MyEnvHome/config`）和旧布局备份 `<exe目录>/config`；只清一处会在回退到旧目录时再次出现。
- 日志窗口拖拽自测：`SetForegroundWindow` 在受限会话中会失败，`mouse_event` 模拟拖动对主窗口同样无效，不能用“窗口没移动”判断标题栏实现有问题；应以 UIA 中是否存在 `AppWindow Custom Title Bar` 和人工操作为准。
- WinUI 3 的 `Window` 不是 `FrameworkElement`：在 Window 的 XAML 里，DataTemplate 使用 `{x:Bind ..., Converter={StaticResource ...}}` 会让生成的代码调用 `SetConverterLookupRoot(this)`，编译报“无法从 Window 转换为 FrameworkElement”。解决：不要在该 DataTemplate 里用转换器，改为在视图模型上直接暴露 `Visibility` 属性（`ConfigFileItem.MainBadgeVisibility`）。
- Nginx 相对 include 路径的基准是**主配置文件所在目录**（源码里的 `conf_prefix`），不是 `-p` 指定的安装目录前缀。因此 `conf/nginx.conf` 中的 `include ../config/*.conf;` 解析到安装目录下的 `config`，`include mime.types;` 解析到 `conf/mime.types`。配置发现固定以主配置目录为基准，并递归处理子配置。
- 配置编辑器的“已修改”判断不能直接比较文件原文和 `RichEditBox.Document.GetText`：后者末尾总会附加一个段落标记，读取时会去掉，导致以换行结尾的文件一打开就显示“未保存”。第七轮改为：`SetText` 后立刻从控件读回文本作为基准（`_baselineText`），之后只和这个基准比较；不要再拿磁盘原文当基准。
- 配置编辑器“只改行首缩进”的格式化在已经大致对齐的文件上几乎看不出变化，用户会以为格式化失效。第七轮补充了行内空白规范化和连续空行压缩，才让“格式化”在常见粘贴内容上有可见效果。
- `AppWindow.Closing` 里弹未保存确认框时，必须在弹框前就把 `args.Cancel = true`；如果等对话框结果再设置，关闭事件已经放行，窗口会直接关掉。另需用 `_isUnsavedDialogOpen` 防止关闭事件重复触发时弹出第二个 ContentDialog。
- 旧配置编辑用 ContentDialog 承载 RichEditBox，向下滚动会自动回弹；独立 Window 内用 `Grid` 星号行承载 RichEditBox 后不再受对话框自适应尺寸影响。但独立窗口并不能消除所有回弹：第七轮确认剩余原因是着色 / 整段 `SetText` 后滚动位置被重置，必须记录并恢复内部 ScrollViewer 偏移。不要再用 ContentDialog 做长文本编辑。
- 日志查看器每次自动刷新都重设 `TextBox.Text` 会把滚动位置重置，表现为“向下翻看时自动回弹”。解决：内容未变化直接跳过赋值；内容变化时判断用户是否在底部附近，在底部才跟随末尾，否则恢复原滚动偏移。判断底部不能用 `SelectionStart`（赋值后选择位置会回到开头），要用内部 ScrollViewer 的 `VerticalOffset / ScrollableHeight`。
- `RichEditBox` 默认粘贴会解析剪贴板中的富文本、图片等格式，大段或特殊内容曾导致 `WinUIEdit.dll` 原生崩溃（Windows 事件日志 `c0000005`）。改为在 `Paste` 事件里 `e.Handled = true`，自行读取纯文本并插入，同时限制单次粘贴长度；另外避免在 `TextChanged` 中对全文调用 `GetText`、给高亮设置长度上限，减少粘贴期间的同步工作量。
- 配置发现走 include 时必须先去掉 `#` 注释再匹配，且 `include` 只认行首（允许缩进）；否则 `log_format ... include ...;` 这类指令值里的单词会被误判成 include。通配符展开前只对“第一个通配符之前”的目录调用 `Path.GetFullPath`，不要把含 `*` 的整段路径交给 `GetFullPath`。
- WinUI 覆盖式 ScrollBar 的“末端差一块”来自默认模板的布局：垂直条所在 Grid 只占内容行、水平条所在行固定为 `Auto`，两条同时出现时垂直轨道就短一截（水平条同理）。修复必须让 `ScrollContentPresenter`、垂直条、水平条分别跨满 2 行 2 列；同时自定义模板不能省略 `ScrollingIndicatorStates`，否则 `IndicatorMode` 永远停在 `None`，滚动条看起来完全消失。
- 控件模板内部的 ScrollViewer（`TextBox` / `RichEditBox`）不保证命中窗口或页面资源里的隐式 `Style`；在窗口 `Grid.Resources` 里放隐式样式实测无效，必须在取到内部 ScrollViewer 后显式 `scrollViewer.Style = ...`，并在首次布局完成后取，避免模板尚未创建时找不到。
- 重命名 Nginx 主程序后，进程名（任务管理器显示名）随之改变，但不会影响 `logs/nginx.pid` 的内容或 `-s` 信号；`FindNginxProcesses` 必须按当前配置的文件名查询，否则改名后会找不到进程、无法停止。改名时服务必须是停止状态，目标文件已存在要拒绝，避免覆盖。
- 自动化测试对话框时，`ValuePattern.SetValue` 如果发生在 ContentDialog 刚打开、内部 TextBox 尚未稳定时，可能写入异常内容（本轮首次测试产生了带中文引号的错误文件名）。测试时应等对话框完全显示后再写入，并回读 `ValuePattern.Current.Value` 确认；这不属于产品逻辑问题。
- `RichEditBox.Document.UndoLimit = 0` 并不能让 `Ctrl + Z` 到达 `KeyDown`：控件内部会先处理撤销快捷键。自定义撤销必须挂在 `PreviewKeyDown` 上并设置 `e.Handled = true`。
- WinUI 的 `RichEditBox.SelectionFlyout` 默认不是 null，而是带粗体 / 斜体 / 下划线等按钮的 `TextCommandBarFlyout`；只在 XAML 里删按钮没用，必须把整个 `SelectionFlyout` 设为 `null`。若还需要右键编辑能力，另建 `ContextFlyout`。
- 安装页不能在 `OnNavigatedFrom` 里 `CancellationTokenSource.Cancel()`：页面销毁不代表用户想取消安装，否则离开页面下载就断。页面只解除事件订阅；任务的取消必须由用户明确点击。
- 并发安装服务时，端口检测存在竞态：两个任务可能同时认为同一个端口空闲。`ServiceManager` 现在把 `FindFreePortAsync` 串行化并登记“已预留但尚未写入安装记录”的端口，分配完成后在 `finally` 释放预留。
- 安装任务完成后再进入安装页，任务已从 `InstallJobManager` 移除，不能靠任务列表判断“已安装”；版本行应以 `AppRepository.IsVersionInstalled` 为准。Java 切换询问只在任务完成事件到达且页面仍订阅时弹出，避免离开页面后弹在已卸载的 `XamlRoot` 上。
- 配置编辑器切换文件后草稿丢失的根因是列表重建/重新读盘覆盖了编辑器；现在先 `CaptureCurrentFileState` 再切，`LoadFileAsync` 优先恢复 `_drafts` 中的文本、光标和撤销 / 重做列表。保存单个文件时只更新该文件的 `BaselineText`，其他文件的草稿不受影响。
- 分段下载的 `.part` 被预分配为完整长度，绝不能用 `FileInfo.Length` 当作“已下载字节数”：实测暂停后 `.part` 长度就等于 204,413,373（完整大小），只看文件大小会误判为已完成。区分方式是有没有 `.part.json`：有进度文件说明是预分配的分段下载，没有则是旧的单连接断点，可以按长度续传。
- 探测请求通过“`Range: bytes=0-0` 是否返回 206”判断服务器是否支持分段，比只看 `Accept-Ranges` 头可靠；但探测成功不代表后续每个 Range 请求都会成功（实测构造的服务器可以只对探测返回 206），所以每个分段仍要检查状态码与 `Content-Range`，异常时回退单连接。
- `If-Range` 只接受强校验器；弱 ETag（`W/` 开头）不能使用，否则服务器可能直接返回 200 完整内容。没有强 ETag 时退回 `Last-Modified`，两者都没有就不发 `If-Range`，仅校验 `Content-Range` 总长。
- 排查“下载慢”要先区分单连接限速与本地处理开销：本机同一 GitHub 文件单连接约 1.9 MB/s，4 条 Range 连接合计约 13.8 MB/s；增大缓冲区只能减少系统调用，无法突破单连接上限。分段并发也会受代理或网络设备的总带宽限制，收益因环境而异。
- 下载缓存清理（解压失败重下、换源）必须同时删除 `.part.json` 与 `.part.json.tmp`，否则会带着旧进度继续，导致下载内容与服务器文件不一致。
- “Java 切换后 cmd 版本不变”不是写入失败，而是 Windows 的 PATH 顺序：进程 PATH 永远是系统部分在前、用户部分在后。只查 HKCU 会误判；必须同时读取 `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment` 的 `Path` / `JAVA_HOME`，并按作用域展开 `%JAVA_HOME%` 才能还原真实优先级。
- 提权子进程必须在单实例检查之前处理：管理员实例与已运行的主进程同名，如果先走单实例逻辑，它会被当成“第二次启动”直接唤醒主窗口然后退出，系统 `JAVA_HOME` 永远写不进去。`--set-system-java-home` / `--clear-system-java-home` 的判断放在 `App.OnLaunched` 最前面，写完注册表立即 `Exit()`。
- 提权后用“轮询注册表”判断结果，而不是等进程退出：子进程可能已经写完值但还在退出流程中；同时要捕获 `Win32Exception.NativeErrorCode == 1223`（用户取消 UAC），并让调用方回滚到“不改任何变量”的状态。
- 配置编辑器撤销不能沿用“提交当前状态”的栈：那样撤销恢复的状态不在栈里，下一次撤销会继续往前跳，表现为“一次撤掉全部修改”。改为保存编辑前快照后，每次撤销都能精确回退一组；同时用 `IsUndoGroupOpen` 防止一次输入产生多个快照。
- `ConfigFileItem.IsDirty` / `IsLoaded` 这类 `[ObservableProperty]` 在 `x:Bind` 中默认是 `OneTime`，需要显式写 `Mode=OneWay` 才会随属性变化更新；就地刷新列表后如果忘了加，界面会保留旧徽标。
- XAML 的 `Border` 只能有一个子元素；给来源图标同时放 `Image` 和 `FontIcon` 会报 `WMC0035 Duplication assignment to the 'Child' property`，需要用一个 `Grid` 包住两者，再用 `Visibility` 二选一。
- `x:Bind` 把 `string` 直接绑到 `Image.Source` 时，空字符串不会得到 null，而是走 `XamlBindingHelper.ConvertValue` 并抛 `ArgumentException: The value cannot be converted to type ImageSource`；绑定发生在 `MeasureOverride` 中，会直接终止应用。即使 `Image` 的 `Visibility` 是 `Collapsed`，绑定仍会执行。必须用转换器返回 `null` / `ImageSource`，且 SVG 要用 `SvgImageSource`，不能交给 `BitmapImage`。
- 系统 `JAVA_HOME` 的备份也会“过期”：如果备份值指向的 JDK 先被卸载，之后卸载当前版本再恢复这个备份，就会把系统变量指向已删除的目录。卸载任意版本时先清掉指向该版本的备份和 `MachineJavaHomeManagedPath`，再决定是否恢复。
- MySQL 下载地址不能凭规律猜：`https://cdn.mysql.com/archives/mysql-8.4/mysql-8.4.13-winx64.zip` 实测 404，8.4.13 的 GA 包在 `https://cdn.mysql.com//Downloads/MySQL-8.4/mysql-8.4.13-winx64.zip`。新增版本时必须实际请求确认，尤其 archives 与 Downloads 的路径规则不同。
- MySQL 8.4 / 9.7 读取非 ASCII 的 basedir / datadir 会启动失败，目录联接（junction）也会因为 MySQL 解析 reparse point 而失败。曾经的临时 DOS 盘符映射方案已在第十七轮彻底移除（用户不接受盘符出现在资源管理器 / 任务管理器），现在改为安装前提示更换目录或迁移 MyEnvHome；不要再实现任何盘符映射。
- 历史上曾只把 `--basedir` / `--datadir` 换成虚拟盘，这还不够：如果 `ProcessStartInfo.FileName` 仍是中文安装目录下的 `mysqld.exe`，MySQL 解析命令行时会在非 ASCII 的 argv[0] 处截断，后面的参数全部丢失。现象是 `basedir` 退回 `E:\`、`datadir` 变成 `E:\data`，安装失败并在盘符根目录创建 `data`。（盘符方案已移除；现在直接使用真实安装目录，并在路径不受支持时提前提示。）
- 排查 MySQL 启动日志时，`[MY-010116] ... (mysqld x.y.z) starting` 前面打印的是 argv[0]；如果它在中文字符处被截断（例如 `E:\space_project\`），基本可以判定是从中文 exe 路径启动导致命令行丢失，而不是配置文件或路径编码问题。
- `QueryDosDevice` 返回的是 `\??\E:\...`（不是普通 Win32 路径），必须去掉 `\??\` / `\\?\` 前缀再比较；用 `DefineDosDevice` 删除映射时目标参数必须传 NULL（C# 传 `null`），传空字符串会返回失败并留下映射。
- 生成的 `my.ini` 不能带 BOM，也不要写中文注释：5.7 按 ANSI 读取配置，8.x 对 BOM 兼容性也不一致。统一 ASCII + UTF-8 无 BOM + CRLF，路径由命令行参数传入，不写死在配置里。
- `Fatal error in defaults handling. Program aborted!` 不是路径或权限问题，而是配置首行有 BOM 时 MySQL 把 BOM 当成“不属于任何组的选项”，先报 `Found option without preceding group in config file ... at line 1` 再退出。只保证“生成时无 BOM”不够，用户用记事本另存、或用其他工具把配置改成 UTF-16，同样会触发；必须在每次读取配置时检测并归一化编码。
- 同一个 `Fatal error in defaults handling` 还有第二种成因：路径工具函数 `AppPaths.NormalizeDirectory` 会去掉结尾分隔符，而 mysqld 的参数是“目录字符串 + 文件名”手工拼接的。直接拼会得到 `.../9.7.4my.ini`、`.../9.7.4data`，MySQL 报 `Failed to open required defaults file` 后同样以这句退出。凡是传给外部程序的目录参数，都必须先保证结尾分隔符（本轮 `ToMySqlDirectory`），不要依赖调用方路径“碰巧”带斜杠。
- 端口建议只看“已写入安装记录的端口”会漏掉正在下载 / 已暂停的版本：它们的端口还没进安装记录（或暂停后没有系统监听），看起来是空闲的。必须同时排除 `ServiceManager` 的预留端口和任务创建时捕获的端口，否则两个 MySQL 版本并发安装会抢同一个端口。
- 多版本 MySQL 同时运行时，X Plugin 默认监听 33060，会互相冲突；8.x 生成的配置写 `mysqlx=0` 关闭，只有主端口由端口分配器管理。
- 初始化前不能只判断 `data` 目录是否存在：安装流程会先创建空 data，再执行 `--initialize-insecure`；必须判断 `data\mysql` 系统库是否生成，否则会把“空目录”误认为已有实例。
- MySQL 客户端参数顺序有硬性要求：`--no-defaults` 必须是第一个参数，否则会读取系统级配置；`mysqladmin` 的 `shutdown` 必须是最后一个参数。密码不要放命令行，使用 `MYSQL_PWD`；空密码则显式 `--password=`，避免客户端弹出交互提示。
- 5.7 的 `IDENTIFIED WITH mysql_native_password` 不能直接套到 8.4 / 9.7：9.x 已移除该插件，8.x 的默认插件是 `caching_sha2_password`。root SQL 必须按主版本分支生成，否则高版本会直接报错。
- MySQL 数据目录必须固定在安装目录的 `data` 下，`my.ini` 也不能把日志 / 数据写到安装目录之外，否则“删目录即卸载”就不成立；卸载只允许删除“服务安装根目录”内的路径。
- MySQL 正常启动不要再传 `--console`：Windows 上它会覆盖错误日志文件设置，`data` 里不会生成 `.err`，日志窗口只能显示“文件不存在”。改为 `--log-error=<运行根>/data/<计算机名>.err`，启动参数与 `GetLogFiles` 使用同一命名规则；`--console` 只保留给初始化和配置校验这类一次性命令。
- 日志窗口是 Nginx / MySQL 共用的，标题不能写死 `Nginx`；已改为由 `ServicePage` 传入当前组件显示名，否则 MySQL 日志会显示成“Nginx 9.7.4”。
- 用带 `$` 锚点的正则处理 CRLF 配置会静默失败：`$` 匹配在 `\n` 之前，行尾还留着 `\r`，所以 `port=3306\r`、`[mysqld]\r` 都匹配不到。表现是“改端口后文件里多出一个 `[mysqld]`，旧端口仍在”，而 MySQL 对重复选项取最后一次，实际监听旧端口。处理配置文件时应先按 `\r\n` / `\r` / `\n` 拆行再逐行比较，不要依赖整段正则的 `$`。
- MySQL 对重复的 `[mysqld]` 段和重复的 `port` 取“最后出现的值”，不是第一个。读取配置的端口必须与 MySQL 一致取最后一次；替换端口要覆盖所有 `port=` 行，不能只改第一处，也不能因为“没找到”就再插入一段。
- 进程存在不等于服务已就绪：`mysqld.exe` 启动后要初始化 InnoDB、加载系统库，端口可能几秒后才监听。服务页的定时轮询如果只看进程，会在启动过程中先显示“运行中”，随后又弹失败。启动 / 停止期间必须暂停状态轮询，操作结束后再统一刷新。
- 增量日志监控必须在启动进程之前记录文件末尾偏移，否则会把上一次运行留下的 `ready for connections` 当成本次启动成功。读取时用 `FileShare.ReadWrite | FileShare.Delete`，否则会与正在写日志的 mysqld 抢占用；两次读取之间可能只有半行，未完成的尾段要留到下一次拼接。
- Windows 上的 MySQL 9.7 启动后会同时出现父子两个 `mysqld.exe`，真正监听端口的是子进程；应用启动的父进程 PID 仍可用于等待和停止，判断“是否在运行”时不能因为看到两个进程就误以为重复启动。
- 自动化测试 WinUI `NumberBox` 时，`ValuePattern.SetValue` 可能只改了内部文本、没有提交 `Value`。需要先把窗口置前（`ShowWindow` + `SetForegroundWindow`），聚焦内部 `Edit`，`Ctrl+A` 后键入数字再按 `Tab` 提交；否则测试会以为端口没改成，实际是自动化没有触发提交。
- MySQL 本地版本检测不能执行 `mysqld --version`：在中文安装路径下，MySQL 解析命令行时会在非 ASCII 的 argv[0] 处截断，`--version` 连同后续参数一起丢失，可能退化成按默认配置启动服务器（并可能写出盘符根目录的 `data`）。改为用 `FileVersionInfo` 读取 `mysqld.exe` 的 PE 版本资源；`nginx.exe` 没有版本资源，不能套用同一方案。
- `FileVersionInfo.FileVersion` 对于 MySQL 返回四段（如 `8.4.13.0`），而清单和用户填写的是三段（`8.4.13`）。比较前必须用 `VersionText` 规范化，显示时再去掉为 0 的 Revision，否则会把正确文件误判成版本不符。
- 安装页“按版本保存草稿”不能在 `SelectionChanged` 里用当前 `SelectedItem` 作为保存键：事件触发时 `SelectedItem` 已经是新版本，会把旧控件里的值写到新版本名下。必须先保存上一次记录的 `_mySqlDraftVersion`，再加载新版本；程序化加载 / 恢复控件时还要用 `_isUpdatingMySqlDraft` 阻止 `ValueChanged` / `SelectionChanged` 反向保存，否则刚恢复的内容会被空值覆盖。
- `OnNavigatedFrom` 在窗口直接关闭时不一定触发，MySQL 草稿还需要在页面 `Unloaded` 和开始安装前各保存一次；只挂导航离开会丢掉最后一次输入。
- 多个 MySQL 实例同时运行时，`mysql` 客户端不写 `-P` 会默认连 3306，图形工具也可能保存同一个端口。出现“两个库查到同一版本”时先确认连接端口与实例端口，不要直接怀疑下载或初始化错版本；本机两个安装的 exe 文件版本、端口、`auto.cnf` UUID 均是分开的。
- DPAPI 加密失败时草稿只能丢弃该密码字段并记录警告，不能把明文写进 `mysql-setup-drafts.json`；用户下次进入安装页会看到密码为空，需要重新填写或重新生成，这是有意的安全取舍。
