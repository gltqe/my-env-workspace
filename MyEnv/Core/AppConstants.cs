namespace MyEnv.Core;

/// <summary>
/// 全项目共用的常量。需要参与逻辑判断的字符串、数值都集中放在这里，避免散落硬编码。
/// </summary>
public static class AppConstants
{
    public const string DefaultAppName = "MyEnv";

    // 程序自身的文件名，用于单文件发布检测和 exe 迁移。
    public const string ApplicationExecutableFileName = "MyEnv.exe";
    public const string ApplicationAssemblyFileName = "MyEnv.dll";

    // 数据目录与文件名
    // 所有运行时数据默认集中在 exe 同级的 MyEnvHome 目录，方便整体备份或迁移。
    // 用户只能修改“数据根目录”，config/cache/logs/services/languages 都由它派生。
    public const string HomeFolderName = "MyEnvHome";
    public const string DataRootPointerFileName = "data-root.json";

    // 迁移 MyEnv.exe 时使用：计划文件放在旧 exe 旁边，由退出后运行的辅助进程读取；
    // 结果文件放在临时目录，下一次启动时读取并向用户提示迁移成功或失败。
    public const string RelocationPlanFileName = "MyEnv.relocate.json";
    public const string RelocationResultFileName = "MyEnv-relocation-result.txt";

    // 安装完成并安排好 exe 迁移后，先显示提示再自动退出；给用户留出看清提示的时间。
    public const int RelocationRestartDelayMilliseconds = 2000;
    public const string DefaultConfigFolderName = "config";
    public const string SettingsFileName = "settings.json";
    public const string InstalledServicesFileName = "installed-services.json";
    public const string InstalledLanguagesFileName = "installed-languages.json";
    public const string RuntimeStateFileName = "runtime-state.json";
    public const string DownloadCatalogCacheFileName = "download-catalog-cache.json";

    /// <summary>当前本地数据格式版本；旧设置缺少版本字段时为 0，会执行一次安全清理。</summary>
    public const int CurrentDataSchemaVersion = 2;
    public const string MySqlSetupDraftsFileName = "mysql-setup-drafts.json";
    public const string PostgreSqlSetupDraftsFileName = "postgresql-setup-drafts.json";

    public const string CacheFolderName = "cache";
    public const string LogsFolderName = "logs";

    // 安装包缓存保留策略对应的天数。枚举本身只表达“保留多久”，
    // 具体天数集中在这里，清理服务和设置页的文案都使用同一组数值。
    public const int ArchiveRetentionThreeDays = 3;
    public const int ArchiveRetentionSevenDays = 7;
    public const int ArchiveRetentionThirtyDays = 30;
    public const int ArchiveRetentionOneHundredFiftyDays = 150;
    public const string ServicesFolderName = "services";
    public const string LanguagesFolderName = "languages";

    // 进程内文件服务器（FTP / WebDAV）：不需要下载安装目录，默认文件根目录放在数据根目录下，
    // 配置写入 config/，日志写入 logs/，随数据根目录整体迁移。
    public const string FileServersFolderName = "file-servers";
    public const string FtpConfigFileName = "ftp.json";
    public const string WebDavConfigFileName = "webdav.json";
    public const string FtpLogFileName = "ftp.log";
    public const string WebDavLogFileName = "webdav.log";

    // 左侧菜单分组新增组件（FTP / WebDAV）时提升菜单目录版本：
    // 老用户的 EnabledServiceIds 持久化在 settings.json 中，需要按版本补入新组件。
    public const int CurrentMenuCatalogVersion = 2;

    // 窗口尺寸
    public const int DefaultWindowWidth = 1280;
    public const int DefaultWindowHeight = 820;
    public const int MinimumWindowWidth = 980;
    public const int MinimumWindowHeight = 640;

    // 下载
    // 缓冲区从 80 KB 提高到 1 MB：大文件可以明显减少系统调用和异步调度次数。
    public const int DownloadBufferSize = 1024 * 1024;
    public const int DownloadProgressIntervalMilliseconds = 200;
    public const int DownloadConnectTimeoutSeconds = 30;

    // 分段下载：单条连接容易被服务器或代理限速，大文件切成多个区间并发下载。
    // 小于 2 MB 的文件收益不明显，直接走单连接。
    public const int DownloadMultiConnectionThresholdBytes = 2 * 1024 * 1024;
    public const int DownloadMaxConnections = 8;
    public const int DownloadChunkSizeBytes = 4 * 1024 * 1024;
    public const int DownloadMinChunkSizeBytes = 1 * 1024 * 1024;

    // 网络停滞检测：连续这么久收不到任何数据就视为连接卡死，重新连接并从断点继续。
    public const int DownloadStallTimeoutSeconds = 15;

    // 失败重试：最多重试 5 次，间隔按 800ms 起步指数增长（上限 10 秒）。
    public const int DownloadMaxRetryAttempts = 5;
    public const int DownloadRetryBaseDelayMilliseconds = 800;

    // 分段进度写盘间隔：比界面刷新慢，避免频繁写磁盘。
    public const int DownloadStateSaveIntervalMilliseconds = 2000;

    // 服务
    public const int NginxDefaultPortStart = 8080;
    public const int MinTcpPort = 1;
    public const int MaxTcpPort = 65535;
    public const int PortCheckAttempts = 200;
    public const int ProcessStopWaitMilliseconds = 5000;
    public const int ConfigTestTimeoutMilliseconds = 20000;

    // Nginx 主程序的默认文件名。用户可以重命名，便于在任务管理器中区分多个实例。
    public const string NginxExecutableFileName = "nginx.exe";

    // ---------------- MySQL ----------------
    // MySQL 的目录结构与 Nginx 不同：主程序在 bin 下，配置、数据都放在安装根目录。
    public const string MySqlExecutableFileName = "mysqld.exe";
    public const string MySqlClientFileName = "mysql.exe";
    public const string MySqlAdminFileName = "mysqladmin.exe";
    public const string MySqlBinFolderName = "bin";
    public const string MySqlConfigFileName = "my.ini";
    public const string MySqlDataFolderName = "data";

    // MySQL 的临时文件目录。Windows 版 mysqld 在没有配置 tmpdir 时会使用
    // TMPDIR / TEMP / TMP 指向的系统临时目录；显式放在安装目录内，
    // 才能保证排序、临时表等文件也随安装目录一起删除。
    public const string MySqlTempFolderName = "tmp";
    public const string MySqlSystemDatabaseFolderName = "mysql";

    // 安装时用 DPAPI 加密保存 root 密码，文件放在 data 目录中；
    // 删除安装目录时会一起删掉，不会在系统其他位置留下凭据。
    public const string MySqlCredentialFileName = ".myenv-root.dat";

    // MySQL 错误日志扩展名。默认文件名是“计算机名 + 扩展名”，
    // 启动参数 --log-error 和日志窗口都使用这个规则，避免两边对不上。
    public const string MySqlErrorLogExtension = ".err";

    // 首次初始化的密码规则。上限避免生成超长 SQL，下限保证基本强度。
    public const int MySqlPasswordMinLength = 8;
    public const int MySqlPasswordMaxLength = 128;

    // 常用配置表单的默认值与校验范围。配置里没有写某一项时，界面显示这些默认值；
    // 用户不修改就不会写回配置，因此不会改变 MySQL 自身的隐式默认行为。
    public const int MySqlDefaultMaxConnections = 151;
    public const int MySqlMaxConnectionsLimit = 100000;
    public const string MySqlDefaultMaxAllowedPacket = "64M";
    public const string MySqlDefaultCharacterSet = "utf8mb4";
    public const double MySqlDefaultLongQueryTimeSeconds = 10;
    public const int MySqlMaxAllowedPacketMinBytes = 1024;
    public const long MySqlMaxAllowedPacketMaxBytes = 1024L * 1024 * 1024;
    public const double MySqlLongQueryTimeMaxSeconds = 604800;

    // 用户没有填写密码时自动生成的随机密码长度与字符集。
    // 刻意去掉单引号、双引号、反斜杠等需要额外转义的字符，降低 SQL 转义出错的风险。
    public const int MySqlGeneratedPasswordLength = 16;
    public const string MySqlGeneratedPasswordAlphabet =
        "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*";

    // 初始化（建库）比普通启动慢，首次启动还要等待 InnoDB 初始化。
    public const int MySqlInitializeTimeoutMilliseconds = 180_000;
    public const int MySqlStartTimeoutMilliseconds = 60_000;
    public const int MySqlStopTimeoutMilliseconds = 20_000;
    public const int MySqlClientTimeoutMilliseconds = 30_000;

    // 启动等待期间轮询错误日志的间隔；日志不长，250ms 足够及时发现问题和就绪行。
    public const int MySqlStartupLogPollIntervalMilliseconds = 250;

    // 启动后连续这么久既没有新的日志输出、也没有监听端口，就提前判定失败。
    // 正常情况下 mysqld 会在几秒内开始输出 InnoDB 初始化日志；
    // 真正的大库崩溃恢复会持续写日志，因此不会误伤耗时较长的启动。
    public const int MySqlStartupNoProgressTimeoutMilliseconds = 20_000;

    // ---------------- PostgreSQL ----------------
    // PostgreSQL 使用 EnterpriseDB 提供的 Windows 二进制 ZIP 包。
    // 压缩包顶层是 pgsql，由 ArchiveInstaller 自动去掉，所以安装根目录下直接是 bin / data。
    public const string PostgreSqlExecutableFileName = "postgres.exe";
    public const string PostgreSqlInitDbFileName = "initdb.exe";
    public const string PostgreSqlCtlFileName = "pg_ctl.exe";
    public const string PostgreSqlClientFileName = "psql.exe";
    public const string PostgreSqlBinFolderName = "bin";
    public const string PostgreSqlDataFolderName = "data";
    public const string PostgreSqlConfigFileName = "postgresql.conf";
    public const string PostgreSqlAutoConfigFileName = "postgresql.auto.conf";
    public const string PostgreSqlHbaFileName = "pg_hba.conf";
    public const string PostgreSqlVersionFileName = "PG_VERSION";
    public const string PostgreSqlLogFolderName = "log";
    public const string PostgreSqlLogFileName = "postgresql.log";

    // 配置中未显式写 port 时 PostgreSQL 使用的默认端口。
    // 读取外部配置、在外部工具里删掉 port 时，需要按实际默认值同步界面。
    public const int PostgreSqlDefaultPort = 5432;

    // initdb 首次创建的超级用户默认名称。PostgreSQL 没有 root 账号，默认使用 postgres；
    // 用户可以在安装设置里改成自定义名称，之后常用配置也能重命名该账号。
    public const string PostgreSqlSuperUserName = "postgres";

    // PostgreSQL 标识符最长 63 字节；超级用户名只允许 ASCII 字符，因此字符数等于字节数。
    public const int PostgreSqlSuperUserNameMaxLength = 63;

    // PostgreSQL 不允许当前登录账号重命名自己。改名时先创建一个随机命名的临时超级用户，
    // 用它执行 ALTER ROLE ... RENAME TO，完成后再删除。前缀不能以 pg_ 开头。
    public const string PostgreSqlTemporaryRolePrefix = "myenv_rename_";
    public const int PostgreSqlTemporaryRoleSuffixLength = 10;

    // 安装时用 DPAPI 加密保存超级用户密码，文件放在 data 目录中；
    // 删除安装目录时会一起删掉，不会在系统其他位置留下凭据。
    public const string PostgreSqlCredentialFileName = ".myenv-postgres.dat";

    // 密码规则与 MySQL 保持一致：8~128 个字符，不允许控制字符。
    public const int PostgreSqlPasswordMinLength = 8;
    public const int PostgreSqlPasswordMaxLength = 128;
    public const int PostgreSqlGeneratedPasswordLength = 16;
    public const string PostgreSqlGeneratedPasswordAlphabet =
        "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*";

    // initdb 需要创建系统表，比普通启动慢；首次启动还要写 WAL 并完成 checkpoint。
    public const int PostgreSqlInitializeTimeoutMilliseconds = 180_000;
    public const int PostgreSqlStartTimeoutMilliseconds = 60_000;
    public const int PostgreSqlStopTimeoutMilliseconds = 20_000;
    public const int PostgreSqlClientTimeoutMilliseconds = 30_000;
    public const int PostgreSqlStartupPollIntervalMilliseconds = 300;

    // 常用配置表单的默认值与校验范围。配置里没有写某一项时，界面显示这些默认值；
    // 用户不修改就不会写回配置，因此不会改变 PostgreSQL 自身的隐式默认行为。
    public const int PostgreSqlDefaultMaxConnections = 100;
    public const int PostgreSqlMaxConnectionsLimit = 100_000;
    public const string PostgreSqlDefaultSharedBuffers = "128MB";
    public const string PostgreSqlDefaultWorkMem = "4MB";
    public const string PostgreSqlDefaultMaintenanceWorkMem = "64MB";
    public const string PostgreSqlDefaultEffectiveCacheSize = "4GB";
    public const long PostgreSqlMemorySettingMinBytes = 128L * 1024;
    public const long PostgreSqlMemorySettingMaxBytes = 1024L * 1024 * 1024 * 1024;
    public const int PostgreSqlLogMinDurationMaxMilliseconds = 2_147_483_647;

    // PostgreSQL 常用配置窗口比 MySQL 多两组内存参数，使用更宽的窗口。
    public const int PostgreSqlCommonConfigWindowWidth = 920;
    public const int PostgreSqlCommonConfigWindowHeight = 860;
    public const int PostgreSqlCommonConfigMinimumWidth = 720;
    public const int PostgreSqlCommonConfigMinimumHeight = 620;

    // ---------------- Redis ----------------
    // Redis 官方不提供 Windows 版本，使用 redis-windows 社区构建。
    // 压缩包解压后 redis-server.exe、redis-cli.exe、redis.conf 都在根目录。
    public const string RedisExecutableFileName = "redis-server.exe";
    public const string RedisClientFileName = "redis-cli.exe";
    public const string RedisConfigFileName = "redis.conf";
    public const string RedisLogsFolderName = "logs";
    public const string RedisLogFileName = "redis.log";
    public const string RedisDataFolderName = "data";

    // 这些默认值会写进自动生成的配置，同时用于解析旧配置时判断相对路径。
    public const string RedisDefaultBindAddress = "127.0.0.1";
    public const string RedisDefaultLogRelativePath = "./logs/redis.log";
    public const string RedisDefaultDataRelativePath = "./data";

    // Redis 密码可以为空（表示不设置 requirepass）；上限避免生成超长配置行。
    public const int RedisPasswordMaxLength = 128;

    // redis-cli 从环境变量读取密码，避免密码出现在命令行和任务管理器中。
    public const string RedisClientAuthEnvironmentVariable = "REDISCLI_AUTH";

    // Redis 常用配置的默认值与校验范围。与 MySQL 一样，配置里缺失时只用于界面显示，
    // 未修改就不会写回 redis.conf。
    public const string RedisDefaultMaxMemory = "0";
    public const int RedisDefaultDatabases = 16;
    public const int RedisDefaultMaxClients = 10000;
    public const int RedisMaxDatabasesLimit = 1_000_000;
    public const int RedisMaxClientsLimit = 1_000_000;
    public const int RedisTimeoutMaxSeconds = 2_147_483_647;

    // RDB 快照规则（save 秒数 修改键数）的校验范围。
    // 两个值都必须是正整数；规则数量设上限，避免误操作生成超长配置。
    public const int RedisRdbSaveSecondsMax = 2_147_483_647;
    public const int RedisRdbSaveChangesMax = 2_147_483_647;
    public const int RedisRdbSaveRuleMaxCount = 64;

    // Redis 启动很快，但首次加载较大的 RDB / AOF 可能稍慢。
    public const int RedisStartTimeoutMilliseconds = 30_000;
    public const int RedisStopTimeoutMilliseconds = 15_000;
    public const int RedisClientTimeoutMilliseconds = 15_000;
    public const int RedisStartupPollIntervalMilliseconds = 200;

    // redis-server 准备接收连接时写入日志的关键字。
    public const string RedisReadyLogMarker = "Ready to accept connections";

    // 可执行文件名统一使用这个扩展名；用户忘记输入时会自动补全。
    public const string ExecutableFileExtension = ".exe";

    // 可执行文件名长度上限，避免误输入超长名称。
    public const int ServiceExecutableNameMaxLength = 64;

    // 日志查看
    public const int DefaultLogLineCount = 200;
    public static readonly int[] LogLineOptions = [100, 200, 500, 1000, 2000];
    public const int LogRefreshIntervalMilliseconds = 1500;
    public const int TailReadChunkSize = 16 * 1024;

    // 日志距离底部小于这个像素值时就认为用户仍在“跟随末尾”，刷新后自动滚动到最新内容；
    // 否则保留用户当前的滚动位置，避免阅读旧日志时被强行拉回。
    public const double LogAutoScrollBottomThreshold = 24;

    // 日志查看窗口：独立窗口，支持拖动和调整大小
    public const int LogViewerWindowWidth = 960;
    public const int LogViewerWindowHeight = 640;
    public const int LogViewerMinimumWidth = 720;
    public const int LogViewerMinimumHeight = 460;

    // 文件服务（FTP / WebDAV）日志窗口：独立窗口，可拖动和调整大小
    public const int FileServerLogWindowWidth = 960;
    public const int FileServerLogWindowHeight = 640;
    public const int FileServerLogMinimumWidth = 760;
    public const int FileServerLogMinimumHeight = 480;

    // 配置编辑窗口：独立窗口，可拖动、可调整大小
    public const int ConfigEditorWindowWidth = 1100;
    public const int ConfigEditorWindowHeight = 720;
    public const int ConfigEditorMinimumWidth = 900;
    public const int ConfigEditorMinimumHeight = 560;

    // MySQL / Redis 常用配置窗口：比配置编辑器小，只容纳一张表单。
    // 两个窗口共用同一组尺寸，保证打开位置和操作习惯一致。
    public const int CommonConfigWindowWidth = 780;
    public const int CommonConfigWindowHeight = 720;
    public const int CommonConfigMinimumWidth = 600;
    public const int CommonConfigMinimumHeight = 520;

    // Redis 常用配置比 MySQL 多一组逐条编辑的 RDB 快照规则，使用更宽的窗口；
    // 高度受限时内容区仍可滚动。
    public const int RedisCommonConfigWindowWidth = 920;
    public const int RedisCommonConfigWindowHeight = 820;
    public const int RedisCommonConfigMinimumWidth = 720;
    public const int RedisCommonConfigMinimumHeight = 600;

    // 版本检测：运行 nginx -v / java -version 并解析输出，超时后按检测失败处理
    public const int VersionDetectionTimeoutMilliseconds = 8000;

    // 全局快捷键：0x4D45 即字符 “ME”
    public const int HotkeyId = 0x4D45;

    // 单实例：命名互斥量负责禁止多开，就绪事件负责避免“第二次启动时第一次还没准备好窗口”。
    public const string SingleInstanceMutexName = @"Local\MyEnv.SingleInstance";
    public const string SingleInstanceReadyEventName = @"Local\MyEnv.SingleInstance.Ready";
    public const string SingleInstanceShowMessageName = "MyEnv.ShowMainWindow.6B1D2C7A";
    public const int SingleInstanceReadyTimeoutMilliseconds = 5000;

    /// <summary>提权重启时新进程等待旧进程退出的最长时间。</summary>
    public const int ElevatedRestartWaitTimeoutMilliseconds = 15000;

    // App.xaml 中“滚动条跨满整个末端”的 ScrollViewer 样式键。
    public const string FullLengthScrollViewerStyleKey = "FullLengthScrollViewerStyle";

    // App.xaml 中共用的文字样式 / 字体资源键，代码创建界面元素时按主题资源引用。
    public const string DialogHintTextStyleKey = "DialogHintTextStyle";
    public const string DialogErrorTextStyleKey = "DialogErrorTextStyle";
    public const string CodeFontFamilyKey = "CodeFontFamily";

    // 配置编辑器：输入停顿后再重新着色，避免每敲一个字符都全量扫描。
    public const int ConfigHighlightDebounceMilliseconds = 180;

    // 超过这个长度就不再语法着色：全文逐段设置颜色会明显拖慢界面，
    // 而正常配置文件远小于这个规模。
    public const int ConfigHighlightMaxLength = 200_000;

    // 单次粘贴允许的最大字符数，避免误把超大文本粘进编辑器导致界面卡死。
    public const int ConfigPasteMaxLength = 1_000_000;

    // 撤销快照：输入停顿一段时间后把当前内容记为一个可撤销状态，
    // 连续快速输入会合并成一步撤销，而不是每敲一个字就产生一步。
    public const int ConfigUndoSnapshotDelayMilliseconds = 500;

    // 最多保留多少个撤销状态，避免超长文件反复编辑时占用过多内存。
    public const int ConfigUndoMaxStates = 50;

    // 复制到剪贴板时统一使用 Windows 常见的 CRLF 换行，
    // 这样粘贴到记事本、浏览器等其他程序时换行不会丢失。
    public const string ClipboardLineEnding = "\r\n";

    // 配置格式化：每一级缩进的空格数。
    public const int ConfigIndentSize = 4;

    // 配置发现：沿 include 递归扫描时最多收集的文件数，避免异常配置导致死循环或卡顿。
    public const int ConfigDiscoveryMaxFiles = 500;

    // 设置页：滚动停止后同步第二侧栏的选中项；点击侧栏滚动时暂停同步，避免选中项来回跳动。
    public const int SettingsSectionSyncDebounceMilliseconds = 120;
    public const int SettingsSectionScrollSuppressMilliseconds = 700;

    // 卡片顶部进入这条线（距视口顶部）后，就认为它成为了当前分类。
    public const double SettingsSectionScrollThreshold = 96;

    // 用户 PATH 的最大长度，避免超过注册表限制
    public const int MaxUserPathLength = 30000;

    // 浮动提示
    public const int ToastDurationMilliseconds = 3200;
    // 警告和错误需要更长的阅读时间，但都必须在阅读后自动消失，不留下常驻横幅。
    public const int ToastWarningDurationMilliseconds = 5000;
    public const int ToastErrorDurationMilliseconds = 6500;
    public const int ToastFadeMilliseconds = 200;
    public const int ToastMaxVisible = 3;

    // 日志窗口的自动刷新失败会周期性重复触发；相同错误在这个间隔内只提示一次，避免刷屏。
    public const int LogErrorToastIntervalMilliseconds = 10_000;

    // 旧数据目录迁移：移动目录可能被杀毒软件或资源管理器短暂占用，失败时重试几次
    public const int MigrationMoveRetryCount = 6;
    public const int MigrationMoveRetryDelayMilliseconds = 300;

    // 数据刷新
    public const int OverviewRefreshIntervalMilliseconds = 5000;
    public const int ServicePageRefreshIntervalMilliseconds = 5000;

    // 概览页“正在下载”卡片最多展示的任务数量；更多任务引导用户去“下载”页面查看。
    public const int OverviewDownloadItemLimit = 3;

    // 概览页 MyEnvHome 磁盘占用统计间隔：遍历目录有开销，不需要跟随 5 秒刷新每次都重算。
    public const int OverviewDiskUsageRefreshIntervalMilliseconds = 15000;

    // 安装页版本列表的分页大小。支持版本超过这个数量时才显示搜索、筛选和翻页工具条。
    public const int InstallVersionPageSize = 5;

    // ---------------- JavaScript ----------------
    // Node.js 官方 Windows 压缩包解压后，根目录直接包含 node.exe、npm.cmd 和 node_modules；
    // npm 不需要单独安装，切换 Node.js 版本时 npm 会一起切换。
    public const string JavaScriptExecutableFileName = "node.exe";
    public const string JavaScriptNpmCommandFileName = "npm.cmd";
    public const string JavaScriptNodeModulesFolderName = "node_modules";
    public const string JavaScriptNpmFolderName = "npm";
    public const string JavaScriptNpmBinFolderName = "bin";
    public const string JavaScriptNpmCliFileName = "npm-cli.js";

    // npm 的用户级配置文件。切换安装源时只修改这一份，不影响项目的 .npmrc。
    public const string NpmUserConfigFileName = ".npmrc";
    public const string NpmRegistryConfigKey = "registry";

    // 读取 npm / node 版本时只执行一次短命令，超时后按失败处理。
    public const int JavaScriptVersionQueryTimeoutMilliseconds = 8000;

    // 图标资源（嵌入到 exe 中，单文件发布时依然可用）
    public const string EmbeddedTrayIconName = "MyEnv.Assets.app.ico";
}
