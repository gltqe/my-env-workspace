<p align="center">
  <img src="MyEnv/Assets/app.png" width="88" alt="MyEnv" />
</p>

<h1 align="center">MyEnv 开发环境管理工具</h1>

<p align="center">本地开发环境管理器，一键安装配置本地服务，多版本自由切换。</p>

[中文](README.md) · [English](README_EN.md)

---

## 项目简介

MyEnv 是一个面向 Windows 的本地开发环境管理工具，使用 **WinUI 3 + Windows App SDK** 构建。它把 Nginx、MySQL、PostgreSQL 等服务与 Java、Node.js 等语言运行时集中到一个窗口：一键安装与卸载、多版本并存，启动停止、环境切换、日志和配置编辑都可以在应用内完成。

这个项目也是一次 AI 主导开发的实践：从界面到核心逻辑主要由 AI 编写，作者负责需求定义、技术方案取舍和测试验收。

发布版是自包含的单文件 `MyEnv-<版本号>.exe`（如 `MyEnv-0.0.2.exe`），下载即用，不需要安装 .NET 运行时或 Windows App SDK 运行时。

## 主要功能

- **安装与下载**：版本和下载地址来自可在线更新的 JSON 清单，支持 GitHub、Gitee、自定义在线地址或本地 JSON 文件，启动后后台刷新并自动保留上次成功缓存；支持后台安装、暂停 / 继续 / 取消、断点续传和大文件分段并发下载，取消时自动清理对应缓存。版本较多的语言提供版本号搜索、已安装筛选和分页（每页 5 条，按清单顺序）。
- **缓存保留**：安装包缓存可设为立刻删除、保留 3 / 7 / 30 / 150 天或永久，每次启动时在后台清理过期缓存，不使用定时任务。
- **服务管理**：支持启动停止、端口占用检测、卸载和多实例并存，启动前校验端口与配置，卸载时一并清理安装目录、初始化设置和下载缓存。MySQL / PostgreSQL / Redis 的“常用配置”以独立窗口集中修改常用参数，服务运行时会自动重启验证。
- **概览与快捷启动**：概览页汇总运行中的服务、已安装服务 / 语言版本数量，并显示运行中服务的 CPU 与内存占用以及 `MyEnvHome` 占用的磁盘空间；可把已安装的服务添加到“快捷启动”，在概览页一键启动 / 停止、查看资源占用或跳转到管理页面。
- **配置与日志**：配置编辑器支持语法高亮、格式化、`Ctrl+F` 查找、校验和保存，Nginx 配置会递归解析 include 并运行 `nginx -t`；日志查看器可调行数并自动刷新。
- **MySQL**：以普通用户进程运行，不注册 Windows 服务；端口、连接范围和 root 密码按版本独立设置，密码使用 DPAPI 加密，常用配置表单可集中修改端口、密码、连接数、字符集等参数。
- **PostgreSQL**：使用 EnterpriseDB 官方 Windows x64 ZIP，以普通用户进程运行；支持 initdb 初始化、自定义超级用户名、连接范围与密码管理（DPAPI 加密）、常用配置表单（含改名）和日志查看。
- **Redis**：使用 redis-windows 社区构建，支持启停、端口修改、密码管理、配置编辑和日志查看，可一键打开连接当前实例的 redis-cli；常用配置表单支持端口检测、RDB 快照规则逐条增删等。
- **文件服务（FTP / WebDAV）**：左侧菜单新增“文件服务”分组，提供进程内 FTP 与 WebDAV 服务器（参考 daen-env 的实现，基于 FubarDev.FtpServer 与 NWebDav），无需下载安装。支持启动停止、端口 / 监听地址 / IPv6、服务器根目录、协议专属配置（FTP 最大连接数、空闲超时、被动端口范围；WebDAV 访问路径前缀、匿名只读）；支持多账号、按用户配置根目录与读写 / 只读权限、修改原始 JSON 配置和连接信息复制。用户管理打开后直接选中并显示账号详情，支持新增 / 保存 / 删除；运行日志使用独立可拖动窗口，默认实时刷新，可调整显示行数、清空日志或打开日志目录。服务运行中保存配置会自动重启验证，失败自动回滚。
- **语言环境**：Java 提供 OpenJDK / OracleJDK / ZuluJDK 三个独立来源菜单，与 Node.js 一样支持多版本并存和一键切换；环境切换只写当前用户的 `JAVA_HOME` / `PATH`，不修改系统级设置；Node.js 自带 npm，并支持 npm 安装源一键切换。
- **GitHub 代理**：在“设置 → 下载配置”中“使用 GitHub 代理”默认勾选（默认使用 `gh-proxy.org` 主线，可选下拉框中的 `v4` / `v6` / `cdn` 线路），只作用于 GitHub 地址；安装包下载和托管在 GitHub 的清单共用代理，Gitee、本地文件及其他地址直连。
- **按需管理员权限**：写入类操作先无副作用探测实际读写权限；权限不足且尚未提权时会询问“当前操作需要管理员权限，是否同意以管理员身份重新运行本软件？”，同意后自动退出并以管理员身份重启回到原页面，不自动重复刚才的操作；取消 UAC 则留在当前实例。启动阶段发现数据根目录不可写也会先询问。
- **外观与集成**：浅色 / 深色 / 跟随系统、Mica 与 Acrylic 材质、系统托盘、全局快捷键、单实例运行，功能说明以小问号悬停提示呈现。

## 快速开始

### 使用发布版

1. 获取发布版 `MyEnv-<版本号>.exe`（Releases 页面或自行构建）。
2. 双击运行，无需安装 .NET 运行时或 Windows App SDK 运行时。
3. 首次启动会在 exe 旁创建数据根目录 `MyEnvHome`。
4. 进入对应的服务或语言页面，选择版本并安装，然后即可启动服务或切换环境。

### 从源码构建

环境要求：

- Windows 10 1809（10.0.17763）或更高版本，仅支持 x64。
- .NET 10 SDK（10.0.4xx）；不需要 Visual Studio。
- Windows App SDK 通过 NuGet 自动还原。

在仓库根目录双击 `build.bat`，脚本会以 Release、x64、自包含、单文件的方式发布，产物位于：

```
build\MyEnv-0.0.2.exe
```

文件名中的版本号自动取自 `MyEnv\MyEnv.csproj` 的 `<Version>`（当前为 `0.0.2`），无需修改脚本。

开发时也可以直接运行：

```bat
dotnet build MyEnv\MyEnv.csproj -c Debug
dotnet run --project MyEnv\MyEnv.csproj
```

`clean.bat` 用于清理 `MyEnv\bin`、`MyEnv\obj` 和构建产物。

## 服务与语言支持

| 类别 | 组件 | 支持版本 | 状态与能力 |
| --- | --- | --- | --- |
| 数据库 | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | 可用：多实例、初始化设置、root 密码管理、常用配置表单 |
| 数据库 | PostgreSQL | 18.7 / 17.12 / 16.16 / 15.20 | 可用：多实例、initdb 初始化、自定义超级用户名、超级用户密码管理、连接范围、常用配置表单（含改名）、配置编辑、日志查看 |
| 数据库 | Redis | 6.2.24 / 7.4.11 / 8.10.3 | 可用：启动停止、端口修改、密码管理、常用配置表单、redis-cli、配置编辑、日志查看 |
| Web 服务 | Nginx | 1.30.6 / 1.28.3 | 可用：启动停止、端口修改、配置编辑、日志查看 |
| 文件服务 | FTP | 内置（进程内） | 可用：启停、端口与监听地址、根目录、最大连接数 / 空闲超时 / 被动端口范围、多账号与独立根目录、只读权限、配置编辑、日志 |
| 文件服务 | WebDAV | 内置（进程内） | 可用：启停、端口与监听地址、访问路径前缀、根目录、匿名只读、多账号与独立根目录、只读权限、配置编辑、日志 |
| 语言 | Java（OpenJDK / OracleJDK / ZuluJDK） | OpenJDK：25.0.2 / 23.0.2 / 22.0.2 / 21.0.2 / 17.0.2 / 11.0.2 / 9.0.4；OracleJDK：25.0.5 / 21.0.12.1 / 17.0.12；ZuluJDK：25.0.5.1 / 21.0.13.1 / 17.0.21.1 / 11.0.33.1 / 8.0.514（均来自在线清单） | 可用：三个独立子菜单、多版本安装、当前用户环境切换、版本搜索与分页 |
| 语言 | Node.js（含 npm） | 8 个版本（26.13.1 ~ 12.22.12） | 可用：多版本安装、PATH 切换、npm 版本展示、npm 安装源切换、版本搜索与分页 |
| 语言 | Python / Rust | — | 菜单预留，暂不可用 |

版本与下载地址统一维护在仓库的 `catalog/download-catalog.json` 中（格式见 [docs/catalog-format.md](docs/catalog-format.md)）：

- 程序启动后会在后台读取在线清单；默认来源是 GitHub，可在“设置 → 下载配置”切换到 Gitee、自定义在线 JSON 地址或本地 JSON 文件，并手动刷新。
- 获取失败时继续使用上次成功的本地缓存并给出提示；首次没有缓存时会提示重试或更换清单来源。
- 开启 GitHub 代理后，GitHub 上的清单和安装包下载会按所选线路加上 `gh-proxy.org` 前缀（可选 `v4.gh-proxy.org` / `v6.gh-proxy.org` / `cdn.gh-proxy.org`，默认第一条线路）；Gitee、本地文件和其他非 GitHub 地址不走代理。
- Nginx、MySQL、PostgreSQL、Redis、OpenJDK / OracleJDK / ZuluJDK、Node.js 的版本条目都在同一份清单中维护；新增或下架版本只需更新清单，不需要重新发布程序。

## 系统配置目录

发布版默认以 exe 所在目录为基准，所有数据集中放在 `MyEnvHome` 中：

```
MyEnv-0.0.2.exe
data-root.json                  # 仅移动数据根目录后生成，记录当前位置
MyEnvHome/
├─ config/                      # 设置与安装记录
│  ├─ settings.json             # 界面、数据根目录、快捷键、菜单等设置
│  ├─ installed-services.json   # 已安装服务实例
│  ├─ installed-languages.json  # 已安装语言版本
│  ├─ runtime-state.json        # Java / Node.js 当前环境与 PATH 写入记录
│  ├─ download-catalog-cache.json  # 上次成功获取的在线清单缓存
│  ├─ mysql-setup-drafts.json   # MySQL 初始化草稿（可选）
│  ├─ postgresql-setup-drafts.json  # PostgreSQL 初始化草稿（可选）
│  ├─ ftp.json                  # FTP 配置与账号（首次使用时生成）
│  └─ webdav.json               # WebDAV 配置与账号（首次使用时生成）
├─ cache/                       # 下载缓存与 .part 断点文件
├─ logs/                        # 应用日志 app.log、ftp.log、webdav.log
├─ services/                    # services/<组件>/<版本>
├─ languages/                   # languages/<组件>/<版本>
└─ file-servers/                # FTP / WebDAV 默认根目录（ftp/root、webdav/root）
```

| 路径 | 说明 |
| --- | --- |
| `config/` | 保存应用设置、已安装的服务与语言记录、在线清单缓存、FTP / WebDAV 配置与账号（`ftp.json` / `webdav.json`）；MySQL / PostgreSQL 的初始化草稿也放在这里。 |
| `cache/` | 下载完成的安装包、下载中的文件和断点进度，重新安装同一版本时可继续下载；过期缓存会按“设置 → 缓存”的保留时间在启动时清理。 |
| `logs/` | 应用运行日志 `app.log`，以及进程内文件服务器日志 `ftp.log` / `webdav.log`。 |
| `services/` | Nginx、MySQL、PostgreSQL、Redis 的安装目录，按组件和版本分层。MySQL 的 `data`、`my.ini`、错误日志，PostgreSQL 的 `data`（含 `postgresql.conf`、`pg_hba.conf`）和 `data/log`，以及 Redis 的 `redis.conf`、`data`、`logs` 都在对应版本的安装目录内。 |
| `languages/` | Java、Node.js 等语言环境的安装目录，按组件和版本分层。 |
| `file-servers/` | FTP / WebDAV 默认文件根目录（`ftp/root`、`webdav/root`）；在“常用配置”中也可以改到任意绝对路径。 |
| `data-root.json` | 与 exe 同级；只有在设置中把数据根目录迁移到其他位置后才会生成。 |

几点说明：

- 备份或迁移时整体复制 `MyEnvHome` 即可保留全部状态；也可以在“设置 → 数据根目录”中迁移，并选择是否把程序文件（`MyEnv-<版本号>.exe`）一起移动。
- 安装包缓存的保留时间在“设置 → 缓存”中调整。程序只在每次启动时后台检查一次，不常驻运行；删除缓存不会影响已安装的服务和配置，需要时可以重新下载。
- 迁移数据根目录前需要停止正在运行的服务；失败时会保留原目录继续使用。
- Java / Node.js 环境切换只写当前用户的 `JAVA_HOME` 和 `PATH`，不修改任何系统级设置。Windows 会优先读取系统 `PATH`，如果你自己在系统变量或用户变量里配置过其他 `node.exe` / `java.exe` 路径（例如 nvm 链接目录、其他 JDK），切换后实际生效的可能仍是旧版本；MyEnv 会在切换结果中提示，需要你按下方“环境变量切换说明”手动删除这些条目。
- npm 安装源保存在当前用户的 `.npmrc` 中，不修改项目内的配置。
- MySQL 的 root 密码使用 Windows DPAPI 加密保存，不会以明文写入配置文件。
- PostgreSQL 的超级用户密码同样使用 Windows DPAPI 加密保存（`data` 目录内的凭据文件），不会以明文写入配置文件；`pg_hba.conf` 只保存密码认证方式，不保存密码本身。
- MySQL / PostgreSQL 常用配置中的“仅保存账号记录”只更新 MyEnv 本机保存的密码（PostgreSQL 还包括超级用户名）记录，不连接数据库，也不会修改数据库中的实际账号；请确保填写内容与数据库中的实际值一致，否则后续管理操作会登录失败。
- Redis 的密码按 Redis 自身机制保存在 `redis.conf` 的 `requirepass` 中（明文），请限制安装目录和配置文件的访问权限。
- 安装、卸载、启停服务、修改端口 / 配置 / 密码、切换语言环境、迁移数据根目录或程序位置前都会先探测实际权限；权限不足时可按提示以管理员身份重启，重启只回到原页面，不会自动重做操作。提权重启不会停止已经运行的服务，未完成任务和下载断点会保留在原来的缓存位置。

## 环境变量切换说明

MyEnv 切换 Java / Node.js 版本时，只会修改**当前用户**的环境变量：

- **Java**：设置当前用户的 `JAVA_HOME`，并把该版本的 `bin` 目录放到用户 `PATH` 最前面，同时清理本程序之前写入的旧路径。
- **Node.js**：把该版本的安装目录放到用户 `PATH` 最前面（`node.exe`、`npm.cmd` 都在版本目录根下），npm 随 Node.js 一起切换。

Windows 读取环境变量时，**系统级 `PATH` 永远排在用户 `PATH` 前面**。如果你以前在“系统变量”中手动配置过 `node.exe` / `java.exe` 的路径（例如 nvm 目录、其他 JDK 的 `bin`），即使 MyEnv 切换成功，命令行里实际运行的仍会是系统路径里的旧版本。MyEnv 不会修改系统级环境变量，需要你自己删除这些条目：

1. 按 `Win + R`，输入 `sysdm.cpl` 并回车；
2. 打开“高级”→“环境变量”；
3. 在“系统变量”（以及“用户变量”，如果你在那里也配置过）中选中 `Path`，点击“编辑”；
4. 删除你自己添加的 Node.js / Java 相关条目（例如 `D:\develop\nvm\nodejs`、某个 JDK 的 `bin` 目录），保留 MyEnv 写入的那一条，点击“确定”保存；
5. 已经打开的终端、命令提示符、PowerShell 和 IDE 需要重新打开，才会读取到新的环境变量。

## 已知限制

- 目前完整支持 Nginx、MySQL、PostgreSQL、Redis、FTP、WebDAV、Java 和 Node.js；Python、Rust 仅为菜单预留。
- FTP / WebDAV 为进程内服务（随 MyEnv 启动 / 停止，不注册 Windows 服务），没有独立版本；默认监听 `127.0.0.1`，默认账号 `admin / admin`，请及时在“用户管理”中修改密码。FTP / HTTP Basic 认证需要明文校验，账号密码以明文保存在 `config/ftp.json`、`config/webdav.json` 中，请勿分享这些配置文件。
- WebDAV 监听非本机地址（如 `0.0.0.0`）时由 `HttpListener` 承载，可能受 Windows URL ACL 限制而需要管理员权限；仅本机使用保持 `127.0.0.1` 即可。
- Redis 使用社区维护的 `redis-windows` 构建，并非 Redis 官方 Windows 版本。
- MySQL 所有支持版本（5.7 / 8.4 / 9.7）都要求安装路径只包含 ASCII 字符，中文路径下无法完成初始化或启动；安装时会提示更换目录或迁移 `MyEnvHome`。
- PostgreSQL 的 initdb 和密码文件在中文路径下不可靠，因此所有支持版本都要求安装路径只包含 ASCII 字符。
- MySQL 官方 ZIP 不带 Visual C++ 运行库：5.7 需要 VC++ 2013，8.x / 9.x 需要 VC++ 2015-2022。
- MySQL 和 PostgreSQL 都以普通进程运行，不注册 Windows 服务，也不会开机自动启动。
- OracleJDK 目前提供官方公开直链的 17 / 21 / 25；Oracle JDK 8 / 11 的官方 ZIP 下载需要 Oracle 登录，未加入内置清单；ZuluJDK 提供 8 / 11 / 17 / 21 / 25 的 Windows x64 ZIP。
- 从旧版本升级时会自动移除不再支持的本地导入记录和旧 Java 安装记录，只删除应用内记录，不删除磁盘上的旧目录或用户文件。
- 未做代码签名，分发给其他用户时可能出现 SmartScreen 提示。

## 仓库结构

```
MyEnv/                应用源码（WinUI 3、C#、XAML）
catalog/              在线版本清单（download-catalog.json）
docs/                 文档与截图（catalog-format.md 为清单格式说明）
build.bat             发布单文件 exe
clean.bat             清理编译产物
README.md             中文文档
README_EN.md          英文文档
```

## 系统截图

|  |  |
| --- | --- |
| <img src="docs/screenshots/overview.png" width="440" alt="概览" /> | <img src="docs/screenshots/mysql-install.png" width="440" alt="服务安装" /> |
| **概览**：运行中的服务、已安装版本统计一目了然 | **服务安装**：MySQL 多版本列表与在线清单状态 |
| <img src="docs/screenshots/java-install.png" width="440" alt="语言环境" /> | <img src="docs/screenshots/settings.png" width="440" alt="设置" /> |
| **语言环境**：三个 Java 来源菜单、多版本环境切换与系统环境信息 | **设置**：外观、快捷键、数据根目录、下载配置 |
