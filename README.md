<p align="center">
  <img src="MyEnv/Assets/app.png" width="88" alt="MyEnv" />
</p>

<h1 align="center">MyEnv 开发环境管理工具</h1>

<p align="center">本地开发环境管理器，一键安装配置本地服务，多版本自由切换。</p>

[中文](#中文) · [English](#english)

---

## 中文

### 项目简介

MyEnv 是一个面向 Windows 的本地开发环境管理工具，使用 **WinUI 3 + Windows App SDK** 构建。用于管理本地开发工具，一键安装、卸载、配置，多版本管理、自由切换。

这个项目也是一次 AI 主导开发的实践：从界面到核心逻辑主要由 AI 编写，作者负责需求定义、技术方案取舍和测试验收。

发布版是自包含的单文件 `MyEnv.exe`，下载即用，不需要安装 .NET 运行时或 Windows App SDK 运行时。

### 主要功能

- **安装与下载**：下载源切换、本地导入、后台安装、暂停 / 继续 / 取消、断点续传、大文件分段并发下载；取消下载会同时清理该任务对应的缓存文件。进入安装页后可直接点击左侧菜单返回，不需要先点页面左上角。支持版本较多的语言（如 Node.js）时，版本列表提供版本号搜索、已安装 / 未安装筛选，并按每页 5 条分页、新版本在前。
- **缓存保留**：可在设置中选择安装包缓存保留立刻删除 / 3 / 7 / 30 / 150 天或不删除；每次启动时在后台检查一次并清理过期缓存，不使用定时任务，不影响主界面启动。
- **服务管理**：启动与停止、端口占用检测、进程重命名、卸载、多实例并存；启动前会校验端口和配置。卸载某个版本时会一并删除该版本的安装目录、初始化设置和下载缓存。MySQL / PostgreSQL / Redis 提供“常用配置”表单，可集中修改常用参数并在服务运行时自动重启验证。常用配置以独立窗口打开，可拖动、可调整大小；窗口变窄时管理按钮会自动换行。Redis 的 RDB 快照规则可逐条新增 / 删除，端口旁可直接检测占用。
- **配置与日志**：配置编辑器支持 include 文件、语法高亮、格式化、`Ctrl+F` 查找、校验和保存；搜索时命中内容会保持可见选中，打开大文件时先显示内容，随后在后台完成语法着色，不阻塞窗口。MySQL 支持 `--validate-config`，Redis 保存后启动验证。日志查看器可调行数并自动刷新。
- **MySQL**：以普通用户进程运行，不注册 Windows 服务；端口、连接范围和 root 密码按版本独立设置，密码使用 Windows DPAPI 加密保存。常用配置表单可修改端口、root 密码、最大连接数、最大数据包、时区、字符集与排序规则、慢查询日志；密码已在其他工具中改过时，可勾选“仅保存账号记录”只同步本机密码记录，不连接数据库。
- **PostgreSQL**：使用 EnterpriseDB 官方提供的 Windows x64 二进制 ZIP（18.7 / 17.12 / 16.16 / 15.20），同样以普通用户进程运行，不注册 Windows 服务。首次安装会用 initdb 初始化 `data`，默认创建 `postgres` 超级用户（名称可在安装设置中修改）并设置其密码（DPAPI 加密保存）；端口、连接来源范围（本机或任意主机）按版本独立设置。支持启动停止、端口修改、超级用户密码管理、常用配置表单（超级用户名、端口、密码、最大连接数、shared_buffers、work_mem、maintenance_work_mem、effective_cache_size、时区、慢查询阈值）、配置编辑和日志查看。常用配置中的超级用户名可直接重命名，程序会通过临时管理角色安全完成改名并在失败时自动还原；如果账号已在其他工具中改过，可勾选“仅保存账号记录”只同步本机保存的超级用户名和密码记录，不连接数据库。`postgresql.auto.conf` 中已有的同名参数会同步更新，避免配置被覆盖。
- **Redis**：使用 redis-windows 社区构建；支持启动停止、端口修改、配置编辑、日志查看，以及查看 / 修改 `requirepass` 密码（运行中即时生效）。可一键打开已连接当前实例的 redis-cli，也可在“常用配置”中修改端口（旁边可检测占用）、密码、最大内存、淘汰策略、AOF、可逐条增删的 RDB 快照规则、数据库数量、超时、最大客户端数和日志级别。
- **语言环境**：安装 OpenJDK 后可切换当前使用的版本，写入当前用户的 `JAVA_HOME` 和 `PATH`。Node.js 提供 20 个版本，npm 随版本一起安装；切换版本时只维护用户 `PATH`，并可在语言页查看 npm 版本、npm 安装源，一键切换官方源 / 淘宝 / 腾讯云 / 华为云 / 清华大学镜像或自定义地址。切换是直接执行的：只写当前用户的环境变量，不修改任何系统级设置；如果系统 `PATH` 中还有你自己配置的 `node.exe` / `java.exe` 路径优先生效，界面会提示你删除这些条目（具体做法见下方“环境变量切换说明”）。
- **外观与集成**：浅色 / 深色 / 跟随系统，Mica 与 Acrylic 窗口材质，系统托盘，全局快捷键，单实例运行。主要功能说明收进小问号图标，仅在鼠标悬停时显示，不占用界面空间。

### 快速开始

#### 使用发布版

1. 获取发布版 `MyEnv.exe`（Releases 页面或自行构建）。
2. 双击运行，无需安装 .NET 运行时或 Windows App SDK 运行时。
3. 首次启动会在 exe 旁创建数据根目录 `MyEnvHome`。
4. 进入对应的服务或语言页面，选择版本并安装，然后即可启动服务或切换环境。

#### 从源码构建

环境要求：

- Windows 10 1809（10.0.17763）或更高版本，仅支持 x64。
- .NET 10 SDK（10.0.4xx）；不需要 Visual Studio。
- Windows App SDK 通过 NuGet 自动还原。

在仓库根目录双击 `build.bat`，脚本会以 Release、x64、自包含、单文件的方式发布，产物位于：

```
build\MyEnv.exe
```

开发时也可以直接运行：

```bat
dotnet build MyEnv\MyEnv.csproj -c Debug
dotnet run --project MyEnv\MyEnv.csproj
```

`clean.bat` 用于清理 `MyEnv\bin`、`MyEnv\obj` 和构建产物。

### 服务与语言支持

| 类别 | 组件 | 支持版本 | 状态与能力 |
| --- | --- | --- | --- |
| 服务 | Nginx | 1.30.6 / 1.28.3 | 可用：启动停止、端口修改、配置编辑、日志查看 |
| 服务 | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | 可用：多实例、初始化设置、root 密码管理、常用配置表单 |
| 服务 | PostgreSQL | 18.7 / 17.12 / 16.16 / 15.20 | 可用：多实例、initdb 初始化、自定义超级用户名、超级用户密码管理、连接范围、常用配置表单（含改名）、配置编辑、日志查看 |
| 服务 | Redis | 6.2.24 / 7.4.11 / 8.10.3 | 可用：启动停止、端口修改、密码管理、常用配置表单、redis-cli、配置编辑、日志查看 |
| 语言 | Java（OpenJDK） | 25.0.2 / 23.0.2 / 22.0.2 / 21.0.2 / 17.0.2 / 11.0.2 / 9.0.4 | 可用：多版本安装、当前用户环境切换、版本搜索与分页 |
| 语言 | Node.js（含 npm） | 20 个版本（26.13.1 ~ 20.19.5） | 可用：多版本安装、PATH 切换、npm 版本展示、npm 安装源切换、版本搜索与分页 |
| 语言 | Python / Rust | — | 菜单预留，暂不可用 |

下载来源：

- **Nginx**：`nginx.org` 官方源。
- **MySQL**：`cdn.mysql.com` 官方源（8.4.13 与 9.7.4 为 LTS，5.7.44 来自官方归档）。
- **PostgreSQL**：`get.enterprisedb.com` 的官方 Windows x64 二进制 ZIP（PostgreSQL 官方不直接提供 Windows 安装包）。
- **Redis**：`redis-windows` 社区维护的 GitHub Release（Redis 官方不提供 Windows 版本），下载经 `gh-proxy` 代理加速。
- **Java**：OpenJDK（`jdk.java.net`）、Microsoft OpenJDK、Adoptium Temurin（GitHub）。
- **Node.js**：`nodejs.org` 官方 Windows x64 压缩包，npm 随版本一起提供。
- Nginx、MySQL、PostgreSQL、Redis、Java 和 Node.js 都支持从本地已解压的目录导入。

### 系统配置目录

发布版默认以 exe 所在目录为基准，所有数据集中放在 `MyEnvHome` 中：

```
MyEnv.exe
data-root.json                  # 仅移动数据根目录后生成，记录当前位置
MyEnvHome/
├─ config/                      # 设置与安装记录
│  ├─ settings.json             # 界面、数据根目录、快捷键、菜单等设置
│  ├─ installed-services.json   # 已安装服务实例
│  ├─ installed-languages.json  # 已安装语言版本
│  ├─ runtime-state.json        # Java / Node.js 当前环境与 PATH 写入记录
│  ├─ mysql-setup-drafts.json   # MySQL 初始化草稿（可选）
│  └─ postgresql-setup-drafts.json  # PostgreSQL 初始化草稿（可选）
├─ cache/                       # 下载缓存与 .part 断点文件
├─ logs/                        # 应用日志 app.log
├─ services/                    # services/<组件>/<版本>
└─ languages/                   # languages/<组件>/<版本>
```

| 路径 | 说明 |
| --- | --- |
| `config/` | 保存应用设置、已安装的服务与语言记录；MySQL / PostgreSQL 的初始化草稿也放在这里。 |
| `cache/` | 下载完成的安装包、下载中的文件和断点进度，重新安装同一版本时可继续下载；过期缓存会按“设置 → 缓存”的保留时间在启动时清理。 |
| `logs/` | 应用运行日志 `app.log`。 |
| `services/` | Nginx、MySQL、PostgreSQL、Redis 的安装目录，按组件和版本分层。MySQL 的 `data`、`my.ini`、错误日志，PostgreSQL 的 `data`（含 `postgresql.conf`、`pg_hba.conf`）和 `data/log`，以及 Redis 的 `redis.conf`、`data`、`logs` 都在对应版本的安装目录内。 |
| `languages/` | Java、Node.js 等语言环境的安装目录，按组件和版本分层。 |
| `data-root.json` | 与 exe 同级；只有在设置中把数据根目录迁移到其他位置后才会生成。 |

几点说明：

- 备份或迁移时整体复制 `MyEnvHome` 即可保留全部状态；也可以在“设置 → 数据根目录”中迁移，并选择是否把 `MyEnv.exe` 一起移动。
- 安装包缓存的保留时间在“设置 → 缓存”中调整。程序只在每次启动时后台检查一次，不常驻运行；删除缓存不会影响已安装的服务和配置，需要时可以重新下载。
- 迁移数据根目录前需要停止正在运行的服务；失败时会保留原目录继续使用。
- Java / Node.js 环境切换只写当前用户的 `JAVA_HOME` 和 `PATH`，不修改任何系统级设置。Windows 会优先读取系统 `PATH`，如果你自己在系统变量或用户变量里配置过其他 `node.exe` / `java.exe` 路径（例如 nvm 链接目录、其他 JDK），切换后实际生效的可能仍是旧版本；MyEnv 会在切换结果中提示，需要你按下方“环境变量切换说明”手动删除这些条目。
- npm 安装源保存在当前用户的 `.npmrc` 中，不修改项目内的配置。
- MySQL 的 root 密码使用 Windows DPAPI 加密保存，不会以明文写入配置文件。
- PostgreSQL 的超级用户密码同样使用 Windows DPAPI 加密保存（`data` 目录内的凭据文件），不会以明文写入配置文件；`pg_hba.conf` 只保存密码认证方式，不保存密码本身。
- MySQL / PostgreSQL 常用配置中的“仅保存账号记录”只更新 MyEnv 本机保存的密码（PostgreSQL 还包括超级用户名）记录，不连接数据库，也不会修改数据库中的实际账号；请确保填写内容与数据库中的实际值一致，否则后续管理操作会登录失败。
- Redis 的密码按 Redis 自身机制保存在 `redis.conf` 的 `requirepass` 中（明文），请限制安装目录和配置文件的访问权限。

### 环境变量切换说明

MyEnv 切换 Java / Node.js 版本时，只会修改**当前用户**的环境变量：

- **Java**：设置当前用户的 `JAVA_HOME`，并把该版本的 `bin` 目录放到用户 `PATH` 最前面，同时清理本程序之前写入的旧路径。
- **Node.js**：把该版本的安装目录放到用户 `PATH` 最前面（`node.exe`、`npm.cmd` 都在版本目录根下），npm 随 Node.js 一起切换。

Windows 读取环境变量时，**系统级 `PATH` 永远排在用户 `PATH` 前面**。如果你以前在“系统变量”中手动配置过 `node.exe` / `java.exe` 的路径（例如 nvm 目录、其他 JDK 的 `bin`），即使 MyEnv 切换成功，命令行里实际运行的仍会是系统路径里的旧版本。MyEnv 不会修改系统级环境变量，需要你自己删除这些条目：

1. 按 `Win + R`，输入 `sysdm.cpl` 并回车；
2. 打开“高级”→“环境变量”；
3. 在“系统变量”（以及“用户变量”，如果你在那里也配置过）中选中 `Path`，点击“编辑”；
4. 删除你自己添加的 Node.js / Java 相关条目（例如 `D:\develop\nvm\nodejs`、某个 JDK 的 `bin` 目录），保留 MyEnv 写入的那一条，点击“确定”保存；
5. 已经打开的终端、命令提示符、PowerShell 和 IDE 需要重新打开，才会读取到新的环境变量。

### 已知限制

- 目前完整支持 Nginx、MySQL、PostgreSQL、Redis、Java 和 Node.js；Python、Rust 仅为菜单预留。
- Redis 使用社区维护的 `redis-windows` 构建，并非 Redis 官方 Windows 版本。
- MySQL 所有支持版本（5.7 / 8.4 / 9.7）都要求安装路径只包含 ASCII 字符，中文路径下无法完成初始化或启动；安装时会提示更换目录或迁移 `MyEnvHome`。
- PostgreSQL 的 initdb 和密码文件在中文路径下不可靠，因此所有支持版本都要求安装路径只包含 ASCII 字符。
- MySQL 官方 ZIP 不带 Visual C++ 运行库：5.7 需要 VC++ 2013，8.x / 9.x 需要 VC++ 2015-2022。
- MySQL 和 PostgreSQL 都以普通进程运行，不注册 Windows 服务，也不会开机自动启动。
- 未做代码签名，分发给其他用户时可能出现 SmartScreen 提示。

### 仓库结构

```
MyEnv/                应用源码（WinUI 3、C#、XAML）
docs/screenshots/     README 截图
build.bat             发布单文件 exe
clean.bat             清理编译产物
README.md             中英双语文档
```

### 系统截图

|  |  |
| --- | --- |
| <img src="docs/screenshots/overview.png" width="440" alt="概览" /> | <img src="docs/screenshots/mysql-install.png" width="440" alt="服务安装" /> |
| **概览**：运行中的服务、已安装版本统计一目了然 | **服务安装**：MySQL 多版本列表与下载源切换 |
| <img src="docs/screenshots/java-install.png" width="440" alt="语言环境" /> | <img src="docs/screenshots/settings.png" width="440" alt="设置" /> |
| **语言环境**：Java 多版本管理、环境切换与系统环境信息 | **设置**：外观、快捷键、数据根目录与配置目录 |

---

## English

### Introduction

MyEnv is a Windows desktop tool for managing local development environments, built with **WinUI 3 and the Windows App SDK**. It brings services such as Nginx, MySQL, and PostgreSQL together with language runtimes such as Java and Node.js into one window: one-click install and uninstall, multiple versions side by side, plus start and stop, environment switching, logs, and configuration editing without leaving the app.

The project is also an experiment in AI-led development: most of the code, from the UI to the core logic, was written by AI, while the author defined requirements, made technical trade-offs, and handled testing and acceptance.

The published build is a self-contained single-file `MyEnv.exe`. Target machines do not need the .NET runtime or the Windows App SDK runtime installed.

### Highlights

- **Install and download**: switch download sources, import locally, install in the background, pause / resume / cancel, resume interrupted downloads, and download large files over parallel connections; canceling a download also removes that task's cached files. On the installation page, the left navigation works directly, so you no longer need the page's back button first. For languages with many versions (such as Node.js), the version list supports version-number search, installed / not-installed filtering, and pagination with 5 entries per page, newest first.
- **Cache retention**: keep installer caches immediately deleted, for 3 / 7 / 30 / 150 days, or forever. Expired files are cleaned once in the background at startup, without a scheduled task or blocking the main window.
- **Service management**: start and stop, port conflict detection, process renaming, uninstall, and multiple instances; the port and configuration are validated before starting. Uninstalling a version also deletes that version's install directory, setup drafts, and download cache. MySQL, PostgreSQL, and Redis include a common configuration form that applies several everyday settings at once and automatically restarts the running service for validation. The form opens in its own draggable, resizable window, and management buttons wrap automatically when the window gets narrow. Redis RDB snapshot rules can be added or removed one at a time, and the port field has a built-in availability check.
- **Configuration and logs**: the shared configuration editor supports syntax highlighting, formatting, `Ctrl+F` search, validation, and saving; search matches stay visibly selected while you type, and large files appear immediately while syntax highlighting is completed in the background, so opening them no longer waits for a full highlight pass. Nginx also resolves `include` files and runs `nginx -t`. MySQL uses `--validate-config` where available, and Redis is validated on the next start. The log viewer offers selectable line counts and automatic refresh.
- **MySQL**: runs as an ordinary user process and never registers a Windows service; port, connection scope, and root password are configured per version, and passwords are encrypted with Windows DPAPI. The common configuration form covers port, root password, max connections, max packet size, time zone, character set and collation, and the slow query log; if the password was changed in another tool, the "save account record only" option updates MyEnv's local record without connecting to the database.
- **PostgreSQL**: uses the official EnterpriseDB Windows x64 binary ZIPs (18.7 / 17.12 / 16.16 / 15.20) and also runs as an ordinary user process without registering a Windows service. The first install initializes `data` with initdb, creates the `postgres` superuser by default (the name can be changed in the install settings), and sets its password (encrypted with DPAPI); port and connection scope (local only or any host) are configured per version. Supports start and stop, port editing, superuser password management, a common configuration form (superuser name, port, password, max connections, shared_buffers, work_mem, maintenance_work_mem, effective_cache_size, time zone, slow query threshold), configuration editing, and log viewing. The superuser can be renamed from the common configuration form; MyEnv uses a temporary management role to perform the rename safely and restores the previous name if validation fails. If the account was changed in another tool, the "save account record only" option updates MyEnv's locally stored superuser name and password records without connecting to the database. Existing keys in `postgresql.auto.conf` are updated alongside `postgresql.conf` so auto.conf cannot silently override the configured values.
- **Redis**: uses the community-maintained redis-windows build; supports start and stop, port editing, configuration editing, log viewing, and viewing / changing the `requirepass` password (applied immediately while running). You can open a redis-cli console already connected to the current instance, or use the common configuration form for the port (with an availability check), password, max memory, eviction policy, AOF, per-rule editable RDB snapshot rules, database count, timeout, max clients, and log level.
- **Language environments**: install OpenJDK versions and switch the active one by writing the current user's `JAVA_HOME` and `PATH`. Switching is applied directly and never touches system-level variables; if a system `PATH` entry you configured yourself still shadows MyEnv's `node.exe` / `java.exe`, the result message asks you to remove it (see "Environment variable switching" below). Node.js offers 20 versions with npm bundled; the language page shows the npm version and npm registry, with one-click switching between the official registry, Taobao, Tencent Cloud, Huawei Cloud, Tsinghua mirrors, or a custom URL.
- **Appearance and integration**: light / dark / follow-system modes, Mica and Acrylic materials, system tray, global hotkey, and single-instance behavior. Key feature explanations live in small question-mark icons and appear on hover, keeping the interface uncluttered.

### Quick start

#### Use the published build

1. Get `MyEnv.exe` from the Releases page or build it yourself.
2. Run it; no .NET runtime or Windows App SDK runtime installation is required.
3. On first launch it creates the data root `MyEnvHome` next to the executable.
4. Open the service or language page, install a version, then start the service or switch the environment.

#### Build from source

Requirements:

- Windows 10 1809 (10.0.17763) or later, x64 only.
- .NET 10 SDK (10.0.4xx); Visual Studio is not required.
- The Windows App SDK is restored through NuGet.

Double-click `build.bat` in the repository root. It publishes a Release, x64, self-contained, single-file build to:

```
build\MyEnv.exe
```

For development, run from the repository root:

```bat
dotnet build MyEnv\MyEnv.csproj -c Debug
dotnet run --project MyEnv\MyEnv.csproj
```

`clean.bat` removes `MyEnv\bin`, `MyEnv\obj`, and the build output.

### Supported services and languages

| Category | Component | Versions | Status and capabilities |
| --- | --- | --- | --- |
| Service | Nginx | 1.30.6 / 1.28.3 | Available: start and stop, port editing, configuration editor, logs |
| Service | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | Available: multiple instances, initialization settings, root password management, common configuration form |
| Service | PostgreSQL | 18.7 / 17.12 / 16.16 / 15.20 | Available: multiple instances, initdb initialization, custom superuser name, superuser password management, connection scope, common configuration form (including rename), configuration editor, logs |
| Service | Redis | 6.2.24 / 7.4.11 / 8.10.3 | Available: start and stop, port editing, password management, common configuration form, redis-cli, configuration editor, logs |
| Language | Java (OpenJDK) | 25.0.2 / 23.0.2 / 22.0.2 / 21.0.2 / 17.0.2 / 11.0.2 / 9.0.4 | Available: multiple versions, active environment switching, version search and pagination |
| Language | Node.js (includes npm) | 20 versions (26.13.1 – 20.19.5) | Available: multiple versions, PATH switching, npm version display, npm registry switching, version search and pagination |
| Language | Python / Rust | — | Menu placeholder, not available yet |

Download sources:

- **Nginx**: the official `nginx.org` source.
- **MySQL**: the official `cdn.mysql.com` source (8.4.13 and 9.7.4 are LTS builds; 5.7.44 comes from the official archives).
- **PostgreSQL**: the official EnterpriseDB Windows x64 binary ZIPs from `get.enterprisedb.com` (PostgreSQL itself does not publish a Windows installer).
- **Redis**: community-maintained GitHub releases from `redis-windows` (Redis does not publish an official Windows build), downloaded through the `gh-proxy` accelerator.
- **Java**: OpenJDK (`jdk.java.net`), Microsoft OpenJDK, and Adoptium Temurin (GitHub).
- **Node.js**: the official `nodejs.org` Windows x64 ZIPs, with npm bundled in each release.
- Nginx, MySQL, PostgreSQL, Redis, Java, and Node.js also support importing from an already-extracted local folder.

### Data and configuration directories

By default all data is stored in `MyEnvHome` next to the executable:

```
MyEnv.exe
data-root.json                  # created only after moving the data root
MyEnvHome/
├─ config/                      # settings and installation records
│  ├─ settings.json             # UI, data root, hotkey, menu settings
│  ├─ installed-services.json   # installed service instances
│  ├─ installed-languages.json  # installed language versions
│  ├─ runtime-state.json        # active Java / Node.js environment and PATH bookkeeping
│  ├─ mysql-setup-drafts.json   # optional MySQL setup drafts
│  └─ postgresql-setup-drafts.json  # optional PostgreSQL setup drafts
├─ cache/                       # download cache and .part resume files
├─ logs/                        # application log (app.log)
├─ services/                    # services/<component>/<version>
└─ languages/                   # languages/<component>/<version>
```

| Path | Purpose |
| --- | --- |
| `config/` | Application settings plus installed service and language records; MySQL / PostgreSQL setup drafts are also kept here. |
| `cache/` | Downloaded installers, in-progress files, and resume state, so the same version can continue downloading later; expired entries are cleaned at startup according to Settings → Cache. |
| `logs/` | Application log `app.log`. |
| `services/` | Nginx, MySQL, PostgreSQL, and Redis install directories, grouped by component and version. MySQL `data`, `my.ini`, and error logs; PostgreSQL `data` (including `postgresql.conf` and `pg_hba.conf`) and `data/log`; Redis `redis.conf`, `data`, and `logs` all stay inside the matching version's install directory. |
| `languages/` | Java, Node.js, and other language runtime install directories, grouped by component and version. |
| `data-root.json` | Sits next to the executable and is created only after the data root is moved elsewhere in Settings. |

Notes:

- Copying `MyEnvHome` is enough to back up or move the complete state. You can also migrate it from Settings → Data root and optionally move `MyEnv.exe` together with it.
- Installer cache retention is configured under Settings → Cache. MyEnv checks once in the background at each startup and does not stay running for cleanup. Removing cached installers never affects installed services or configuration; they can simply be downloaded again.
- Running services must be stopped before the data root is migrated; if migration fails, the original directory is kept and remains in use.
- Java / Node.js environment switching writes only the current user's `JAVA_HOME` and `PATH`; no system-level setting is modified. Windows always reads the system `PATH` before the user `PATH`, so other `node.exe` / `java.exe` entries you configured yourself (for example nvm link directories or other JDKs) may still win; the switch result tells you when this happens, and "Environment variable switching" below explains how to remove those entries.
- The npm registry is stored in the current user's `.npmrc` and project-level configuration is left untouched.
- MySQL root passwords are encrypted with Windows DPAPI and never stored in plain text.
- PostgreSQL superuser passwords are also encrypted with Windows DPAPI in a credential file inside the `data` directory and never stored in plain text; `pg_hba.conf` only records the authentication method, not the password itself.
- The "save account record only" option in the MySQL / PostgreSQL common configuration form updates only MyEnv's local password record (and the PostgreSQL superuser name); it does not connect to the database or change the actual account. Make sure the entered values match the database, otherwise later management operations will fail to sign in.
- Redis passwords are stored in plain text in `redis.conf` (`requirepass`), following Redis's own mechanism; restrict access to the install directory and configuration file.

### Environment variable switching

When MyEnv switches a Java or Node.js version, it only changes the **current user's** environment variables:

- **Java**: sets the current user's `JAVA_HOME`, moves that version's `bin` directory to the front of the user `PATH`, and removes old paths written by MyEnv earlier.
- **Node.js**: moves that version's install directory to the front of the user `PATH` (both `node.exe` and `npm.cmd` live in the version root), so npm switches together with Node.js.

Windows reads the **system `PATH` before the user `PATH`**. If you previously added `node.exe` / `java.exe` paths yourself under "System variables" (for example an nvm directory or another JDK's `bin`), the old version will still run in your terminal even after MyEnv switches successfully. MyEnv never modifies system-level variables, so you need to remove those entries yourself:

1. Press `Win + R`, type `sysdm.cpl`, and press Enter.
2. Open "Advanced" → "Environment Variables".
3. Under "System variables" (and "User variables" if you added entries there too), select `Path` and click "Edit".
4. Delete the Node.js / Java entries you added yourself (for example `D:\develop\nvm\nodejs` or a JDK's `bin` directory), keep the entry written by MyEnv, and click "OK".
5. Reopen any open terminals, command prompts, PowerShell windows, and IDEs so they pick up the new environment variables.

### Known limitations

- Nginx, MySQL, PostgreSQL, Redis, Java, and Node.js are fully supported; Python and Rust remain menu placeholders.
- Redis uses the community-maintained `redis-windows` build rather than an official Redis Windows release.
- MySQL requires an ASCII-only install path in every supported version (5.7 / 8.4 / 9.7) and cannot be initialized or started from a Chinese path; the installer offers to change the directory or migrate `MyEnvHome`.
- PostgreSQL's initdb and password file handling are unreliable under non-ASCII paths, so every supported version requires an ASCII-only install path.
- The official MySQL ZIPs do not bundle the Visual C++ runtime: 5.7 needs VC++ 2013, while 8.x / 9.x need VC++ 2015-2022.
- MySQL and PostgreSQL run as ordinary processes, are not registered as Windows services, and do not start at boot.
- Builds are not code-signed, so SmartScreen may warn when distributing the executable.

### Repository layout

```
MyEnv/                application source (WinUI 3, C#, XAML)
docs/screenshots/     screenshots used by this README
build.bat             publish the single-file executable
clean.bat             clean build output
README.md             bilingual documentation
```

### Screenshots

|  |  |
| --- | --- |
| <img src="docs/screenshots/overview.png" width="440" alt="Overview" /> | <img src="docs/screenshots/mysql-install.png" width="440" alt="Service installation" /> |
| **Overview**: running services and installed versions at a glance | **Service installation**: MySQL versions and download sources |
| <img src="docs/screenshots/java-install.png" width="440" alt="Language environments" /> | <img src="docs/screenshots/settings.png" width="440" alt="Settings" /> |
| **Languages**: manage multiple Java versions, switch environments, and inspect system environment info | **Settings**: appearance, hotkey, data root, and configuration directories |
