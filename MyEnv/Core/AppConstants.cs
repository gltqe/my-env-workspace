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
    public const string MigrationStagingFolderName = "MyEnvHome.migrating";
    public const string DataRootPointerFileName = "data-root.json";
    public const string LegacyConfigPointerFileName = "config-location.json";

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
    public const string MySqlSetupDraftsFileName = "mysql-setup-drafts.json";
    public const string CacheFolderName = "cache";
    public const string LogsFolderName = "logs";
    public const string ServicesFolderName = "services";
    public const string LanguagesFolderName = "languages";

    // 旧版本曾用目录联接规避 Nginx 中文路径问题；现在仅保留路径常量用于卸载时清理遗留联接。
    public const string LocalDataFolderName = "MyEnv";
    public const string RuntimeLinksFolderName = "links";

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

    // 配置编辑窗口：独立窗口，可拖动、可调整大小
    public const int ConfigEditorWindowWidth = 1100;
    public const int ConfigEditorWindowHeight = 720;
    public const int ConfigEditorMinimumWidth = 900;
    public const int ConfigEditorMinimumHeight = 560;

    // 版本检测：运行 nginx -v / java -version 并解析输出，超时后按检测失败处理
    public const int VersionDetectionTimeoutMilliseconds = 8000;

    // 全局快捷键：0x4D45 即字符 “ME”
    public const int HotkeyId = 0x4D45;

    // 单实例：命名互斥量负责禁止多开，就绪事件负责避免“第二次启动时第一次还没准备好窗口”。
    public const string SingleInstanceMutexName = @"Local\MyEnv.SingleInstance";
    public const string SingleInstanceReadyEventName = @"Local\MyEnv.SingleInstance.Ready";
    public const string SingleInstanceShowMessageName = "MyEnv.ShowMainWindow.6B1D2C7A";
    public const int SingleInstanceReadyTimeoutMilliseconds = 5000;

    // App.xaml 中“滚动条跨满整个末端”的 ScrollViewer 样式键。
    public const string FullLengthScrollViewerStyleKey = "FullLengthScrollViewerStyle";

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

    // 图标资源（嵌入到 exe 中，单文件发布时依然可用）
    public const string EmbeddedTrayIconName = "MyEnv.Assets.app.ico";
}
