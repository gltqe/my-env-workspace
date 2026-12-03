using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// 项目内置的组件与版本清单。
/// 新增一个受支持的软件版本时，只需要在这里增加版本条目并发布新版本程序。
/// </summary>
public static class ComponentCatalog
{
    public const string NginxId = "nginx";
    public const string MysqlId = "mysql";
    public const string PostgreSqlId = "postgresql";
    public const string RedisId = "redis";
    public const string JavaId = "java";
    public const string JavaScriptId = "javascript";
    public const string PythonId = "python";
    public const string RustId = "rust";

    // 下载源 Id：安装记录、缓存和界面恢复都靠它区分来源。
    // 显示名约定：Name 只写来源自身名称；需要走代理时设置 Proxy，
    // DisplayName 会自动变成“名称 · 代理名”（例如 redis-windows · gh-proxy）。
    public const string NginxOfficialSourceId = "nginx-official";
    public const string MysqlOfficialSourceId = "mysql-official";
    public const string PostgreSqlEdbSourceId = "postgresql-edb";
    public const string RedisWindowsSourceId = "redis-windows";
    public const string JavaOfficialSourceId = "java-official";
    public const string JavaMicrosoftSourceId = "java-microsoft";
    public const string JavaAdoptiumSourceId = "java-adoptium";
    public const string NodeJsOfficialSourceId = "nodejs-official";

    public static readonly ComponentDefinition Nginx = new()
    {
        Id = NginxId,
        Kind = ComponentKind.Service,
        DisplayName = "Nginx",
        Description = "高性能 HTTP 服务器与反向代理",
        Glyph = "\uE774",
        IconSource = "Assets/nginx.ico",
        IsAvailable = true,
        SuggestedPortStart = 8080,
        ExecutableRelativePath = "nginx.exe",
        ConfigRelativePath = Path.Combine("conf", "nginx.conf"),
        DownloadPageUrl = "https://nginx.org/en/download.html",
        DownloadSources =
        [
            // Nginx 官方直接提供 Windows 版本，暂时没有可靠的第三方 Windows 二进制来源。
            new DownloadSource
            {
                Id = NginxOfficialSourceId,
                Name = "官方源",
                Provider = "nginx.org",
                Description = "Nginx 官网发布，稳定可靠，推荐优先使用。",
                IconGlyph = "\uE774",
                IconSource = "Assets/nginx.ico",
                Type = DownloadSourceType.Official,
                HomePageUrl = "https://nginx.org/en/download.html",
                IsDefault = true,
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "1.30.6",
                        DownloadUrl = "https://nginx.org/download/nginx-1.30.6.zip",
                        FileName = "nginx-1.30.6.zip",
                        IsRecommended = true
                    },
                    new SupportedVersion
                    {
                        Version = "1.28.3",
                        DownloadUrl = "https://nginx.org/download/nginx-1.28.3.zip",
                        FileName = "nginx-1.28.3.zip"
                    }
                ]
            }
        ]
    };

    public static readonly ComponentDefinition Mysql = new()
    {
        Id = MysqlId,
        Kind = ComponentKind.Service,
        DisplayName = "MySQL",
        Description = "关系型数据库（手动进程，不注册 Windows 服务）",
        Glyph = "\uE8F1",
        IconSource = "Assets/mysql.ico",
        IsAvailable = true,
        SuggestedPortStart = 3306,
        ExecutableRelativePath = Path.Combine("bin", "mysqld.exe"),
        ConfigRelativePath = "my.ini",
        // MySQL 官方 ZIP 包不带 my.ini，安装时由我们按版本生成。
        ConfigIsGenerated = true,
        DownloadPageUrl = "https://dev.mysql.com/downloads/mysql/",
        DownloadSources =
        [
            // MySQL 官方 CDN。GA 版本走 /Downloads，历史版本走 /archives。
            // dev.mysql.com 的下载按钮最终也是跳到 cdn.mysql.com，直接使用 CDN 可以避免网页跳转。
            new DownloadSource
            {
                Id = MysqlOfficialSourceId,
                Name = "MySQL 官方源",
                Provider = "cdn.mysql.com",
                Description = "MySQL 官方 CDN。8.4.13 与 9.7.4 为 LTS 版本，5.7.44 来自官方归档。",
                IconGlyph = "\uE8F1",
                IconSource = "Assets/mysql.ico",
                Type = DownloadSourceType.Official,
                HomePageUrl = "https://dev.mysql.com/downloads/mysql/",
                IsDefault = true,
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "8.4.13",
                        DownloadUrl = "https://cdn.mysql.com//Downloads/MySQL-8.4/mysql-8.4.13-winx64.zip",
                        FileName = "mysql-8.4.13-winx64.zip",
                        IsRecommended = true
                    },
                    new SupportedVersion
                    {
                        Version = "9.7.4",
                        DownloadUrl = "https://cdn.mysql.com//Downloads/MySQL-9.7/mysql-9.7.4-winx64.zip",
                        FileName = "mysql-9.7.4-winx64.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "5.7.44",
                        DownloadUrl = "https://cdn.mysql.com/archives/mysql-5.7/mysql-5.7.44-winx64.zip",
                        FileName = "mysql-5.7.44-winx64.zip"
                    }
                ]
            }
        ]
    };

    public static readonly ComponentDefinition PostgreSql = new()
    {
        Id = PostgreSqlId,
        Kind = ComponentKind.Service,
        DisplayName = "PostgreSQL",
        Description = "关系型数据库（手动进程，不注册 Windows 服务）",
        Glyph = "\uE8F1",
        IconSource = "Assets/postgresql.png",
        IsAvailable = true,
        SuggestedPortStart = AppConstants.PostgreSqlDefaultPort,
        ExecutableRelativePath = Path.Combine(
            AppConstants.PostgreSqlBinFolderName,
            AppConstants.PostgreSqlExecutableFileName),
        ConfigRelativePath = Path.Combine(
            AppConstants.PostgreSqlDataFolderName,
            AppConstants.PostgreSqlConfigFileName),
        // PostgreSQL 的 postgresql.conf 由 initdb 在 data 目录中生成；
        // 本地导入时只要求目录里有 bin/postgres.exe，data 是否存在由安装收尾单独判断。
        ConfigIsGenerated = true,
        DownloadPageUrl = "https://www.enterprisedb.com/download-postgresql-binaries",
        DownloadSources =
        [
            // PostgreSQL 官方不提供 Windows 安装包，Windows 用户通常使用
            // EnterpriseDB 打包的二进制 ZIP。压缩包顶层是 pgsql，由解压流程自动去掉。
            new DownloadSource
            {
                Id = PostgreSqlEdbSourceId,
                Name = "PostgreSQL",
                Provider = "enterprisedb.com",
                Description = "EnterpriseDB 提供的 Windows x64 二进制包，解压即用。18.7 为当前推荐版本。",
                IconGlyph = "\uE8F1",
                IconSource = "Assets/postgresql.png",
                Type = DownloadSourceType.Official,
                HomePageUrl = "https://www.enterprisedb.com/download-postgresql-binaries",
                IsDefault = true,
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "18.7",
                        DownloadUrl = "https://get.enterprisedb.com/postgresql/postgresql-18.7-2-windows-x64-binaries.zip",
                        FileName = "postgresql-18.7-2-windows-x64-binaries.zip",
                        IsRecommended = true
                    },
                    new SupportedVersion
                    {
                        Version = "17.12",
                        DownloadUrl = "https://get.enterprisedb.com/postgresql/postgresql-17.12-2-windows-x64-binaries.zip",
                        FileName = "postgresql-17.12-2-windows-x64-binaries.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "16.16",
                        DownloadUrl = "https://get.enterprisedb.com/postgresql/postgresql-16.16-2-windows-x64-binaries.zip",
                        FileName = "postgresql-16.16-2-windows-x64-binaries.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "15.20",
                        DownloadUrl = "https://get.enterprisedb.com/postgresql/postgresql-15.20-2-windows-x64-binaries.zip",
                        FileName = "postgresql-15.20-2-windows-x64-binaries.zip"
                    }
                ]
            }
        ]
    };

    public static readonly ComponentDefinition Redis = new()
    {
        Id = RedisId,
        Kind = ComponentKind.Service,
        DisplayName = "Redis",
        Description = "高性能内存键值缓存（社区维护的 Windows 构建）",
        Glyph = "\uE945",
        IconSource = "Assets/redis.ico",
        IsAvailable = true,
        SuggestedPortStart = 6379,
        ExecutableRelativePath = "redis-server.exe",
        ConfigRelativePath = "redis.conf",
        // redis-windows 的压缩包可能不带 redis.conf；本地导入的旧目录也可能没有，
        // 安装收尾会按需生成一份最小可用配置。
        ConfigIsGenerated = true,
        DownloadPageUrl = "https://github.com/redis-windows/redis-windows",
        DownloadSources =
        [
            // Redis 官方只维护 Linux 版本，Windows 用户依赖社区构建；
            // 这里统一从 redis-windows 仓库的 GitHub Release 下载 x64 包。
            // GitHub 直链在部分网络环境经常不通，因此统一走 gh-proxy 代理：
            // 来源名称显示为“redis-windows · gh-proxy”，图标仍保留 GitHub。
            new DownloadSource
            {
                Id = RedisWindowsSourceId,
                Name = "redis-windows",
                Proxy = DownloadProxies.GhProxy,
                Provider = "GitHub",
                Description = "Redis 官方不提供 Windows 版本，此处使用社区维护的 Windows x64 构建，并通过 gh-proxy 代理加速下载。",
                IconGlyph = "\uE774",
                IconSource = "Assets/github.svg",
                Type = DownloadSourceType.GitHub,
                HomePageUrl = "https://github.com/redis-windows/redis-windows",
                IsDefault = true,
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "8.10.3",
                        DownloadUrl = "https://github.com/redis-windows/redis-windows/releases/download/8.10.3/Redis-8.10.3-Windows-x64-msys2.zip",
                        FileName = "Redis-8.10.3-Windows-x64-msys2.zip",
                        IsRecommended = true
                    },
                    new SupportedVersion
                    {
                        Version = "7.4.11",
                        DownloadUrl = "https://github.com/redis-windows/redis-windows/releases/download/7.4.11/Redis-7.4.11-Windows-x64-msys2.zip",
                        FileName = "Redis-7.4.11-Windows-x64-msys2.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "6.2.24",
                        DownloadUrl = "https://github.com/redis-windows/redis-windows/releases/download/6.2.24/Redis-6.2.24-Windows-x64-msys2.zip",
                        FileName = "Redis-6.2.24-Windows-x64-msys2.zip"
                    }
                ]
            }
        ]
    };

    public static readonly ComponentDefinition Java = new()
    {
        Id = JavaId,
        Kind = ComponentKind.Language,
        DisplayName = "Java",
        Description = "OpenJDK 多版本环境管理",
        Glyph = "\uE943",
        IconSource = "Assets/openjdk.ico",
        IsAvailable = true,
        ExecutableRelativePath = Path.Combine("bin", "java.exe"),
        DownloadPageUrl = "https://jdk.java.net/archive/",
        DownloadSources =
        [
            // OpenJDK 参考实现：jdk.java.net 提供的 GA 归档，不带厂商额外补丁。
            // 早期版本（如 9.0.4）官方只提供 tar.gz，压缩包解压支持 ZIP 与 tar.gz 两种格式。
            new DownloadSource
            {
                Id = JavaOfficialSourceId,
                Name = "OpenJDK",
                Provider = "jdk.java.net",
                Description = "OpenJDK 官方参考实现，未附加厂商补丁。",
                IconGlyph = "\uE774",
                IconSource = "Assets/openjdk.ico",
                Type = DownloadSourceType.Official,
                HomePageUrl = "https://jdk.java.net/archive/",
                IsDefault = true,
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "25.0.2",
                        DownloadUrl = "https://download.java.net/java/GA/jdk25.0.2/b1e0dfa218384cb9959bdcb897162d4e/10/GPL/openjdk-25.0.2_windows-x64_bin.zip",
                        FileName = "openjdk-25.0.2_windows-x64_bin.zip",
                        IsRecommended = true
                    },
                    new SupportedVersion
                    {
                        Version = "23.0.2",
                        DownloadUrl = "https://download.java.net/java/GA/jdk23.0.2/6da2a6609d6e406f85c491fcb119101b/7/GPL/openjdk-23.0.2_windows-x64_bin.zip",
                        FileName = "openjdk-23.0.2_windows-x64_bin.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "22.0.2",
                        DownloadUrl = "https://download.java.net/java/GA/jdk22.0.2/c9ecb94cd31b495da20a27d4581645e8/9/GPL/openjdk-22.0.2_windows-x64_bin.zip",
                        FileName = "openjdk-22.0.2_windows-x64_bin.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "21.0.2",
                        DownloadUrl = "https://download.java.net/java/GA/jdk21.0.2/f2283984656d49d69e91c558476027ac/13/GPL/openjdk-21.0.2_windows-x64_bin.zip",
                        FileName = "openjdk-21.0.2_windows-x64_bin.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "17.0.2",
                        DownloadUrl = "https://download.java.net/java/GA/jdk17.0.2/dfd4a8d0985749f896bed50d7138ee7f/8/GPL/openjdk-17.0.2_windows-x64_bin.zip",
                        FileName = "openjdk-17.0.2_windows-x64_bin.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "11.0.2",
                        DownloadUrl = "https://download.java.net/java/GA/jdk11/9/GPL/openjdk-11.0.2_windows-x64_bin.zip",
                        FileName = "openjdk-11.0.2_windows-x64_bin.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "9.0.4",
                        DownloadUrl = "https://download.java.net/java/GA/jdk9/9.0.4/binaries/openjdk-9.0.4_windows-x64_bin.tar.gz",
                        FileName = "openjdk-9.0.4_windows-x64_bin.tar.gz"
                    }
                ]
            },
            // 微软构建：即点即用的 aka.ms 直链，目前提供 21.0.2。
            new DownloadSource
            {
                Id = JavaMicrosoftSourceId,
                Name = "Microsoft OpenJDK",
                Provider = "Microsoft",
                Description = "微软构建的 OpenJDK，与 Windows 集成较好。",
                IconGlyph = "\uE753",
                IconSource = "Assets/microsoft.ico",
                Type = DownloadSourceType.Vendor,
                HomePageUrl = "https://learn.microsoft.com/java/openjdk/download",
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "21.0.2",
                        DownloadUrl = "https://aka.ms/download-jdk/microsoft-jdk-21.0.2-windows-x64.zip",
                        FileName = "microsoft-jdk-21.0.2-windows-x64.zip"
                    }
                ]
            },
            // Adoptium Temurin：GitHub Release 资源，适合官方直链不可达时切换。
            new DownloadSource
            {
                Id = JavaAdoptiumSourceId,
                Name = "Adoptium Temurin",
                Provider = "GitHub",
                Description = "Eclipse Adoptium 的 Temurin 构建，社区维护。",
                IconGlyph = "\uE943",
                IconSource = "Assets/github.svg",
                Type = DownloadSourceType.GitHub,
                HomePageUrl = "https://adoptium.net/temurin/releases/",
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "25.0.2",
                        DownloadUrl = "https://github.com/adoptium/temurin25-binaries/releases/download/jdk-25.0.2%2B10/OpenJDK25U-jdk_x64_windows_hotspot_25.0.2_10.zip",
                        FileName = "OpenJDK25U-jdk_x64_windows_hotspot_25.0.2_10.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "23.0.2",
                        DownloadUrl = "https://github.com/adoptium/temurin23-binaries/releases/download/jdk-23.0.2%2B7/OpenJDK23U-jdk_x64_windows_hotspot_23.0.2_7.zip",
                        FileName = "OpenJDK23U-jdk_x64_windows_hotspot_23.0.2_7.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "22.0.2",
                        DownloadUrl = "https://github.com/adoptium/temurin22-binaries/releases/download/jdk-22.0.2%2B9/OpenJDK22U-jdk_x64_windows_hotspot_22.0.2_9.zip",
                        FileName = "OpenJDK22U-jdk_x64_windows_hotspot_22.0.2_9.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "21.0.2",
                        DownloadUrl = "https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.2%2B13/OpenJDK21U-jdk_x64_windows_hotspot_21.0.2_13.zip",
                        FileName = "OpenJDK21U-jdk_x64_windows_hotspot_21.0.2_13.zip"
                    },
                    new SupportedVersion
                    {
                        Version = "17.0.2",
                        DownloadUrl = "https://github.com/adoptium/temurin17-binaries/releases/download/jdk-17.0.2%2B8/OpenJDK17U-jdk_x64_windows_hotspot_17.0.2_8.zip",
                        FileName = "OpenJDK17U-jdk_x64_windows_hotspot_17.0.2_8.zip"
                    }
                ]
            }
        ]
    };

    public static readonly ComponentDefinition JavaScript = new()
    {
        Id = JavaScriptId,
        Kind = ComponentKind.Language,
        DisplayName = "Node.js",
        Description = "Node.js 多版本环境管理（自带 npm）",
        Glyph = "\uE943",
        IconSource = "Assets/nodejs.svg",
        IsAvailable = true,
        // Node.js 的压缩包解压后根目录直接是 node.exe、npm.cmd 和 node_modules。
        ExecutableRelativePath = "node.exe",
        DownloadPageUrl = "https://nodejs.org/en/download",
        DownloadSources =
        [
            // Node.js 官方为 Windows 提供 x64 ZIP 包，npm 随安装包一起提供。
            // 版本清单按发布时间倒序排列，安装页每页显示 5 个。
            new DownloadSource
            {
                Id = NodeJsOfficialSourceId,
                Name = "Node.js 官方源",
                Provider = "nodejs.org",
                Description = "Node.js 官网发布的 Windows x64 压缩包，npm 随版本一起安装。26.13.1 为当前推荐版本。",
                IconGlyph = "\uE943",
                IconSource = "Assets/nodejs.svg",
                Type = DownloadSourceType.Official,
                HomePageUrl = "https://nodejs.org/en/download",
                IsDefault = true,
                Versions =
                [
                    new SupportedVersion
                    {
                        Version = "26.13.1",
                        DownloadUrl = "https://nodejs.org/dist/v26.13.1/node-v26.13.1-win-x64.zip",
                        FileName = "node-v26.13.1-win-x64.zip",
                        NpmVersion = "11.20.0",
                        IsRecommended = true
                    },
                    new SupportedVersion
                    {
                        Version = "26.13.0",
                        DownloadUrl = "https://nodejs.org/dist/v26.13.0/node-v26.13.0-win-x64.zip",
                        FileName = "node-v26.13.0-win-x64.zip",
                        NpmVersion = "11.20.0"
                    },
                    new SupportedVersion
                    {
                        Version = "26.12.1",
                        DownloadUrl = "https://nodejs.org/dist/v26.12.1/node-v26.12.1-win-x64.zip",
                        FileName = "node-v26.12.1-win-x64.zip",
                        NpmVersion = "11.20.0"
                    },
                    new SupportedVersion
                    {
                        Version = "26.12.0",
                        DownloadUrl = "https://nodejs.org/dist/v26.12.0/node-v26.12.0-win-x64.zip",
                        FileName = "node-v26.12.0-win-x64.zip",
                        NpmVersion = "11.20.0"
                    },
                    new SupportedVersion
                    {
                        Version = "26.11.1",
                        DownloadUrl = "https://nodejs.org/dist/v26.11.1/node-v26.11.1-win-x64.zip",
                        FileName = "node-v26.11.1-win-x64.zip",
                        NpmVersion = "11.20.0"
                    },
                    new SupportedVersion
                    {
                        Version = "24.22.3",
                        DownloadUrl = "https://nodejs.org/dist/v24.22.3/node-v24.22.3-win-x64.zip",
                        FileName = "node-v24.22.3-win-x64.zip",
                        NpmVersion = "11.19.1"
                    },
                    new SupportedVersion
                    {
                        Version = "24.22.2",
                        DownloadUrl = "https://nodejs.org/dist/v24.22.2/node-v24.22.2-win-x64.zip",
                        FileName = "node-v24.22.2-win-x64.zip",
                        NpmVersion = "11.19.1"
                    },
                    new SupportedVersion
                    {
                        Version = "24.22.1",
                        DownloadUrl = "https://nodejs.org/dist/v24.22.1/node-v24.22.1-win-x64.zip",
                        FileName = "node-v24.22.1-win-x64.zip",
                        NpmVersion = "11.19.1"
                    },
                    new SupportedVersion
                    {
                        Version = "24.22.0",
                        DownloadUrl = "https://nodejs.org/dist/v24.22.0/node-v24.22.0-win-x64.zip",
                        FileName = "node-v24.22.0-win-x64.zip",
                        NpmVersion = "11.19.1"
                    },
                    new SupportedVersion
                    {
                        Version = "24.21.0",
                        DownloadUrl = "https://nodejs.org/dist/v24.21.0/node-v24.21.0-win-x64.zip",
                        FileName = "node-v24.21.0-win-x64.zip",
                        NpmVersion = "11.19.0"
                    },
                    new SupportedVersion
                    {
                        Version = "22.23.5",
                        DownloadUrl = "https://nodejs.org/dist/v22.23.5/node-v22.23.5-win-x64.zip",
                        FileName = "node-v22.23.5-win-x64.zip",
                        NpmVersion = "10.9.9"
                    },
                    new SupportedVersion
                    {
                        Version = "22.23.4",
                        DownloadUrl = "https://nodejs.org/dist/v22.23.4/node-v22.23.4-win-x64.zip",
                        FileName = "node-v22.23.4-win-x64.zip",
                        NpmVersion = "10.9.9"
                    },
                    new SupportedVersion
                    {
                        Version = "22.23.3",
                        DownloadUrl = "https://nodejs.org/dist/v22.23.3/node-v22.23.3-win-x64.zip",
                        FileName = "node-v22.23.3-win-x64.zip",
                        NpmVersion = "10.9.9"
                    },
                    new SupportedVersion
                    {
                        Version = "22.23.2",
                        DownloadUrl = "https://nodejs.org/dist/v22.23.2/node-v22.23.2-win-x64.zip",
                        FileName = "node-v22.23.2-win-x64.zip",
                        NpmVersion = "10.9.8"
                    },
                    new SupportedVersion
                    {
                        Version = "22.23.1",
                        DownloadUrl = "https://nodejs.org/dist/v22.23.1/node-v22.23.1-win-x64.zip",
                        FileName = "node-v22.23.1-win-x64.zip",
                        NpmVersion = "10.9.8"
                    },
                    new SupportedVersion
                    {
                        Version = "20.20.2",
                        DownloadUrl = "https://nodejs.org/dist/v20.20.2/node-v20.20.2-win-x64.zip",
                        FileName = "node-v20.20.2-win-x64.zip",
                        NpmVersion = "10.8.2"
                    },
                    new SupportedVersion
                    {
                        Version = "20.20.1",
                        DownloadUrl = "https://nodejs.org/dist/v20.20.1/node-v20.20.1-win-x64.zip",
                        FileName = "node-v20.20.1-win-x64.zip",
                        NpmVersion = "10.8.2"
                    },
                    new SupportedVersion
                    {
                        Version = "20.20.0",
                        DownloadUrl = "https://nodejs.org/dist/v20.20.0/node-v20.20.0-win-x64.zip",
                        FileName = "node-v20.20.0-win-x64.zip",
                        NpmVersion = "10.8.2"
                    },
                    new SupportedVersion
                    {
                        Version = "20.19.6",
                        DownloadUrl = "https://nodejs.org/dist/v20.19.6/node-v20.19.6-win-x64.zip",
                        FileName = "node-v20.19.6-win-x64.zip",
                        NpmVersion = "10.8.2"
                    },
                    new SupportedVersion
                    {
                        Version = "20.19.5",
                        DownloadUrl = "https://nodejs.org/dist/v20.19.5/node-v20.19.5-win-x64.zip",
                        FileName = "node-v20.19.5-win-x64.zip",
                        NpmVersion = "10.8.2"
                    }
                ]
            }
        ]
    };

    public static readonly ComponentDefinition Python = new()
    {
        Id = PythonId,
        Kind = ComponentKind.Language,
        DisplayName = "Python",
        Description = "Python 解释器环境（即将支持）",
        Glyph = "\uE943",
        IconSource = "Assets/python.ico",
        IsAvailable = false,
        DownloadPageUrl = "https://www.python.org/"
    };

    public static readonly ComponentDefinition Rust = new()
    {
        Id = RustId,
        Kind = ComponentKind.Language,
        DisplayName = "Rust",
        Description = "Rust 工具链环境（即将支持）",
        Glyph = "\uE943",
        // Rust 官网的 /favicon.ico 已返回 404，官方页面实际引用的是
        // /static/images/apple-touch-icon.png，因此这里使用 PNG 图标。
        IconSource = "Assets/rust.png",
        IsAvailable = false,
        DownloadPageUrl = "https://www.rust-lang.org/"
    };

    public static IReadOnlyList<ComponentDefinition> All { get; } =
        [Nginx, Mysql, PostgreSql, Redis, Java, JavaScript, Python, Rust];

    public static IReadOnlyList<ComponentDefinition> Services { get; } =
        All.Where(item => item.Kind == ComponentKind.Service).ToList();

    public static IReadOnlyList<ComponentDefinition> Languages { get; } =
        All.Where(item => item.Kind == ComponentKind.Language).ToList();

    public static ComponentDefinition? Find(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    public static SupportedVersion? FindVersion(ComponentDefinition definition, string version) =>
        definition.Versions.FirstOrDefault(item =>
            string.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase));
}
