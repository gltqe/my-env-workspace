using MyEnv.Models;
using MyEnv.Modules;
using MyEnv.Services;
using MyEnv.Services.FileServers;

namespace MyEnv.Core;

/// <summary>
/// 应用的组合根：在启动时创建所有共享服务，并交给各个页面使用。
/// 这样页面不需要自己 new 依赖，测试或以后替换实现也更方便。
/// </summary>
public sealed class AppHost
{
    public static AppHost? Current { get; private set; }

    public AppRepository Repository { get; }

    public PortService PortService { get; }

    public DownloadService DownloadService { get; }

    public NginxService NginxService { get; }

    public MySqlService MySqlService { get; }

    public PostgreSqlService PostgreSqlService { get; }

    public RedisService RedisService { get; }

    /// <summary>进程内 FTP 文件服务器（左侧“文件服务”分组）。</summary>
    public FtpFileServerService FtpFileServer { get; }

    /// <summary>进程内 WebDAV 文件服务器（左侧“文件服务”分组）。</summary>
    public WebDavFileServerService WebDavFileServer { get; }

    public ServiceManager ServiceManager { get; }

    public JavaEnvironmentService JavaEnvironmentService { get; }

    public JavaScriptEnvironmentService JavaScriptEnvironmentService { get; }

    /// <summary>npm 安装源（用户级 .npmrc）的读取与切换入口。</summary>
    public NpmRegistryService NpmRegistryService { get; }

    public LanguageManager LanguageManager { get; }

    /// <summary>MySQL 按版本保存的初始化设置草稿。</summary>
    public MySqlSetupDraftStore MySqlSetupDrafts { get; }

    /// <summary>PostgreSQL 按版本保存的初始化设置草稿。</summary>
    public PostgreSqlSetupDraftStore PostgreSqlSetupDrafts { get; }

    /// <summary>后台安装任务调度器。任务生命周期独立于安装页，切换页面不会中断。</summary>
    public InstallJobManager InstallJobManager { get; }

    /// <summary>数据根目录迁移的统一入口。</summary>
    /// <summary>在线版本清单：启动读缓存、后台刷新和换源统一通过它完成。</summary>
    public Services.Catalog.CatalogService CatalogService { get; }

    public DataRootManager DataRootManager { get; }

    private AppHost(
        AppRepository repository,
        PortService portService,
        DownloadService downloadService,
        NginxService nginxService,
        MySqlService mySqlService,
        PostgreSqlService postgreSqlService,
        RedisService redisService,
        FtpFileServerService ftpFileServer,
        WebDavFileServerService webDavFileServer,
        ServiceManager serviceManager,
        JavaEnvironmentService javaEnvironmentService,
        JavaScriptEnvironmentService javaScriptEnvironmentService,
        NpmRegistryService npmRegistryService,
        LanguageManager languageManager,
        MySqlSetupDraftStore mySqlSetupDrafts,
        PostgreSqlSetupDraftStore postgreSqlSetupDrafts,
        InstallJobManager installJobManager,
        Services.Catalog.CatalogService catalogService,
        DataRootManager dataRootManager)
    {
        Repository = repository;
        PortService = portService;
        DownloadService = downloadService;
        NginxService = nginxService;
        MySqlService = mySqlService;
        PostgreSqlService = postgreSqlService;
        RedisService = redisService;
        FtpFileServer = ftpFileServer;
        WebDavFileServer = webDavFileServer;
        ServiceManager = serviceManager;
        JavaEnvironmentService = javaEnvironmentService;
        JavaScriptEnvironmentService = javaScriptEnvironmentService;
        NpmRegistryService = npmRegistryService;
        LanguageManager = languageManager;
        MySqlSetupDrafts = mySqlSetupDrafts;
        PostgreSqlSetupDrafts = postgreSqlSetupDrafts;
        InstallJobManager = installJobManager;
        CatalogService = catalogService;
        DataRootManager = dataRootManager;
    }

    public static AppHost Create()
    {
        if (Current is not null)
        {
            return Current;
        }

        var repository = new AppRepository();
        repository.Initialize();

        var catalogService = new Services.Catalog.CatalogService(repository);
        catalogService.InitializeFromCache();

        var portService = new PortService();
        var downloadService = new DownloadService();
        var nginxService = new NginxService(repository, portService);
        var mySqlService = new MySqlService(repository, portService);
        var postgreSqlService = new PostgreSqlService(repository, portService);
        var redisService = new RedisService(repository, portService);

        // 进程内文件服务器：不需要下载安装包，配置 / 日志 / 默认根目录都位于数据根目录内。
        var ftpFileServer = new FtpFileServerService(repository, portService);
        var webDavFileServer = new WebDavFileServerService(repository, portService);

        // 安装页草稿同时被安装对话框和服务模块使用：模块卸载时会清除对应版本的草稿，
        // 所以要在创建模块之前先建好。
        var mySqlSetupDrafts = new MySqlSetupDraftStore(repository);
        var postgreSqlSetupDrafts = new PostgreSqlSetupDraftStore(repository);

        // 每个软件一个模块：ServiceManager 只依赖统一接口，新增软件时只需注册新模块。
        var serviceModules = new ServiceModuleRegistry(
        [
            new NginxServiceModule(nginxService),
            new MySqlServiceModule(mySqlService, mySqlSetupDrafts),
            new PostgreSqlServiceModule(postgreSqlService, postgreSqlSetupDrafts),
            new RedisServiceModule(redisService)
        ]);
        var serviceManager = new ServiceManager(
            repository,
            downloadService,
            portService,
            serviceModules);

        var javaEnvironmentService = new JavaEnvironmentService(repository);
        var javaScriptEnvironmentService = new JavaScriptEnvironmentService(repository);
        var npmRegistryService = new NpmRegistryService();
        var languageModules = new LanguageModuleRegistry(
        [
            new JavaLanguageModule(ComponentCatalog.JavaOpenJdkId, javaEnvironmentService),
            new JavaLanguageModule(ComponentCatalog.JavaOracleId, javaEnvironmentService),
            new JavaLanguageModule(ComponentCatalog.JavaZuluId, javaEnvironmentService),
            new JavaScriptLanguageModule(javaScriptEnvironmentService)
        ]);
        var languageManager = new LanguageManager(repository, downloadService, languageModules);

        var installJobManager = new InstallJobManager(repository, serviceManager, languageManager);
        var dataRootManager = new DataRootManager(
            repository,
            serviceManager,
            javaEnvironmentService,
            javaScriptEnvironmentService,
            installJobManager,
            [ftpFileServer, webDavFileServer]);

        Current = new AppHost(
            repository,
            portService,
            downloadService,
            nginxService,
            mySqlService,
            postgreSqlService,
            redisService,
            ftpFileServer,
            webDavFileServer,
            serviceManager,
            javaEnvironmentService,
            javaScriptEnvironmentService,
            npmRegistryService,
            languageManager,
            mySqlSetupDrafts,
            postgreSqlSetupDrafts,
            installJobManager,
            catalogService,
            dataRootManager);
        return Current;
    }

    /// <summary>按组件 Id 获取进程内文件服务器；不是 FTP / WebDAV 时返回 null。</summary>
    public IFileServerService? FindFileServer(string? componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId))
        {
            return null;
        }

        if (string.Equals(componentId, ComponentCatalog.FtpId, StringComparison.OrdinalIgnoreCase))
        {
            return FtpFileServer;
        }

        return string.Equals(componentId, ComponentCatalog.WebDavId, StringComparison.OrdinalIgnoreCase)
            ? WebDavFileServer
            : null;
    }

    /// <summary>依次停止所有正在运行的进程内文件服务器，返回失败项描述。</summary>
    public async Task<IReadOnlyList<string>> StopAllFileServersAsync()
    {
        var failures = new List<string>();
        foreach (var server in new IFileServerService[] { FtpFileServer, WebDavFileServer })
        {
            try
            {
                if (!server.IsRunning)
                {
                    continue;
                }

                await server.StopAsync();
            }
            catch (Exception ex)
            {
                failures.Add($"{server.ProtocolName}：{ex.Message}");
                AppLog.Warn($"停止文件服务失败：{server.ProtocolName}，{ex.Message}");
            }
        }

        return failures;
    }
}
