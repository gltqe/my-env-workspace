using MyEnv.Services;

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

    public ServiceManager ServiceManager { get; }

    public JavaEnvironmentService JavaEnvironmentService { get; }

    public LanguageManager LanguageManager { get; }

    /// <summary>后台安装任务调度器。任务生命周期独立于安装页，切换页面不会中断。</summary>
    public InstallJobManager InstallJobManager { get; }

    private AppHost(
        AppRepository repository,
        PortService portService,
        DownloadService downloadService,
        NginxService nginxService,
        ServiceManager serviceManager,
        JavaEnvironmentService javaEnvironmentService,
        LanguageManager languageManager,
        InstallJobManager installJobManager)
    {
        Repository = repository;
        PortService = portService;
        DownloadService = downloadService;
        NginxService = nginxService;
        ServiceManager = serviceManager;
        JavaEnvironmentService = javaEnvironmentService;
        LanguageManager = languageManager;
        InstallJobManager = installJobManager;
    }

    public static AppHost Create()
    {
        if (Current is not null)
        {
            return Current;
        }

        var repository = new AppRepository();
        repository.Initialize();

        var portService = new PortService();
        var downloadService = new DownloadService();
        var nginxService = new NginxService(repository, portService);
        var serviceManager = new ServiceManager(repository, downloadService, nginxService, portService);
        var javaEnvironmentService = new JavaEnvironmentService(repository);
        var languageManager = new LanguageManager(repository, downloadService, javaEnvironmentService);
        var installJobManager = new InstallJobManager(serviceManager, languageManager);

        Current = new AppHost(
            repository,
            portService,
            downloadService,
            nginxService,
            serviceManager,
            javaEnvironmentService,
            languageManager,
            installJobManager);
        return Current;
    }
}
