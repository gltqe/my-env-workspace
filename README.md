# MyEnv 开发环境管理工具

MyEnv 是一个面向 Windows 的本地开发环境管理工具，使用 WinUI 3 + Windows App SDK 构建。它把常用的服务组件和语言环境集中到一个窗口里管理：安装版本、启动与停止服务、切换 Java 环境、查看日志、修改配置，并支持系统托盘与全局快捷键。

发布版是一个自包含的单文件 `MyEnv.exe`，目标电脑不需要安装 .NET 运行时或 Windows App SDK 运行时。

## 当前支持

| 类别 | 组件 | 版本 | 状态 |
| --- | --- | --- | --- |
| 服务 | Nginx | 1.30.6 / 1.28.3 | 可用 |
| 服务 | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | 可用 |
| 服务 | Redis | - | 菜单预留，暂不可用 |
| 语言环境 | Java（OpenJDK） | 21.0.2 / 17.0.2 | 可用 |
| 语言环境 | Python / Rust | - | 菜单预留，暂不可用 |

## 功能

### 概览

- 汇总正在运行的服务数、已安装服务版本数、已安装语言版本数三项数据。
- 仅列出正在运行的服务实例，可直接一键停止。
- 有安装任务在运行或暂停时显示“正在下载”区块：组件、版本、状态与进度（最多 3 条），点“查看全部”进入下载页。
- 安装任务在后台完成或版本列表发生变化时，概览会自动刷新，不需要切换页面。
- 可打开服务安装目录，或跳转到对应组件页面。

### 下载中心

- 左侧导航新增一级“下载”菜单（位于“语言”分组之后），菜单项上的徽标显示正在运行和已暂停的任务数量，切到其他页面也能看到还有下载在进行。
- 集中列出所有运行中、已暂停和失败的任务：组件、版本、来源、状态、进度与速度；可直接暂停 / 继续、取消（失败任务显示为“移除”）、失败后重新下载。
- 完成或取消的任务不会留在下载页；完成的安装在服务 / 语言页显示为“已安装”。

### 服务管理（Nginx）

- 左侧按版本列出已安装实例（版本、状态、端口），安装按钮固定在侧栏底部；Nginx 名称旁提供官网按钮，可直接打开官方下载页面。
- 启动 / 停止服务；启动前会检查端口占用和配置合法性。
- 内联修改监听端口，带端口占用检测；冲突时显示占用进程名称和 PID。
- 打开配置编辑器修改 Nginx 配置，支持语法高亮、格式化、保存以及保存并重载（见下节）。
- 日志查看器在独立窗口中打开，可拖动标题栏移动、调整窗口大小；支持选择行数（100 / 200 / 500 / 1000 / 2000）并定时刷新，可查看错误日志和访问日志。刷新时只在内容变化后更新文本：停留在底部会自动跟随最新日志，向上翻看历史时保持当前滚动位置，不会被拉回。日志和配置编辑器的滚动条都能到达内容最末端，不会在底部或右侧少一截。
- 详情卡片显示当前实例使用的可执行文件名。服务停止后点击“修改进程名”可以重命名它（例如 `nginx-8080.exe`），任务管理器中就能区分多个 Nginx 实例；新名称会写入安装记录，启动、停止、配置校验和日志都按新名称执行。重命名只改主程序文件名，不影响配置、日志和 PID 文件。服务运行中按钮仍可点击，会明确提示“请先停止服务”，而不是直接置灰。
- 卸载前先停止服务，再删除安装目录；如果它是当前运行实例，会一并清理进程。通过“直接使用原目录”导入的实例只删除安装记录，不删除原目录。

### 服务管理（MySQL）

- 支持 8.4.13、9.7.4、5.7.44 三个版本，官方下载源为 `cdn.mysql.com`（8.4.13 与 9.7.4 为 LTS 版本，5.7.44 来自官方 archives）。
- MySQL 以**普通用户进程**运行：MyEnv 直接启动 `mysqld`，不执行 `mysqld --install`、不注册 Windows 服务，也不使用 `net start`。这里的“不依赖 Windows”是指不依赖 Windows 服务管理器（SCM），不是不用 Windows。
- MySQL 的初始化设置按版本独立：每个版本行会显示该版本自己的端口、连接范围和密码状态，点“设置”可以提前配置，各版本互不影响；已安装、正在安装或已暂停的版本会禁用该按钮，避免与进行中的任务冲突。点“安装”时优先直接使用已保存的设置，不再弹窗；只有从未配置过、或保存的端口已被其他程序 / 版本占用时，才会弹出该版本的设置对话框，并用警示色说明端口冲突与预选的新端口。再次打开“设置”时，对话框会原样载入该版本保存的端口、连接范围与密码状态，并在顶部显示“已载入设置：…（保存时间）”；即使保存的端口暂时被占用，也会按原值显示并只在对话框内提示，不会悄悄换成别的端口。设置保存在数据根目录的 `config/mysql-setup-drafts.json`，密码用 DPAPI 加密后保存，不会以明文写入配置。
- 三项初始化设置都是可选的：
  - **端口**留空时从 3306 起自动分配空闲端口；安装完成后版本行会显示实际分配到的端口，不再停留在“端口自动分配”。填写后如果被占用，安装会取消并显示占用进程。
  - **root 密码**留空时生成 16 位随机强密码，弹窗显示并先复制到剪贴板，确认后才开始安装；取消则整次安装不启动。
  - **连接范围**默认为“仅本机”。
- 首次安装会初始化 `data` 目录并写入上述 root 密码；连接范围的含义：
  - **仅本机**：只保留 `root@localhost`，并删除可能存在的 `root@'%'`；
  - **任意主机**：额外创建并授权 `root@'%'`，允许远程连接，请只在明确需要时使用。
- 安装包或本地目录会先核对程序文件版本，与选择的版本不一致时直接取消安装；首次初始化设置密码后，还会用 `SELECT VERSION()` 核对服务器实际版本，不一致时取消并清理本次生成的 `data`。MySQL 的版本详情只保留运行状态、监听端口、安装来源、安装时间和安装目录，不再显示可执行文件、程序文件版本、初始化服务器版本、连接范围或连接命令。
- 多个 MySQL 实例同时运行时，请按服务页显示的端口连接：不指定 `-P` 时客户端默认连 3306，可能连到另一个实例，从而查到错误的版本。Navicat 等图形客户端要为每个连接单独检查端口，两个连接都填同一个端口就会都连到同一实例；连接后可执行 `SELECT @@version, @@port, @@datadir;` 核对服务器版本、端口和数据目录。
- 安装凭据使用 Windows DPAPI（当前用户）加密后保存在安装目录的 `data` 内；安装页草稿另保存一份加密副本到 `config/mysql-setup-drafts.json`，只用于下次打开时回填表单。服务页的“root 密码”按钮集中处理密码：已保存的密码以只读方式显示，并可一键复制；“仅保存记录”只更新本机加密记录，不连接数据库，适用于你已经在其他工具里改过数据库密码、只想让 MyEnv 记住新密码的情况；“同步修改数据库密码”会真正修改数据库，服务未启动时会先自动启动，修改完成后再恢复为停止状态。
- 5.7 使用 `mysql_native_password`，8.4 / 9.7 使用 `caching_sha2_password`；对应的 SQL 由程序按版本选择，用户不需要记忆差异。
- 启动、停止、端口修改和错误日志查看与 Nginx 一致。启动时会边等边读错误日志：从 `ready for connections` 读取实际监听端口，端口与配置不一致、出现致命错误、进程提前退出或连续 20 秒既无日志也无监听时立即失败并说明原因，不必等满 60 秒；修改端口会替换配置中所有 `port=` 项，不会因为重复的 `[mysqld]` 造成界面端口与实际端口不一致。停止时优先用 `mysqladmin shutdown` 正常关闭 InnoDB，失败才强制结束进程树。
- `my.ini` 由程序按版本生成（官方 ZIP 不带配置）。8.x 会写入 `mysqlx=0` 关闭默认的 33060 X Protocol 端口，避免多个实例冲突。读取配置时会自动识别并去掉 UTF-8 BOM、把 UTF-16 转成 UTF-8 无 BOM 再写回，避免 MySQL 因首行 BOM 报 `Found option without preceding group` / `Fatal error in defaults handling`。配置编辑器对 MySQL 只显示一个 `my.ini`，按钮为“保存并重启”；8.x / 9.x 保存后会先执行 `--validate-config`，失败时自动还原原配置；首次安装也会在初始化数据目录之前先校验配置，不合法时直接取消安装，不会留下半初始化的 `data`。
- 卸载先停止进程，再删除安装目录。`data`、`my.ini`、错误日志和加密密码都在目录内，删除后不残留 Windows 服务、注册表、环境变量或外部数据。通过“直接使用原目录”导入的实例只删除记录，不删除用户文件。
- 本地导入的目录若已经包含初始化后的 `data`，会保留原数据与 root 密码；连接范围按“未知”处理（详情中不再显示），之后可以通过“root 密码 → 同步修改数据库密码”重新设置。
- 下载地址：8.4.13 使用 `https://cdn.mysql.com//Downloads/MySQL-8.4/mysql-8.4.13-winx64.zip`；9.7.4 使用 `https://cdn.mysql.com//Downloads/MySQL-9.7/mysql-9.7.4-winx64.zip`；5.7.44 使用 `https://cdn.mysql.com/archives/mysql-5.7/mysql-5.7.44-winx64.zip`。没有找到可信、稳定的第三方 Windows 二进制源，因此当前只提供官方源。
- 所有 MySQL 运行文件（`data`、`my.ini`、错误日志、运行凭据）都固定放在安装目录内（默认是 `MyEnvHome\services\mysql\<版本>`），不会写到系统目录或用户目录；安装页的加密草稿副本位于数据根目录的 `config/`。错误日志写入 `data\<计算机名>.err`，可直接在“查看日志”中打开。
- MySQL 8.4 / 9.7 要求安装路径只包含 ASCII 字符。默认安装路径含中文时，点击安装会先弹出提示，提供三种处理方式：更换一个英文安装目录（只影响这一个版本）、把整个 `MyEnvHome` 迁移到英文路径，或仍然使用当前目录继续安装。不选择目录也能直接继续，程序不会强制阻断。5.7 不受该限制，不会弹出提示。详见下文“MySQL 与中文路径”。

### 配置编辑器（Nginx）

- 在独立窗口中打开，可拖动标题栏移动、调整窗口大小，也可以同时打开多个编辑窗口；主窗口退出时会一并关闭。
- 自动读取主配置里的 `include` 指令，左侧列出主配置和所有被包含的配置文件。相对路径按主配置文件所在目录解析，同时支持绝对路径、`*` / `?` 通配符以及多层嵌套 include；同一文件只列出一次。
- 同时扫描推荐配置目录（例如 `conf`）中尚未被 include 的 `.conf` 文件，用警示图标和“未加载”标记展示，避免用户新建文件后却找不到。未加载文件不会被 Nginx 读取，页脚会提示需要先加入主配置的 include 才会生效。
- 保存成功后会重新扫描主配置的 include：刚加入配置的文件会立即从“未加载”变为已加载，不需要关闭窗口或手动刷新；保存时不会重新读取文件，正在输入的内容不会被覆盖。
- 支持新建、删除和刷新配置文件。新建时可从推荐的配置目录中选择位置，并填写文件名；如果新文件还没有被 include，编辑器会提示需要手动把它加入配置。
- 切换文件时不会弹出保存提示：每个文件都会保留自己的草稿内容、光标位置和撤销 / 重做历史，切回来时原样恢复。左侧列表会复用已有条目就地更新，切换和刷新时不会闪烁或跳动。只有关闭编辑窗口时才统一检查所有文件，列出未保存的文件并让用户选择“全部保存”“放弃修改”或“取消”。
- 编辑快捷键：`Ctrl + S` 保存、`Ctrl + Z` 撤销、`Ctrl + Shift + Z` 或 `Ctrl + Y` 重做、`Ctrl + D` 复制当前行（有选中内容时复制选中范围覆盖的整行并插入到下方）、`Ctrl + C` / `Ctrl + X` 复制 / 剪切。复制内容统一转换为 `\r\n` 换行的纯文本，撤销 / 重做由编辑器自己维护，语法高亮不会混入历史步骤。
- 撤销按“文本编辑”记录而不是整篇文件快照：连续输入会合并成一步（停顿约 0.5 秒、换行、切换文件或点击其他位置时分组结束），撤销只回退对应的那一小段修改，和记事本的习惯一致；每个文件各自保留撤销 / 重做历史。
- 未保存状态显示在左侧文件列表中对应文件的强调色圆点上，保存后圆点立即消失；圆点只反映当前草稿是否真的和已保存内容不同，切换或删除文件时不会短暂闪现。窗口底部只显示当前文件的完整路径，过长时自动省略。
- 选中文本时不再出现粗体 / 斜体 / 下划线工具栏（这是 RichEditBox 自带的富文本浮层，已关闭）；右键菜单改为纯文本的撤销、重做、剪切、复制、粘贴。
- 保存、格式化等操作结果以窗口顶部的浮动提示显示，自动消失，不占用编辑区布局，也不会让编辑区跳动。
- 粘贴统一按纯文本处理，不会把网页、图片等富文本格式带进配置编辑器；单次粘贴超长内容会被拒绝，超大配置文件会自动跳过着色，优先保证编辑流畅。文本同步改为低优先级延迟合并，选中文本时不再整篇读取内容，只记录选区；拖动选择期间也会暂缓语法着色，选择结束后再恢复，整体拖选更跟手。
- 保存前先用 `nginx -t` 校验整份配置，失败时还原修改前的文件并显示 Nginx 的错误输出，不会留下半份配置；校验失败的新建文件会被删除。
- “保存并重载”会在保存成功后执行 `nginx -s reload` 平滑重载；服务未运行时会提示保存成功、启动后自动生效。
- 格式化与语法高亮一样按组件使用独立策略：Nginx 按花括号层级重新缩进，并把指令之间的连续空格 / 制表符统一成一个空格、压缩连续空行；MySQL 按 `[节名]` 与 `key=value` 整理，保留注释和选项顺序；Redis 暂用纯文本策略。

### 语言环境（当前为 Java）

- 左侧按版本列出已安装的 JDK，标记当前使用的版本。
- 安装 OpenJDK 后询问是否立即切换，不会擅自修改环境变量。
- 切换环境时写入**当前用户**的 `JAVA_HOME`，并把该版本的 `bin` 目录放到用户 `PATH` 的前面，确保新开的 `cmd` 执行 `java -version` 时得到所选版本。
- 如果系统中存在优先级更高的设置会盖住用户变量（例如系统级 `PATH` 直接写了别的 JDK、或系统 `JAVA_HOME` 展开到旧版本），会在写入前检测并请求管理员权限，把系统 `JAVA_HOME` 同步到同一版本；系统 `PATH` 中的旧 JDK 条目会被提示，由用户决定是否手动清理。取消 UAC 授权时整次切换中止，用户变量保持原样，不会出现只改了一半的情况。
- 卸载当前使用中的版本时，先恢复/清理系统与用户环境变量，再删除目录。
- 页面会检测系统中已有的 Java 环境并展示。

### 安装与下载

- 安装来源与可用版本合并在同一张卡片里：顶部一行选择“下载安装”或“本地导入”，右侧是下载源下拉框（图标 + 名称 + 来源站点）；下面显示该来源的类型与说明、官网入口，再直接列出可用版本。来源只是版本的筛选条件，不需要在两张卡片之间来回对照。版本列表保留“推荐”“已安装”标记；当前来源没有的版本会显示“该源暂无”，切换来源后自动刷新可用状态。
- 安装来源支持两种方式：
  - **从下载源安装**：下拉框列出该组件的所有下载源，选中后说明行会标出来源类型——官方、厂商、GitHub 或镜像，并可直接打开官网发布页。同名版本在不同来源下可能都有提供；每个来源对应自己的下载直链。官方源特指软件官网发布（例如 Nginx 的 `nginx.org`）；同一个组件可以配置多个来源，方便在某个源不可用时切换。安装包由 MyEnv 下载、解压后安装。
  - **从本地导入**：切换到“从本地导入”后，点击“选择文件夹”选择已经解压好的组件根目录。MyEnv 会自动检测目录中的版本并弹出确认框，不会直接开始导入：Nginx 执行 `nginx -v`，Java 执行 `java -version`，MySQL 则读取 `mysqld.exe` 的文件版本信息（不启动进程，避免中文路径下命令行被截断）。版本号检测不到时可以在下拉框中手动选择；目录中的版本即使不在内置列表中也可以导入，但会提示可能存在兼容性问题。
- 本地导入的确认框提供两种文件处理方式：
  - **复制到安装目录（推荐）**：把所选目录复制到数据根目录下的安装位置，原始目录保持不变。如果这是 MySQL 8.4 / 9.7 且默认安装路径含中文，会在复制前先弹出路径提示，可以更换安装目录或迁移数据根目录。
  - **直接使用原目录**：只登记路径，不复制文件；卸载时只移除安装记录，不删除原目录。服务组件会向原目录写入端口配置，因此需要该目录可写。MySQL 8.4 / 9.7 的原目录含中文时会先警告，但仍允许导入。
- 安装进度直接显示在版本列表中对应版本行的下方，不再单独占用一张进度卡片；安装成功或失败后进度行消失，版本行显示“已安装”或错误信息。
- 安装任务在后台独立运行：开始安装后可以离开安装页、返回主菜单或进入其他组件，下载和安装不会中断；重新回到安装页时，正在下载或已暂停的进度会原样恢复。下载完成后即使没有停留在安装页，也会自动解压、写入安装记录并弹出完成提示。
- 安装任务完成或版本列表发生变化时，当前停留的页面会自动刷新（概览、服务、语言环境、安装页都支持），不需要切换到别的页面才能看到新安装的版本。
- 同一个组件可以同时安装多个版本，每一行独立暂停、继续或取消；不同组件之间也可以并行安装。
- 下载支持暂停、继续和断点续传，未完成的文件保存在数据根目录的 `cache/` 中，重新开始安装时会继续下载。断点进度记录在 `.part.json` 文件中，应用退出后再次安装同一来源的同一版本也能接着下。
- 大文件会自动使用分段并发下载：文件达到 2 MB 且服务器支持 Range 时，最多 8 条连接同时下载不同区间，结束后直接改名为安装包，不需要额外合并、也不会占用双份磁盘空间。服务器不支持 Range 时自动退回单连接，不影响安装。
- 网络停滞检测：连续 15 秒收不到数据会自动重新连接并从断点继续；可重试的网络错误最多重试 5 次（间隔逐次加倍），避免下载因偶发断流而直接失败。
- 不同下载地址使用不同的缓存文件名，避免切换来源后错误续传。
- 安装成功、失败、警告、操作结果等所有提示都使用窗口顶部的浮动提示，几秒后自动消失，不需要手动关闭，也不会占用页面布局或把滚动位置拉回顶部；只有卸载、重命名、root 密码、本地导入、MySQL 设置等需要确认或填写的操作仍使用对话框。

### Java 下载来源

Java 提供三个可切换的下载源，安装页以图标 + 名称展示。来源图标（OpenJDK、Microsoft、GitHub）已下载并随程序打包，运行时不联网加载：

- **OpenJDK（`jdk.java.net`，官方）**：`jdk.java.net` 发布的 **OpenJDK GPL 构建**，不是商业版 Oracle JDK；提供 21.0.2 和 17.0.2。
  - Java 21.0.2：`https://download.java.net/java/GA/jdk21.0.2/f2283984656d49d69e91c558476027ac/13/GPL/openjdk-21.0.2_windows-x64_bin.zip`
  - Java 17.0.2：`https://download.java.net/java/GA/jdk17.0.2/dfd4a8d0985749f896bed50d7138ee7f/8/GPL/openjdk-17.0.2_windows-x64_bin.zip`
- **Microsoft OpenJDK（Microsoft，厂商）**：微软构建的 OpenJDK，与 Windows 集成较好；当前提供 21.0.2。
- **Adoptium Temurin（GitHub · adoptium，GitHub 仓库）**：Eclipse Adoptium 维护的 Temurin 构建，通过 GitHub Release 直链下载；提供 21.0.2 和 17.0.2，适合官方直链不可达时切换。

安装流程：读取版本清单 → 选择下载源或从本地导入 → 下载到数据根目录的 `cache/java/`（文件名由组件、版本和下载地址哈希组成）并解压；本地导入在确认版本和文件处理方式后，复制到 `languages/java/<版本>` 或直接登记原目录 → 校验 `bin/java.exe` → 写入 `installed-languages.json`。
- 解压时的临时目录位于目标安装目录的父目录下（`.install-<随机名>`），安装完成或失败后会自动清理，不会使用系统 `%TEMP%`。

### 外观与窗口

- 支持浅色、深色、跟随系统三种颜色模式，选择后立即生效。
- 窗口材质支持 Mica 和 Acrylic，直接使用 Windows App SDK 的原生 `SystemBackdrop` API（`MicaBackdrop` / `DesktopAcrylicBackdrop`），没有手写仿制样式。切换材质后窗口立即重绘；系统关闭透明效果、使用远程桌面或虚拟机时会自动回退为纯色背景。
- 无边框窗口，使用自定义标题栏，只显示应用图标和应用名称。
- 左侧导航依次为“概览”、按“服务 / 语言”分组的组件菜单，然后是“下载”菜单；设置入口是面板底部的一个 32×32 齿轮按钮，悬停 / 按下只给按钮本身加一层浅色背景，不占用整行菜单，也不显示悬浮文字。下载菜单带活动任务数量徽标。各组件的二级菜单可以启用或禁用并调整顺序，首次运行默认勾选所有已支持的组件（Nginx、MySQL、Java）。
- 组件图标使用各软件官网的 favicon（Nginx、MySQL、Redis、Python、Rust 与已有 OpenJDK），随程序打包，运行时不联网加载；二级菜单、设置页菜单、概览运行服务卡、服务页与语言页标题、下载源下拉框都会优先显示对应图标。图标缺失时自动回退到字体图标，不影响使用。
- 关闭按钮行为可选：退出程序或最小化到托盘。
- 单实例运行：重复双击 exe 不会启动第二个进程，而是唤醒并前置已经运行的窗口。
- 系统托盘：左键单击显示主窗口，右键菜单提供“打开主窗口”“设置”和“退出”，使用 WinUI 3 原生菜单样式；菜单不显示快捷键文字，并在高 DPI 下保持稳定尺寸。
- 全局快捷键：默认 `Ctrl + Alt + M`，用于显示 / 隐藏主窗口，可在设置中录制修改。

### 设置

- 所有设置即时生效，没有“保存设置”按钮：选项类设置（关闭行为、颜色模式、窗口材质、菜单显示与顺序）在选择后立即写入并应用；输入类设置（应用名称、全局快捷键）通过各自的“应用”按钮确认；数据根目录通过“迁移…”确认对话框执行，并可在其中选择是否同步迁移 exe。
- 应用名称（同步到窗口标题和托盘提示）。
- 关闭主窗口时的行为：退出程序或最小化到托盘。
- 退出应用时是否停止所有正在运行的服务（默认关闭）。关闭时服务继续在后台运行，下次打开应用可以直接接管；开启后，从托盘退出或关闭窗口退出前会先停止所有服务。最小化到托盘不算退出，不会停止服务。
- 设置页左侧的竖向设置分类菜单（通用 / 目录 / 外观 / 快捷键 / 菜单）与内容双向联动：点击分类会滚动到对应卡片，滚动内容时也会自动选中当前分类；所有设置仍然显示在同一页。
- 只配置一个“数据根目录”：默认是 exe 旁的 `MyEnvHome`，其中的 `config`、`cache`、`logs`、`services`、`languages` 全部由它派生，不再分别设置。点击“迁移…”后先弹出确认框，显示迁移前后的完整路径，并提供“将MyEnv.exe同步迁移到此文件夹下”选项：该选项默认勾选，点击“开始迁移”后还会再确认一次，可改为“只迁移数据”；勾选后程序会在退出时把 exe 移到新 `MyEnvHome` 的上级目录并自动重启，让程序和数据始终在一起；不勾选则只迁移数据。只有目标 `MyEnvHome` 已存在且非空时才会拒绝切换，原因以浮动提示显示，不会把设置页跳回顶部。支持恢复默认和一键打开；“程序位置”区域会显示当前 exe 路径，并可单独执行“迁移程序”，适合之前只迁移过数据、程序仍留在旧目录的情况。迁移前会要求停止正在运行的服务，失败时保留原目录并继续使用。
- 外观使用中文下拉框选择颜色模式与窗口材质；不再提供额外的主题颜色配置，按钮、开关、进度条等界面元素统一使用 Windows 系统强调色。应用图标采用圆角、低饱和的浅蓝绿渐变设计，左上角标题栏图标与“MyEnv”文字已放大到更易辨认的尺寸。
- 全局快捷键录制、清除、恢复默认。
- 服务 / 语言二级菜单的显示开关与顺序，修改后立即刷新左侧导航。首次运行时所有已支持组件默认勾选；已经保存过设置的用户保持自己的勾选与排序，不会被重置。
- 必要的说明收进问号提示图标（使用 64px 帮助图标缩放显示），鼠标悬停或键盘聚焦时立即显示；重复或界面本身已能表达的提示已删除，减少视觉干扰。

## 系统要求

- Windows 10 1809（10.0.17763）或更高版本，仅支持 x64。
- 运行发布版：无需额外安装运行时。
- 从源码构建：.NET 10 SDK（10.0.4xx）即可，Windows App SDK 通过 NuGet 还原；不需要 Visual Studio。

## 快速开始

1. 双击仓库根目录的 `build.bat`。
2. 等待编译完成，得到 `build\MyEnv.exe`。
3. 直接运行该 exe。首次启动时会在 exe 旁边创建数据根目录 `MyEnvHome`，其中包含 `config`、`cache`、`logs`、`services`、`languages` 五个子目录；之后可以在设置中把整个数据根目录切换到其他位置，并选择是否让 `MyEnv.exe` 一起迁移。

开发时也可以直接在仓库根目录运行：

```bash
dotnet build MyEnv\MyEnv.csproj -c Debug
dotnet run --project MyEnv\MyEnv.csproj
```

## 目录与配置文件

发布版的默认布局（均相对于 `MyEnv.exe` 所在目录）：

```
MyEnv.exe
data-root.json            # 仅把数据根目录切换到其他位置后生成，记录当前位置
MyEnvHome/
  config/
    settings.json         # 界面、数据根目录、快捷键、菜单等设置
    installed-services.json
    installed-languages.json
    runtime-state.json
  cache/                  # 下载缓存与未完成的 .part / .part.json 文件
  logs/                   # 应用日志 app.log
  services/               # services/<组件>/<版本>
  languages/              # languages/<组件>/<版本>
```

- 默认情况下所有数据都集中在 `MyEnvHome`，整体复制或备份这个目录即可迁移全部状态。把数据根目录迁到其他位置时，如果同时勾选“迁移 MyEnv.exe”，程序会移到 `MyEnvHome` 的上级目录，整个文件夹即可一起备份。
- 设置中只提供一个“数据根目录”。选择存放位置后，程序在该目录下创建并使用 `MyEnvHome`；目标 `MyEnvHome` 必须不存在或为空目录（旧版遗留的 `data-root.json` 指针文件不计入），父目录里的其他文件不受影响。切换位置时，`config`、`cache`、`logs`、`services`、`languages` 会作为一棵完整的目录树迁移过去：同一磁盘直接移动，跨磁盘先复制再删除原目录。迁移前需要停止正在运行的服务，失败时会保留原目录，不会出现一半新一半旧的数据。
- 数据根目录指针固定在 exe 同级的 `data-root.json`，不再放进 `MyEnvHome`，因此不会出现“只剩一个指针文件的第二个 MyEnvHome”。即使数据已经迁移到其他磁盘，程序启动时仍通过这个指针找到当前位置；升级时会自动读取旧版 `MyEnvHome/data-root.json`，改写到新位置后清理旧指针和空的旧目录。
- `MyEnv.exe` 不能在运行时移动，所以“同步迁移 exe”只在退出后执行：应用会先记录迁移计划，退出时由隐藏的辅助进程把 exe 移动到新位置，再自动启动新 exe。只有单文件发布版支持自动迁移；开发版或多文件发布需要手动移动整个程序目录。
- 切换数据根目录后，安装记录中的路径会被改写，当前生效的 Java 环境也会按新路径重新写入 `JAVA_HOME` 和 `PATH`（如需同步系统级变量会再次请求管理员权限）。
- 从旧版（`config`、`services`、`languages` 直接放在 exe 旁）升级时，程序会在首次启动自动迁移到 `MyEnvHome`：安装目录整体移动，四份 JSON 复制并改写路径，缓存和日志尽量迁移。迁移失败会自动回滚并继续使用旧目录；旧 `config` 文件夹会保留为备份，确认新目录正常后可以手动删除。
- 如果旧版曾单独自定义过配置目录（旧 `config-location.json` 指针），新的单数据根目录模型无法自动还原这组分散的目录配置。旧指针不再生效，需要把旧配置目录中的四份 JSON 手动复制到 `MyEnvHome/config`；程序日志会给出提示。

### Nginx 与中文路径

Nginx 可以直接在含中文的安装目录下运行。MyEnv 启动时会把服务安装目录设为工作目录，并传入相对的 `-p .` 与 `-c conf/nginx.conf`，让 Nginx 以工作目录作为前缀解析配置、日志和 PID 文件，不会把中文绝对路径传给命令行参数。

注意：手动执行 `nginx -p "E:\中文路径\..."` 这类绝对路径参数仍可能出现 `1113: No mapping for the Unicode character exists...`。这是 Nginx 命令行参数的编码限制，不是中文目录本身无法使用。旧版本创建在 `%LOCALAPPDATA%\MyEnv\links` 下的目录联接会在卸载时清理。

### MySQL 与中文路径

MySQL 8.4 / 9.7 的 Windows 版无法在包含中文（或其他非 ASCII 字符）的安装路径下启动，读取 `basedir` / `datadir` 时会失败；目录联接也会被解析成真实路径，同样无效。因此 MyEnv 不再做任何盘符映射，而是在安装前检查默认安装路径：

- **更换安装目录**：为这一个版本选择一个新的英文父目录，实际安装到 `<父目录>\<版本>`，不会移动整个数据根目录，也不影响其他已安装版本。
- **迁移 MyEnvHome**：把整个数据根目录迁移到英文路径，所有已安装组件一起移动，并可勾选“将MyEnv.exe同步迁移到此文件夹下”，让程序和数据位于同一个英文目录。该复选框默认勾选，点击“继续安装”后会再弹出一次确认，可以改为“只迁移数据”或取消本次安装。数据迁移完成后就可以继续安装；本次安装成功后应用会自动退出并重启，由辅助进程把 exe 移到新位置，不打断安装流程。迁移前会检查是否有运行中的服务或进行中的安装任务，失败时保留原目录并取消本次安装。
- **仍然使用当前目录安装**：允许继续。MyEnv 只负责完成安装，8.4 / 9.7 在这种路径下启动会失败，需要用户自行了解风险。

对话框默认选中推荐的“更换安装目录”；直接关闭提示会取消本次安装；选中“仍然使用当前目录”则允许继续。5.7 不受此限制，始终直接安装。

### Java 环境变量

切换版本会修改当前用户注册表中的 `JAVA_HOME` 和 `PATH`。正常情况下不需要管理员权限；如果检测到系统级设置会盖住用户变量（例如系统 `PATH` 中的另一个 JDK、或系统 `JAVA_HOME` 指向旧版本），会先请求管理员权限同步系统 `JAVA_HOME`，取消授权则整次切换不会生效。已经打开的终端、IDE 需要重新打开才能读取新环境。

卸载当前使用的版本时，程序会从用户 `PATH` 中移除对应条目并清理 `JAVA_HOME`；如果之前为了切换而修改过系统 `JAVA_HOME`，会恢复成切换前记录的原值。

> 说明：Windows 的进程 `PATH` 由系统 `PATH` 拼接用户 `PATH` 得到，系统部分在前。因此如果系统 `PATH` 里已经写死了某个 JDK 的 `bin`，它会优先于用户 `PATH`。MyEnv 会在切换时检测并提示这一情况，但不会擅自改写系统 `PATH` 中的第三方条目。

## 构建与清理

- `build.bat`（仓库根目录）：以 Release、x64、自包含、单文件、压缩的方式发布 `MyEnv\MyEnv.csproj`，把 `MyEnv.exe` 输出到仓库根目录的 `build\`。`MyEnv\Assets` 作为资源一并打包，托盘图标从内嵌资源读取。脚本会检测 `dotnet` 和 .NET 10 SDK，缺失时给出提示；检测到 `MyEnv.exe` 正在运行时拒绝覆盖。
- `clean.bat`（仓库根目录）：删除 `MyEnv\bin`、`MyEnv\obj`、`build\publish` 和 `build\MyEnv.exe`，保留 `build\MyEnvHome` 中的运行时数据（服务、语言、配置与缓存）。

两个脚本均为 UTF-8 编码、CRLF 换行，可直接双击运行，并以脚本所在目录（仓库根目录）作为工作目录。`.gitignore` 已排除 `MyEnv\bin`、`MyEnv\obj`、`build`、`.tmp`、`.trash` 和本地私有文件 `AGENTS.local.md`；克隆代码后直接双击 `build.bat` 即可构建，不需要额外文件。

## 已知限制

- 已完成 Nginx、MySQL 和 Java 的完整流程；Redis、Python、Rust 仅在菜单中预留。
- MySQL 官方 ZIP 不自带 Visual C++ 运行库：5.7 需要 Visual C++ 2013 Redistributable，8.x / 9.x 需要 Visual C++ 2015-2022 Redistributable。缺少对应 DLL 时 `mysqld` 会启动失败，需要先安装微软运行库。
- MySQL 以普通进程运行，不注册 Windows 服务；关闭 MyEnv 时若未开启“退出应用时停止所有正在运行的服务”，MySQL 会继续在后台运行，下次打开 MyEnv 可以继续接管。开机不会自动启动。
- MySQL 的“任意主机”范围会创建 `root@'%'` 并授予全部权限，请务必设置强密码，并在需要远程访问时自行配置防火墙和网络暴露面；MyEnv 不会修改防火墙规则。
- MySQL 8.4 / 9.7 的安装路径必须只包含 ASCII 字符，否则 `mysqld` 无法启动；安装前会提示选择英文目录或迁移数据根目录，也可以坚持继续。5.7 不受此限制。
- 自定义安装目录位于数据根目录之外，卸载时会删除该目录（仅限 MyEnv 创建并登记为自定义目录的实例）；“直接使用原目录”导入的实例仍只删除记录。
- 从本地导入只校验关键可执行文件和主配置是否存在，不校验文件完整性或哈希；自动检测版本依赖组件自身的命令行输出，检测不到时需要手动选择。所选目录必须是解压后的组件根目录，压缩包不能直接导入。
- 本地导入选择“直接使用原目录”时不会占用额外磁盘空间，但删除、移动或重命名原目录会导致该实例失效；卸载只删除记录，不删除文件。选择“复制到安装目录”会额外占用一份磁盘空间。
- 数据根目录迁移会移动全部已安装组件，JDK 等大目录跨磁盘复制时可能耗时较长；迁移期间不要关闭程序。
- 自动迁移 `MyEnv.exe` 只支持单文件发布版，并且必须等到退出应用后才能执行；如果 exe 所在目录或目标目录没有写权限、目标位置已有同名文件，程序会在迁移数据之前给出错误，不会留下“数据在新位置、程序在旧位置”的半完成状态。MySQL 中文路径流程会在安装成功后自动退出并重启以完成迁移；安装失败或取消时不会自动退出，迁移计划保留到下次退出应用时执行。如果同时还有别的安装任务，应用会等它们全部结束再自动重启；其中任一任务失败或取消时也不会自动退出，以免关掉错误提示。开发版或多文件发布请手动移动整个程序目录。
- 配置编辑器会列出 include 可达的文件，以及推荐配置目录中尚未被加载的 `.conf` 文件（标记为“未加载”）；其他目录或非 `.conf` 文件不会列出。Nginx 的格式化会统一缩进和空白，但不会重排指令顺序，也不会改写引号内的内容或 `#` 注释。
- 安装任务只在应用运行期间保持：退出 MyEnv 会中止未完成的下载，但已下载的部分文件仍保留在 `cache/` 中，下次安装同一来源的同一版本时会继续下载。分段下载会先把 `.part` 预分配到完整大小，因此未完成的下载在磁盘上占用的是完整安装包的体积。
- 下载中心只展示运行中、已暂停和失败的任务，不保留已完成 / 已取消任务的历史；完成的安装以服务页、语言页中的“已安装”为准。
- 分段下载依赖服务器支持 HTTP Range。服务器不支持、返回的区间信息不匹配或文件在下载过程中被替换时，会自动清空断点并退回单连接，不会产生损坏的安装包；如果网络环境对并发连接有限流，分段带来的收益会相应减少。
- 安装完成后不会自动创建开机启动项或系统服务，服务需要从 MyEnv 中启动。
- Nginx 只管理由 MyEnv 安装的实例；停止操作会匹配安装目录下当前可执行文件名（默认为 `nginx.exe`）的进程。
- 语言环境仍以整机“当前版本”切换为主，不提供多版本并存的项目级切换。系统 `PATH` 中已存在的其他 JDK 条目不会被自动删除，只会检测并提示；必要时需要手动清理后才能让新版本在旧终端里生效。
- 未做代码签名，分发给其他用户时可能出现 SmartScreen 提示。

## 项目结构

仓库根目录就是提交到 GitHub / Gitee 的目录，构建与清理脚本放在根目录，源码统一放在 `MyEnv` 子目录：

```
my-env-workspace/        仓库根目录
├─ MyEnv/                项目源码（MyEnv.csproj、XAML、C#）
│  ├─ App.xaml(.cs)      应用入口、全局资源、未处理异常记录
│  ├─ MainWindow.xaml(.cs) 主窗口、导航、标题栏、托盘、快捷键、主题
│  ├─ Pages/             概览、服务、语言环境、安装、设置页面
│  ├─ Dialogs/           配置编辑器、本地导入确认框、日志查看器、MySQL 路径提示与安装设置、默认密码确认
│  ├─ Controls/          快捷键录制控件、顶部浮动提示
│  ├─ Modules/           服务 / 语言模块注册表，MySQL 版本策略
│  ├─ Services/          Nginx、MySQL、Java、下载、端口、日志、快捷键、主题等服务
│  │  └─ ConfigEditing/  配置语法高亮、配置文件发现、配置格式化策略
│  ├─ Core/              路径、常量、配置仓库、数据根目录迁移、文件与日志辅助
│  ├─ Models/            组件清单、设置、安装记录、枚举
│  ├─ ViewModels/        列表项、配置文件项等视图模型
│  └─ Assets/            随程序打包的应用图标与图片
├─ 素材/                 图标、Logo 等设计源素材
├─ build/                构建产物与运行时数据（不提交）
├─ build.bat             发布单文件 exe
├─ clean.bat             清理编译产物
├─ AGENTS.md             AI 协作规范
├─ JOB.md                项目长期记忆
└─ README.md             中英双语文档
```

`.tmp`（临时文件）、`.trash`（删除备份）和 `AGENTS.local.md`（本机私有规则）只存在于本地，均不提交 git。

---

# MyEnv Dev Environment Manager (English)

MyEnv is a Windows desktop tool for managing local development environments, built with WinUI 3 and the Windows App SDK. It brings service components and language runtimes into one window: install versions, start and stop services, switch Java environments, inspect logs, edit configuration, and control the main window from the tray or a global hotkey.

The published build is a self-contained single-file `MyEnv.exe`. Target machines do not need the .NET runtime or the Windows App SDK runtime installed.

## Current support

| Category | Component | Versions | Status |
| --- | --- | --- | --- |
| Service | Nginx | 1.30.6 / 1.28.3 | Available |
| Service | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | Available |
| Service | Redis | - | Menu placeholder |
| Language | Java (OpenJDK) | 21.0.2 / 17.0.2 | Available |
| Language | Python / Rust | - | Menu placeholder |

## Features

### Overview

- Summary cards for running services, installed service versions, and installed language versions.
- Lists only running service instances with a one-click stop action.
- When install jobs are running or paused, a "Downloading" section shows the component, version, status, and progress (up to 3 tasks); View all opens the Download page.
- The page refreshes automatically when an install finishes or the version lists change, with no need to switch pages.
- Opens install folders and navigates to the related component page.

### Download center

- The left navigation has a first-level Download item after the Services / Languages groups. Its badge shows how many tasks are running or paused, so activity is visible from any page.
- Lists every running, paused, and failed task with component, version, source, status, progress, and speed. You can pause / resume, cancel (Remove for failed tasks), and retry a failed download.
- Completed or canceled tasks leave the page; a finished install is reflected as Installed on the Service / Language pages.

### Services (Nginx)

- Version sidebar with status and port; install button pinned to the bottom. A website button next to the Nginx name opens the official download page.
- Start and stop with port and configuration validation.
- Inline port editing with an availability check; conflicts show the occupying process name and PID.
- Open the configuration editor to edit Nginx configuration with syntax highlighting, formatting, save, and save-and-reload (see below).
- Log viewer opens in a separate window that can be moved by dragging its title bar and resized; it offers line-count options (100 / 200 / 500 / 1000 / 2000), periodic refresh, and both error and access logs. The text is only replaced when the content actually changes: when you are at the bottom it follows the newest lines, and when you scroll up to read history it keeps your current position instead of jumping back. Scrollbars in the log viewer and configuration editor reach the very end of the content, with no missing strip at the bottom or right edge.
- The detail card shows the executable file name used by the instance. After stopping the service, click Rename process to rename it (for example `nginx-8080.exe`) so multiple Nginx instances are distinguishable in Task Manager. The new name is saved in the installation record, and start, stop, configuration validation, and logs all use it. Renaming only changes the main executable's file name; configuration, logs, and PID files are unaffected. The button stays clickable while the service is running and explains that the service must be stopped first, rather than being disabled without context.
- Uninstall stops the instance first, then removes the install directory. Instances imported with Use original directory only lose their installation record; the original folder is kept.

### Services (MySQL)

- Supports 8.4.13, 9.7.4, and 5.7.44 from the official `cdn.mysql.com` source (8.4.13 and 9.7.4 are LTS builds; 5.7.44 comes from the official archives).
- MySQL runs as an **ordinary user process**. MyEnv starts `mysqld` directly and never runs `mysqld --install`, registers a Windows service, or uses `net start`. "Not depending on Windows" here means not depending on the Windows Service Control Manager (SCM), not that Windows is unsupported.
- MySQL initialization settings are independent per version: each version row shows its own port, connection scope, and password status, and the Settings button lets you configure them ahead of time without affecting other versions. The button is disabled for installed, running, or paused versions so settings can never conflict with an active job. Install reuses the saved settings directly and does not open a dialog; the dialog only appears when the version has never been configured, or when its saved port is taken by another program or version (with a warning and a newly suggested port). Reopening Settings loads that version's saved port, connection scope, and password status exactly as stored and shows a "Settings loaded: … (saved at)" line at the top; if the saved port happens to be taken, it is still shown as saved with a warning inside the dialog instead of being silently replaced. Settings live in `config/mysql-setup-drafts.json` under the data root, with passwords encrypted by DPAPI and never stored in plain text.
- All three initialization settings are optional:
  - **Port**: leave it blank to allocate a free port starting from 3306; after installation the version row shows the actual assigned port instead of continuing to say "auto-assigned". If a manually entered port is occupied, installation is canceled and the occupying process is shown.
  - **Root password**: leave it blank to generate a 16-character random strong password. A dialog shows it and copies it to the clipboard first; installation starts only after you confirm, and canceling aborts the whole install.
  - **Connection scope**: defaults to Local only.
- The first install initializes the `data` directory with that root password; the connection scope means:
  - **Local only**: keeps only `root@localhost` and drops any existing `root@'%'`;
  - **Any host**: additionally creates and grants `root@'%'` for remote connections. Use it only when remote access is genuinely required.
- The downloaded or locally imported files are checked against the requested version first; a mismatch cancels the install. After the first initialization sets the password, MyEnv also runs `SELECT VERSION()` and cancels (removing the newly generated `data`) if the server reports a different version. The MySQL detail card keeps only run status, listening port, install source, install time, and install directory; executable file, program file version, initialized server version, connection scope, and connection command are no longer shown.
- When several MySQL instances run at the same time, connect with the port shown on the service page: a client without `-P` defaults to 3306 and may reach a different instance, which then reports the wrong version. In graphical clients such as Navicat, check the port of each connection separately; if both connections use the same port, both reach the same instance. After connecting, run `SELECT @@version, @@port, @@datadir;` to confirm the server version, port, and data directory.
- The installation credential is encrypted with Windows DPAPI (current user) and stored under `data` inside the install directory; the install-page draft keeps a second encrypted copy in `config/mysql-setup-drafts.json` only for refilling the form. The Root password button on the service page handles everything: the saved password is shown read-only and can be copied with one click; Save record only updates the local encrypted record without connecting to the database, which is useful when you changed the password in another tool and just want MyEnv to remember the new one; Change database password actually changes the database, starting the service automatically when it is stopped and restoring the stopped state afterwards.
- MySQL 5.7 uses `mysql_native_password`, while 8.4 / 9.7 use `caching_sha2_password`; the SQL is selected by version automatically, so you do not need to remember the differences.
- Start, stop, port editing, and error-log viewing work like Nginx. While starting, the error log is read as it grows: the actual listening port is taken from the `ready for connections` line, and startup fails immediately with the real reason when the port differs from the configured value, a fatal error appears, the process exits early, or 20 seconds pass with neither new log output nor a listener, instead of always waiting the full 60 seconds. Changing the port replaces every `port=` entry, so a duplicate `[mysqld]` section can no longer make the UI port and the real port disagree. Stop prefers a graceful `mysqladmin shutdown` so InnoDB can flush, and only force-kills the process tree if that fails.
- `my.ini` is generated per version because the official ZIP has no configuration. On 8.x it writes `mysqlx=0` to disable the default 33060 X Protocol port, avoiding conflicts between instances. When reading the file, a UTF-8 BOM is detected and removed and UTF-16 input is converted to UTF-8 without BOM before writing back, so MySQL never fails with `Found option without preceding group` or `Fatal error in defaults handling`. The configuration editor shows a single `my.ini` for MySQL with a Save and restart button; on 8.x / 9.x the file is checked with `--validate-config` first and restored if validation fails; the first install also validates the configuration before initializing the data directory, so an invalid file cancels the install without leaving a half-initialized `data` folder.
- Uninstall stops the process and then deletes the install directory. `data`, `my.ini`, error logs, and the encrypted password all live inside it, so removal leaves no Windows service, registry entry, environment variable, or external data behind. Instances imported with Use original directory only lose their record; user files are never deleted.
- Importing a local folder that already contains an initialized `data` directory preserves the existing data and root password. The connection scope is treated as unknown (it is no longer shown in the detail card) and can be set later with Root password → Change database password.
- Download URLs: 8.4.13 uses `https://cdn.mysql.com//Downloads/MySQL-8.4/mysql-8.4.13-winx64.zip`, 9.7.4 uses `https://cdn.mysql.com//Downloads/MySQL-9.7/mysql-9.7.4-winx64.zip`, and 5.7.44 uses `https://cdn.mysql.com/archives/mysql-5.7/mysql-5.7.44-winx64.zip`. No trustworthy, stable third-party Windows binary source was found, so only the official source is offered.
- Every MySQL runtime file (`data`, `my.ini`, error logs, and the installation credential) stays inside its install directory (by default `MyEnvHome\services\mysql\<version>`) and is never written to a system directory or the user profile; the encrypted install-page draft copy lives in `config/` under the data root. The error log is written to `data\<machine-name>.err` and can be opened directly from View logs.
- MySQL 8.4 / 9.7 require an install path containing only ASCII characters. When the default install path contains Chinese characters, clicking Install first opens a prompt with three choices: use a different English install directory for this version only, migrate the whole `MyEnvHome` to an English path, or continue with the current directory. No directory selection is required to proceed; the app never blocks you. 5.7 is unaffected and never shows the prompt. See "MySQL and non-ASCII paths" below.

### Configuration editor (Nginx)

- Opens in an independent window that can be moved by dragging its title bar and resized; multiple editor windows can be open at once, and they close together with the main window.
- Reads the `include` directives of the main configuration and lists the main file plus every included file on the left. Relative paths resolve against the directory of the main configuration file; absolute paths, `*` / `?` wildcards, and nested includes are supported, and each file is listed once.
- Also scans the suggested configuration directories (for example `conf`) for `.conf` files that are not included yet and shows them with a warning icon and an Unloaded badge, so files you create are never lost from the list. Unloaded files are not read by Nginx; the footer explains that they take effect only after being added to an `include` directive.
- After a successful save the main configuration's includes are rescanned: a file you just added to the configuration immediately switches from Unloaded to loaded without closing the window or refreshing manually. The file is not re-read during the refresh, so text typed meanwhile is preserved.
- Supports creating, deleting, and refreshing configuration files. A new file can be placed in one of the suggested configuration directories; if the new file is not included yet, the editor warns that it must be added to the configuration manually.
- Switching files never prompts to save: every file keeps its own draft text, caret position, and undo / redo history, restored exactly when you switch back. The left list updates existing rows in place, so switching and refreshing never flicker or lose your selection. Unsaved files are checked only when the editor window is closed, which lists them and offers Save all / Discard / Cancel.
- Editing shortcuts: `Ctrl + S` saves, `Ctrl + Z` undoes, `Ctrl + Shift + Z` or `Ctrl + Y` redoes, `Ctrl + D` duplicates the current line (with a selection, it duplicates every line the selection touches and inserts the copy below), and `Ctrl + C` / `Ctrl + X` copy or cut. Copied text is normalized to plain text with `\r\n` line endings. Undo and redo are maintained by the editor itself, so syntax-highlight formatting never enters the history.
- Undo records text edits instead of whole-file snapshots: consecutive typing is grouped into one step (the group ends after about half a second of inactivity, on a new line, when switching files, or when clicking elsewhere), so undo rolls back just that small change, matching Notepad's behavior. Each file keeps its own undo / redo history.
- Unsaved state is shown as an accent-colored dot next to the matching file in the left list and disappears immediately after saving. The dot reflects only whether the draft really differs from the saved text, so it does not flash briefly when switching or deleting files. The bottom bar only shows the current file path and ellipsizes long paths.
- Selecting text no longer shows the bold / italic / underline toolbar, because the built-in rich-text selection flyout is disabled. The right-click menu is a plain-text Undo / Redo / Cut / Copy / Paste menu.
- Save, format, and other operation results appear as a floating toast at the top of the window. It dismisses itself, does not take up editor space, and never shifts the layout.
- Paste is handled as plain text only, so rich formats from web pages or images never enter the configuration editor. A single paste that exceeds the size limit is rejected, and very large configuration files skip syntax highlighting to keep editing responsive. Text synchronization is deferred and coalesced at low priority, and selecting text no longer reads the whole document (only the selection range is tracked), so dragging a selection feels noticeably smoother. Syntax highlighting also pauses while a selection is being dragged and resumes when it collapses.
- Before writing, the whole configuration is validated with `nginx -t`. If validation fails, the previous file content is restored and the Nginx error output is shown, so a broken configuration is never left behind; a newly created file that fails validation is deleted.
- Save and reload runs `nginx -s reload` after a successful save. When the service is not running, it reports that the configuration was saved and will take effect on the next start.
- Formatting uses a per-component strategy just like syntax highlighting: Nginx re-indents by brace level, collapses runs of spaces / tabs between tokens into a single space, and compresses consecutive blank lines; MySQL normalizes `[section]` headers and `key=value` lines while preserving comments and option order; Redis currently uses the plain-text strategy.

### Language environments (Java)

- Version sidebar marking the active JDK.
- The app asks before switching after installation; it never changes environment variables silently.
- Switching writes the current user's `JAVA_HOME` and prepends the JDK `bin` directory to the user `PATH`, so a newly opened `cmd` reports the selected version for `java -version`.
- If a higher-priority setting would shadow the user variables (for example, a system `PATH` entry pointing at another JDK, or a system `JAVA_HOME` expanding to an old version), MyEnv detects it before writing and requests administrator rights to synchronize the system `JAVA_HOME` to the same version. Old JDK entries in the system `PATH` are reported for you to clean up manually. Canceling the UAC prompt aborts the whole switch without touching user variables, so it is never left half-applied.
- Uninstalling the active version restores or clears the system and user variables before deleting the directory.
- Existing system Java installations are detected and displayed.

### Installation and downloads

- Install sources and available versions share one card: the top row switches between Download and Import from local, with the download source in a compact drop-down on the right (icon + name + provider). Below it are the selected source's type and description, a link to the official page, and then the version list itself. The source is just a filter for versions, so there are no longer two competing cards to compare. Version rows keep only the Recommended / Installed badges; a version not offered by the selected source shows "Not in this source", and availability refreshes when the source changes.
- Two installation sources:
  - **Download source**: the drop-down lists every download source for the component. The description line states the source type — Official, Vendor, GitHub, or Mirror — and the official release page can be opened directly. The same version may be available from more than one source, and each source has its own direct download URL. "Official" means the software's own website (for example `nginx.org` for Nginx); multiple sources let you switch when one is unreachable. MyEnv downloads and extracts the package.
  - **Import from local**: switch to Import from local, then click Choose folder and pick an already-extracted component root directory. MyEnv detects the version and opens a confirmation dialog instead of importing immediately: Nginx runs `nginx -v`, Java runs `java -version`, and MySQL reads the file version resource of `mysqld.exe` without launching it, because a non-ASCII path can truncate the command line on Windows. If detection fails, the version can be chosen manually; versions that are not in the built-in catalog can still be imported, with a compatibility warning.
- The local import dialog offers two ways to handle the files:
  - **Copy to install directory (recommended)**: copies the selected folder into the install location under the data root; the original folder is never moved or modified. For MySQL 8.4 / 9.7 whose default install path contains Chinese characters, the path prompt appears before copying so you can choose another directory or migrate the data root.
  - **Use original directory**: only registers the path and copies nothing. Uninstalling removes the record but keeps the folder. For services, MyEnv writes the port configuration into the original folder, so that folder must be writable. For MySQL 8.4 / 9.7 with a non-ASCII original path, MyEnv warns first but still allows the import.
- Installation progress is shown inline under the matching version row instead of in a separate progress card. The progress row disappears on success or failure, and the row then shows Installed or the error message.
- Installs run independently in the background: after starting an install you can leave the install page, return to the main menu, or open another component, and the download / installation continues. Returning to the page restores running or paused progress. Even when the page is closed, MyEnv still extracts the package, writes the install record, and shows a completion toast after the download finishes.
- When an install finishes or the version lists change, the page you are currently viewing refreshes automatically (Overview, Services, Languages, and Install all support this), so no page switch is needed to see the newly installed version.
- Multiple versions of the same component can be installed at the same time, each with its own pause, resume, and cancel controls; different components can also install in parallel.
- Downloads support pause, resume, and HTTP range resumption. Partial files live under `cache/` in the data root and resume on the next attempt. Resume progress is recorded in a `.part.json` file, so an install can continue even after MyEnv is restarted.
- Large files are downloaded with segmented parallel connections: when a file is at least 2 MB and the server supports Range, up to 8 connections fetch different ranges at once. The preallocated `.part` file is renamed to the archive when done, so there is no merge step and no double disk usage. Servers without Range support automatically fall back to a single connection.
- Stall detection: if no data arrives for 15 seconds, MyEnv reconnects and resumes from the last byte. Retryable network errors are retried up to 5 times with exponentially increasing delays, so a transient drop does not fail the whole install.
- Cache file names are derived from the source URL so switching sources never reuses the wrong partial download.
- Successful installs, failures, warnings, and operation results all use a floating toast at the top of the window. It disappears automatically, needs no manual close, does not take up page layout space, and never scrolls the page back to the top; only operations that need confirmation or input (uninstall, rename, root password, local import, MySQL settings) still use dialogs.

### Java download sources

Java offers three selectable download sources, shown with an icon and name on the install page. The OpenJDK, Microsoft, and GitHub icons are downloaded ahead of time and bundled with the app; nothing is fetched at runtime:

- **OpenJDK (`jdk.java.net`, Official)**: **OpenJDK GPL builds** published at `jdk.java.net`, not the commercial Oracle JDK; provides 21.0.2 and 17.0.2.
  - Java 21.0.2: `https://download.java.net/java/GA/jdk21.0.2/f2283984656d49d69e91c558476027ac/13/GPL/openjdk-21.0.2_windows-x64_bin.zip`
  - Java 17.0.2: `https://download.java.net/java/GA/jdk17.0.2/dfd4a8d0985749f896bed50d7138ee7f/8/GPL/openjdk-17.0.2_windows-x64_bin.zip`
- **Microsoft OpenJDK (Microsoft, Vendor)**: Microsoft's OpenJDK build with good Windows integration; currently provides 21.0.2.
- **Adoptium Temurin (GitHub · adoptium, GitHub)**: Eclipse Adoptium's Temurin builds downloaded through GitHub Release URLs; provides 21.0.2 and 17.0.2 and is useful when the official direct link is unreachable.

Flow: read the catalog → choose a download source or import from local → download to `cache/java/` in the data root (the file name contains the component, version, and a hash of the URL) and extract; after the local import dialog confirms the version and file mode, the files are copied to `languages/java/<version>` or the original directory is registered directly → verify `bin/java.exe` → write `installed-languages.json`.
- The extraction staging directory is created next to the target install directory (`.install-<random>`), then removed on success or failure. The system `%TEMP%` directory is not used.

### Appearance and window

- Light, dark, and follow-system color modes, applied immediately after selection.
- Mica and Acrylic window materials through the native Windows App SDK `SystemBackdrop` APIs (`MicaBackdrop` / `DesktopAcrylicBackdrop`), with no hand-written imitation styles. Switching the material repaints the window immediately; transparency being disabled, Remote Desktop, or a virtual machine causes an automatic solid-color fallback.
- Frameless window with a custom title bar that shows only the app icon and app name.
- Navigation contains Overview, grouped Services / Languages menus, then Download. Settings is a 32×32 gear button at the bottom of the pane; hover and press add a subtle background to the button itself only, without occupying a full menu row or showing hover text. The Download item carries a badge with the active task count. Per-component submenu visibility and ordering are configurable; on first launch every supported component (Nginx, MySQL, Java) is enabled by default.
- Component icons come from each vendor's official favicon (Nginx, MySQL, Redis, Python, Rust, and the existing OpenJDK icon) and are bundled with the app, never fetched at runtime. They are preferred in the submenu, the Settings menu, running-service cards on the Overview page, Service / Language page headers, and download-source drop-downs. A missing icon falls back to the original glyph automatically.
- Close button behavior: exit, or minimize to the tray.
- Single-instance behavior: launching the exe again does not start a second process; it restores and focuses the running window instead.
- Tray icon: left-click restores the main window; the right-click menu offers Open Main Window, Settings, and Exit, rendered with native WinUI 3 styling. The menu shows no shortcut text and keeps a stable size at high DPI.
- Global hotkey: default `Ctrl + Alt + M` shows or hides the main window and can be re-recorded in Settings.

### Settings

- Every setting applies immediately; there is no Save button. Option settings (close behavior, color mode, window material, menu visibility and ordering) are written and applied as soon as they are selected. Input settings (app name, global hotkey) are confirmed with their own Apply button. The data root is changed through a confirmation dialog opened by "Migrate…", which also lets you move `MyEnv.exe` at the same time.
- App name (used by the window title and tray tooltip).
- Close behavior: exit or minimize to the tray.
- Whether to stop all running services when exiting the app (off by default). When off, services keep running in the background and can be picked up again on the next launch. When on, exiting from the tray or by closing the window stops every running service first. Minimizing to the tray is not an exit and never stops services.
- A vertical settings category menu on the left of Settings (General / Directories / Appearance / Hotkey / Menu) is synchronized with the content in both directions: clicking a category scrolls to the matching card, and scrolling the content automatically selects the current category. All settings still live on one page.
- A single configurable data root: `MyEnvHome` next to the exe by default, with `config`, `cache`, `logs`, `services`, and `languages` derived from it instead of configured separately. "Migrate…" opens a confirmation dialog that shows the full before/after paths and offers "Move MyEnv.exe into this folder as well": the box is checked by default, and clicking "Start migration" asks once more so you can switch to data-only. When selected, the executable moves to the parent of the new `MyEnvHome` after the app exits and the app restarts automatically, so program and data stay together; when cleared, only the data is moved. The change is refused only when the target `MyEnvHome` already exists and is not empty, with the reason shown in a floating toast instead of scrolling the page to the top. It supports reset-to-default and open actions, and a separate "Program location" area shows the current executable path with a "Move program" action for the case where only the data was moved earlier. Running services must be stopped first, and on failure the original directory is kept and remains in use.
- Color mode and window material are chosen from Chinese-labeled drop-downs; there is no separate accent-color setting, and buttons, toggles, and progress indicators use the Windows system accent color. The app icon uses a rounded, low-saturation light blue-green gradient, and the title-bar icon and "MyEnv" text are larger for better legibility.
- Global hotkey recording, clearing, and reset to default.
- Submenu visibility and ordering, with the left navigation refreshed immediately after a change. A fresh profile enables every supported component by default; existing users keep their saved choices and order.
- Necessary explanations live in question-mark hint icons (the 64px help icon scaled down) that show a tooltip immediately on hover or keyboard focus; duplicate or self-evident hints have been removed to reduce visual noise.

## Requirements

- Windows 10 1809 (10.0.17763) or later, x64 only.
- Running the published build requires no extra runtime.
- Building from source requires only the .NET 10 SDK (10.0.4xx); the Windows App SDK is restored through NuGet, and Visual Studio is not required.

## Quick start

1. Double-click `build.bat` in the repository root.
2. Wait for the publish step to finish; the result is `build\MyEnv.exe`.
3. Run the executable. On first launch it creates the data root `MyEnvHome` next to the exe, containing `config`, `cache`, `logs`, `services`, and `languages`. The whole data root can later be moved elsewhere in Settings, optionally moving `MyEnv.exe` with it.

For development, run from the repository root:

```bash
dotnet build MyEnv\MyEnv.csproj -c Debug
dotnet run --project MyEnv\MyEnv.csproj
```

## Directories and configuration files

Default layout of the published build (relative to `MyEnv.exe`):

```
MyEnv.exe
data-root.json            # created only after moving the data root elsewhere
MyEnvHome/
  config/
    settings.json         # UI, data root, hotkey, menu settings
    installed-services.json
    installed-languages.json
    runtime-state.json
  cache/                  # download cache and incomplete .part / .part.json files
  logs/                   # application logs (app.log)
  services/               # services/<component>/<version>
  languages/              # languages/<component>/<version>
```

- All data lives under `MyEnvHome` by default, so copying or backing up that one directory preserves the full state. When migrating the data root, selecting "Move MyEnv.exe into this folder as well" places the executable in the parent of `MyEnvHome`, so the whole folder can be backed up together.
- Settings expose only one data root. After you choose a storage location, MyEnv creates and uses `MyEnvHome` inside it; the target `MyEnvHome` must not exist or must be empty (the legacy `data-root.json` pointer inside it is ignored), and other files in the parent folder are untouched. Moving it migrates `config`, `cache`, `logs`, `services`, and `languages` as one tree: a same-drive move is immediate, while a cross-drive move copies first and then deletes the original. Running services must be stopped first, and on failure the original directory is kept so the data is never split between two layouts.
- The data-root pointer lives at `data-root.json` next to the executable and is no longer stored inside `MyEnvHome`, so a second `MyEnvHome` containing only the pointer can never appear. Even when the data has moved to another drive, the app reads this pointer at startup to find the current location; on upgrade it reads the legacy `MyEnvHome/data-root.json`, writes the new pointer, and cleans up the old pointer and empty directory.
- `MyEnv.exe` cannot be moved while it is running, so "Move MyEnv.exe into this folder as well" is deferred until exit: the app records a relocation plan, a hidden helper process moves the executable after the app exits, and then launches the new executable. Automatic relocation is supported only for single-file builds; development or multi-file builds must move the whole program folder manually.
- After moving the data root, install-record paths are rewritten, and the active Java environment is written again with the new path so `JAVA_HOME` and `PATH` stay valid (administrator rights may be requested again if the system-level value must be synchronized).
- Upgrading from the old layout (`config`, `services`, and `languages` next to the exe) triggers a one-time migration on first launch: install directories are moved, the four JSON files are copied with rewritten paths, and cache/logs are migrated when possible. Failures roll back and keep using the old directories; the old `config` folder is left behind as a backup and can be deleted after verifying the new layout.
- If the old version had separately customized its config directory (the old `config-location.json` pointer), the new single-data-root model cannot automatically reconstruct the scattered directory setup. The old pointer is ignored; copy the four JSON files from the old config directory into `MyEnvHome/config` manually. The application log reports this case.

### Nginx and non-ASCII paths

Nginx can run directly from an install directory containing Chinese characters. MyEnv sets the install directory as the working directory and passes the relative arguments `-p .` and `-c conf/nginx.conf`, so Nginx resolves the config, logs, and PID file relative to that directory instead of receiving a non-ASCII absolute path on the command line.

Passing an absolute Chinese prefix manually (`nginx -p "E:\中文路径\..."`) can still produce `1113: No mapping for the Unicode character exists...`. This is a command-line argument encoding limitation, not a limitation of the directory itself. Junctions created by older MyEnv versions under `%LOCALAPPDATA%\MyEnv\links` are removed on uninstall.

### MySQL and non-ASCII paths

The Windows builds of MySQL 8.4 / 9.7 cannot start from an install path containing Chinese characters or other non-ASCII characters (reading `basedir` / `datadir` fails), and directory junctions are resolved back to the real path, so they do not help either. MyEnv therefore no longer maps any drive letter. Instead, it checks the default install path before installing:

- **Use a different install directory**: choose a new English parent directory for this version only. It installs to `<parent>\<version>` without moving the data root or affecting other installed versions.
- **Migrate MyEnvHome**: move the whole data root to an English path, including every installed component, and optionally select "Move MyEnv.exe into this folder as well" so the program and data share the same ASCII directory. The box is checked by default; after clicking "Continue install" a second confirmation explains the restart and lets you choose data-only migration or cancel. The install can continue as soon as the data has moved; when the install succeeds, the app exits and restarts automatically so the helper can move the executable without interrupting the install. Running services and active install jobs are checked first; if migration fails, the original directory is kept and the install is canceled.
- **Continue with the current directory**: proceed anyway. MyEnv completes the install, but 8.4 / 9.7 will fail to start from such a path, so you accept that risk knowingly.

Closing the prompt without choosing cancels the install; only "continue with the current directory" lets it proceed. The prompt preselects the recommended "Use a different install directory". 5.7 is not affected and always installs directly.

### Java environment variables

Switching versions writes `JAVA_HOME` and `PATH` in the current user's registry. This normally needs no administrator rights. If a system-level setting would shadow the user variables (another JDK in the system `PATH`, or a system `JAVA_HOME` pointing at an old version), MyEnv first requests administrator rights to synchronize the system `JAVA_HOME`; canceling the prompt aborts the switch. Already-open terminals and IDEs must be restarted to pick up the change.

Uninstalling the active version removes the matching user `PATH` entry and clears `JAVA_HOME`. If a switch previously changed the system `JAVA_HOME`, the value recorded before that switch is restored.

> Note: a process `PATH` is built from the system `PATH` followed by the user `PATH`. If the system `PATH` already contains a JDK's `bin` directory, it wins over the user `PATH`. MyEnv detects and reports this, but does not rewrite third-party entries in the system `PATH` on its own.

## Build and clean

- `build.bat` (repository root) publishes Release, x64, self-contained, single-file, compressed output for `MyEnv\MyEnv.csproj` to `build\MyEnv.exe` at the repository root. `MyEnv\Assets` is embedded, and the tray icon is loaded from an embedded resource. The script checks for `dotnet` and the .NET 10 SDK, prints guidance when they are missing, and refuses to overwrite a running `MyEnv.exe`.
- `clean.bat` (repository root) removes `MyEnv\bin`, `MyEnv\obj`, `build\publish`, and `build\MyEnv.exe`, while keeping runtime data under `build\MyEnvHome` (services, languages, config, and cache).

Both scripts are UTF-8 with CRLF line endings and can be run by double-clicking. They use the script folder (the repository root) as the working directory. `.gitignore` excludes `MyEnv\bin`, `MyEnv\obj`, `build`, `.tmp`, `.trash`, and the local-only `AGENTS.local.md`, so a fresh clone can be built by double-clicking `build.bat` with no extra files.

## Known limitations

- Nginx, MySQL, and Java are fully implemented; Redis, Python, and Rust are menu placeholders.
- The official MySQL ZIPs do not bundle the Visual C++ runtime: 5.7 needs the Visual C++ 2013 Redistributable, while 8.x / 9.x need the Visual C++ 2015-2022 Redistributable. Without the matching DLLs, `mysqld` fails to start until the Microsoft runtime is installed.
- MySQL runs as an ordinary process and is never registered as a Windows service. If "stop all running services when exiting" is off, MySQL keeps running after MyEnv exits and is picked up again on the next launch. Nothing starts automatically at boot.
- The AnyHost scope creates `root@'%'` with full privileges. Use a strong password and configure firewall / network exposure yourself when remote access is needed; MyEnv does not change firewall rules.
- MySQL 8.4 / 9.7 require an ASCII-only install path; `mysqld` fails to start otherwise. The install prompt offers an English directory or a data-root migration, and also allows proceeding anyway. 5.7 is unaffected.
- A custom install directory lives outside the data root. Uninstalling deletes it only when MyEnv created and recorded it as a custom directory; instances imported with Use original directory still only lose their record.
- Local import only checks that the key executable and main configuration exist; file integrity and checksums are not verified. Version detection relies on the component's own command-line output and must be corrected manually when detection fails. The selected folder must be an extracted component root, not a compressed archive.
- With Use original directory, no extra disk space is used, but deleting, moving, or renaming the original folder breaks the instance. Uninstalling only removes the record and leaves the files untouched. Copy to install directory uses an extra copy of disk space.
- Moving the data root migrates every installed component and can take a while for large JDKs on a cross-drive move; do not close the app during the migration.
- Automatic `MyEnv.exe` relocation is available only in single-file builds and cannot happen until the app exits. If the source or target directory is not writable, or a file with the same name already exists at the target, the error is reported before any data is moved, so the app never ends up with data in one place and the executable in another. The MySQL non-ASCII flow exits and restarts automatically after a successful install; a failed or canceled install does not exit automatically, and the relocation stays scheduled for the next exit. If other installs are running, the app waits for all of them to finish; if any of them fails or is canceled, it does not auto-exit, so error messages stay visible. Development or multi-file builds must move the whole program folder manually.
- The configuration editor lists files reachable from the main configuration's `include` directives plus `.conf` files in the suggested configuration directories that are not loaded yet (marked Unloaded). Files in other directories or with other extensions are not listed. Nginx formatting normalizes indentation and whitespace but does not reorder directives or rewrite quoted text and `#` comments.
- Install jobs live only while the app is running: exiting MyEnv stops unfinished downloads, but the partial file stays under `cache/` and resumes when the same version from the same source is installed again. Segmented downloads preallocate the `.part` file to the full archive size, so an unfinished download occupies as much disk space as the complete archive.
- The Download center shows running, paused, and failed tasks only; completed or canceled jobs are not kept as history. Finished installs appear as Installed on the Service and Language pages.
- Segmented downloading requires HTTP Range support. If the server does not support ranges, returns inconsistent range metadata, or changes the file mid-download, MyEnv discards the partial data and falls back to a single connection, so a corrupt archive is never produced. If the network throttles concurrent connections, the gain from segmentation is correspondingly smaller.
- No startup entries or Windows services are created; services are started from MyEnv.
- Nginx management targets instances installed by MyEnv; stop matches processes under the install directory using the currently configured executable name (`nginx.exe` by default).
- Language switching still targets one active version per machine; there is no per-project multi-version switching. Other JDK entries already present in the system `PATH` are detected and reported but not removed automatically, and may need manual cleanup before old terminals see the new version.
- Builds are not code-signed, so SmartScreen may warn when distributing the exe.
