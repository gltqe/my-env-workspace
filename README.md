<p align="center">
  <img src="MyEnv/Assets/app.png" width="88" alt="MyEnv" />
</p>

<h1 align="center">MyEnv 开发环境管理工具</h1>

<p align="center">一个窗口，管理 Windows 上的常用开发服务与语言环境。</p>

[中文](#中文) · [English](#english)

---

## 中文

### 项目简介

MyEnv 是一个面向 Windows 的本地开发环境管理工具，使用 **WinUI 3 + Windows App SDK** 构建。它把 Nginx、MySQL 等常用服务和 Java 等语言环境集中到一个窗口里：下载安装、启动停止、切换版本、查看日志、修改配置，都可以在同一个界面完成。

这个项目也是一次 AI 主导开发的实践：从界面到核心逻辑主要由 AI 编写，作者负责需求定义、技术方案取舍和测试验收。

发布版是自包含的单文件 `MyEnv.exe`，下载即用，不需要安装 .NET 运行时或 Windows App SDK 运行时。

### 主要功能

- **安装与下载**：下载源切换、本地导入、后台安装、暂停 / 继续 / 取消、断点续传、大文件分段并发下载。
- **服务管理**：启动与停止、端口占用检测、进程重命名、卸载、多实例并存；启动前会校验端口和配置。
- **配置与日志**：Nginx 配置编辑器支持 include 文件、语法高亮、格式化、`nginx -t` 校验和保存并重载；日志查看器可调行数并自动刷新。
- **MySQL**：以普通用户进程运行，不注册 Windows 服务；端口、连接范围和 root 密码按版本独立设置，密码使用 Windows DPAPI 加密保存。
- **语言环境**：安装 OpenJDK 后可切换当前使用的版本，写入当前用户的 `JAVA_HOME` 和 `PATH`，并检测系统级设置是否覆盖用户变量。
- **外观与集成**：浅色 / 深色 / 跟随系统，Mica 与 Acrylic 窗口材质，系统托盘，全局快捷键，单实例运行。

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
| 服务 | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | 可用：多实例、初始化设置、root 密码管理 |
| 服务 | Redis | — | 菜单预留，暂不可用 |
| 语言 | Java（OpenJDK） | 21.0.2 / 17.0.2 | 可用：多版本安装、当前用户环境切换 |
| 语言 | Python / Rust | — | 菜单预留，暂不可用 |

下载来源：

- **Nginx**：`nginx.org` 官方源。
- **MySQL**：`cdn.mysql.com` 官方源（8.4.13 与 9.7.4 为 LTS，5.7.44 来自官方归档）。
- **Java**：OpenJDK（`jdk.java.net`）、Microsoft OpenJDK、Adoptium Temurin（GitHub）。
- Nginx、MySQL 和 Java 都支持从本地已解压的目录导入。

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
│  ├─ runtime-state.json        # Java 当前环境与 PATH 写入记录
│  └─ mysql-setup-drafts.json   # MySQL 初始化草稿（可选）
├─ cache/                       # 下载缓存与 .part 断点文件
├─ logs/                        # 应用日志 app.log
├─ services/                    # services/<组件>/<版本>
└─ languages/                   # languages/<组件>/<版本>
```

| 路径 | 说明 |
| --- | --- |
| `config/` | 保存应用设置、已安装的服务与语言记录；MySQL 初始化草稿也放在这里。 |
| `cache/` | 下载中的安装包和断点进度，重新安装同一版本时可继续下载。 |
| `logs/` | 应用运行日志 `app.log`。 |
| `services/` | Nginx、MySQL 的安装目录，按组件和版本分层。MySQL 的 `data`、`my.ini`、错误日志等都在对应版本的安装目录内。 |
| `languages/` | Java 等语言环境的安装目录，按组件和版本分层。 |
| `data-root.json` | 与 exe 同级；只有在设置中把数据根目录迁移到其他位置后才会生成。 |

几点说明：

- 备份或迁移时整体复制 `MyEnvHome` 即可保留全部状态；也可以在“设置 → 数据根目录”中迁移，并选择是否把 `MyEnv.exe` 一起移动。
- 迁移数据根目录前需要停止正在运行的服务；失败时会保留原目录继续使用。
- Java 环境切换会写入当前用户的 `JAVA_HOME` 和 `PATH`；如果系统级设置会覆盖用户变量，程序会请求管理员权限同步系统 `JAVA_HOME`。
- MySQL 的 root 密码使用 Windows DPAPI 加密保存，不会以明文写入配置文件。

### 已知限制

- 目前完整支持 Nginx、MySQL 和 Java；Redis、Python、Rust 仅为菜单预留。
- MySQL 8.4 / 9.7 要求安装路径只包含 ASCII 字符，中文路径下无法启动；5.7 不受此限制。
- MySQL 官方 ZIP 不带 Visual C++ 运行库：5.7 需要 VC++ 2013，8.x / 9.x 需要 VC++ 2015-2022。
- MySQL 以普通进程运行，不注册 Windows 服务，也不会开机自动启动。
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
| **概览**：运行状态、已安装版本和下载进度一目了然 | **服务安装**：多版本、下载源切换、暂停与断点续传 |
| <img src="docs/screenshots/java-install.png" width="440" alt="语言环境" /> | <img src="docs/screenshots/settings.png" width="440" alt="设置" /> |
| **语言环境**：OpenJDK 多版本安装与环境切换 | **设置**：外观、快捷键、数据根目录与配置目录 |

---

## English

### Introduction

MyEnv is a Windows desktop tool for managing local development environments, built with **WinUI 3 and the Windows App SDK**. It brings services such as Nginx and MySQL together with language runtimes such as Java into one window: install versions, start and stop services, switch environments, inspect logs, and edit configuration without leaving the app.

The project is also an experiment in AI-led development: most of the code, from the UI to the core logic, was written by AI, while the author defined requirements, made technical trade-offs, and handled testing and acceptance.

The published build is a self-contained single-file `MyEnv.exe`. Target machines do not need the .NET runtime or the Windows App SDK runtime installed.

### Highlights

- **Install and download**: switch download sources, import locally, install in the background, pause / resume / cancel, resume interrupted downloads, and download large files over parallel connections.
- **Service management**: start and stop, port conflict detection, process renaming, uninstall, and multiple instances; the port and configuration are validated before starting.
- **Configuration and logs**: the Nginx configuration editor resolves `include` files and supports syntax highlighting, formatting, `nginx -t` validation, and save-and-reload; the log viewer offers selectable line counts and automatic refresh.
- **MySQL**: runs as an ordinary user process and never registers a Windows service; port, connection scope, and root password are configured per version, and passwords are encrypted with Windows DPAPI.
- **Language environments**: install OpenJDK versions and switch the active one by writing the current user's `JAVA_HOME` and `PATH`, with detection of system-level settings that would shadow the user variables.
- **Appearance and integration**: light / dark / follow-system modes, Mica and Acrylic materials, system tray, global hotkey, and single-instance behavior.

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
| Service | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | Available: multiple instances, initialization settings, root password management |
| Service | Redis | — | Menu placeholder, not available yet |
| Language | Java (OpenJDK) | 21.0.2 / 17.0.2 | Available: multiple versions, active environment switching |
| Language | Python / Rust | — | Menu placeholder, not available yet |

Download sources:

- **Nginx**: the official `nginx.org` source.
- **MySQL**: the official `cdn.mysql.com` source (8.4.13 and 9.7.4 are LTS builds; 5.7.44 comes from the official archives).
- **Java**: OpenJDK (`jdk.java.net`), Microsoft OpenJDK, and Adoptium Temurin (GitHub).
- Nginx, MySQL, and Java also support importing from an already-extracted local folder.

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
│  ├─ runtime-state.json        # active Java environment and PATH bookkeeping
│  └─ mysql-setup-drafts.json   # optional MySQL setup drafts
├─ cache/                       # download cache and .part resume files
├─ logs/                        # application log (app.log)
├─ services/                    # services/<component>/<version>
└─ languages/                   # languages/<component>/<version>
```

| Path | Purpose |
| --- | --- |
| `config/` | Application settings plus installed service and language records; the encrypted MySQL setup draft is also kept here. |
| `cache/` | In-progress installers and resume state, so the same version can continue downloading later. |
| `logs/` | Application log `app.log`. |
| `services/` | Nginx and MySQL install directories, grouped by component and version. Every MySQL `data` directory, `my.ini`, and error log stays inside its version's install directory. |
| `languages/` | Java and other language runtime install directories, grouped by component and version. |
| `data-root.json` | Sits next to the executable and is created only after the data root is moved elsewhere in Settings. |

Notes:

- Copying `MyEnvHome` is enough to back up or move the complete state. You can also migrate it from Settings → Data root and optionally move `MyEnv.exe` together with it.
- Running services must be stopped before the data root is migrated; if migration fails, the original directory is kept and remains in use.
- Switching Java environments writes the current user's `JAVA_HOME` and `PATH`; when a system-level setting would shadow them, MyEnv requests administrator rights to synchronize the system `JAVA_HOME`.
- MySQL root passwords are encrypted with Windows DPAPI and never stored in plain text.

### Known limitations

- Nginx, MySQL, and Java are fully supported; Redis, Python, and Rust are menu placeholders only.
- MySQL 8.4 / 9.7 require an ASCII-only install path and cannot start from a Chinese path; 5.7 is unaffected.
- The official MySQL ZIPs do not bundle the Visual C++ runtime: 5.7 needs VC++ 2013, while 8.x / 9.x need VC++ 2015-2022.
- MySQL runs as an ordinary process, is not registered as a Windows service, and does not start at boot.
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
| **Overview**: running state, installed versions, and download progress at a glance | **Service installation**: multiple versions, download sources, pause and resume |
| <img src="docs/screenshots/java-install.png" width="440" alt="Language environments" /> | <img src="docs/screenshots/settings.png" width="440" alt="Settings" /> |
| **Languages**: install multiple OpenJDK versions and switch environments | **Settings**: appearance, hotkey, data root, and configuration directories |
