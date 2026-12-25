<p align="center">
  <img src="MyEnv/Assets/app.png" width="88" alt="MyEnv" />
</p>

<h1 align="center">MyEnv Development Environment Manager</h1>

<p align="center">A local development environment manager: one-click installation and configuration of local services, with free switching between multiple versions.</p>

[中文](README.md) · [English](README_EN.md)

---

## Introduction

MyEnv is a Windows desktop tool for managing local development environments, built with **WinUI 3 and the Windows App SDK**. It brings services such as Nginx, MySQL, and PostgreSQL together with language runtimes such as Java and Node.js into one window: one-click install and uninstall, multiple versions side by side, plus start and stop, environment switching, logs, and configuration editing without leaving the app.

The project is also an experiment in AI-led development: most of the code, from the UI to the core logic, was written by AI, while the author defined requirements, made technical trade-offs, and handled testing and acceptance.

The published build is a self-contained single-file `MyEnv-<version>.exe` (for example `MyEnv-0.0.2.exe`). Target machines do not need the .NET runtime or the Windows App SDK runtime installed.

## Highlights

- **Install and download**: versions and download URLs come from an online JSON catalog that supports GitHub, Gitee, a custom online URL, or a local JSON file; it refreshes in the background after startup and keeps the last successful cache. Background installation supports pause / resume / cancel, resumable downloads, and parallel segmented downloads for large files; canceling cleans up the task's cached files. Languages with many versions offer version search, installed filtering, and pagination (5 per page, in catalog order).
- **Cache retention**: keep installer caches deleted immediately, for 3 / 7 / 30 / 150 days, or forever; expired files are cleaned up in the background once at every startup, without a scheduled task.
- **Service management**: start and stop, port conflict detection, uninstall, and multiple instances, with ports and configuration validated before starting and the install directory, setup drafts, and download cache removed on uninstall. The MySQL / PostgreSQL / Redis common configuration form opens in its own window, applies everyday settings, and restarts the running service to validate them.
- **Overview and quick launch**: the Overview page summarizes running services and installed service / language counts, and shows CPU and memory usage of running services plus the disk space used by `MyEnvHome`. Installed services can be pinned to “Quick launch” for one-click start / stop, resource usage at a glance, or jumping to the management page.
- **Configuration and logs**: the configuration editor supports syntax highlighting, formatting, `Ctrl+F` search, validation, and saving, and resolves `include` files for Nginx (validated with `nginx -t`); the log viewer offers selectable line counts and automatic refresh.
- **MySQL**: runs as an ordinary user process without registering a Windows service; port, connection scope, and root password are set per version with DPAPI-encrypted passwords, and the common configuration form covers port, password, connections, character set, and similar parameters.
- **PostgreSQL**: uses the official EnterpriseDB Windows x64 ZIPs and runs as an ordinary user process; supports initdb initialization, a custom superuser name, connection scope, DPAPI-encrypted password management, the common configuration form (including rename), and log viewing.
- **Redis**: uses the community redis-windows build and supports start / stop, port editing, password management, configuration editing, and logs, plus a redis-cli console connected to the current instance; the common configuration form includes a port availability check and per-rule RDB snapshot rules.
- **File services (FTP / WebDAV)**: a new “File services” group in the left menu provides in-process FTP and WebDAV servers (based on the daen-env approach with FubarDev.FtpServer and NWebDav) that need no download or installation. Supports start / stop, port / bind address / IPv6, server root directory, protocol-specific options (FTP max connections, idle timeout, passive port range; WebDAV path prefix, anonymous read-only), multiple accounts with per-user root directories and read-write / read-only permissions, raw JSON configuration editing, and copying connection info. User management selects and loads an account immediately on open and supports add / save / delete; logs open in a movable standalone window with live refresh by default, selectable line counts, clearing, and opening the log directory. Saving while running restarts the server to validate the new configuration and automatically rolls back on failure.
- **Language environments**: Java provides three independent source menus — OpenJDK, OracleJDK, and ZuluJDK — and, like Node.js, supports multiple versions side by side and one-click switching; switching writes only the current user's `JAVA_HOME` / `PATH` and never system-level settings. Node.js bundles npm and supports one-click npm registry switching.
- **GitHub proxy**: under Settings → Download settings, “Use GitHub proxy” is enabled by default (using the `gh-proxy.org` main line by default, with `v4` / `v6` / `cdn` lines selectable in the drop-down) and applies only to GitHub URLs. Installer downloads and GitHub-hosted catalogs share the same proxy; Gitee, local files, and other addresses connect directly.
- **On-demand administrator privileges**: write operations first probe actual read/write access without side effects. If access is denied and the app is not elevated, it asks “This operation requires administrator privileges. Restart the application as administrator?”; accepting restarts the app elevated on the same page without automatically replaying the action, while canceling UAC stays in the current instance. A non-writable data root at startup uses the same prompt flow.
- **Appearance and integration**: light / dark / follow-system modes, Mica and Acrylic materials, system tray, global hotkey, and single-instance behavior, with feature explanations shown on hover via small question-mark icons.

## Quick start

### Use the published build

1. Get `MyEnv-<version>.exe` from the Releases page or build it yourself.
2. Run it; no .NET runtime or Windows App SDK runtime installation is required.
3. On first launch it creates the data root `MyEnvHome` next to the executable.
4. Open the service or language page, install a version, then start the service or switch the environment.

### Build from source

Requirements:

- Windows 10 1809 (10.0.17763) or later, x64 only.
- .NET 10 SDK (10.0.4xx); Visual Studio is not required.
- The Windows App SDK is restored through NuGet.

Double-click `build.bat` in the repository root. It publishes a Release, x64, self-contained, single-file build to:

```
build\MyEnv-0.0.2.exe
```

The version in the file name is read automatically from `<Version>` in `MyEnv\MyEnv.csproj` (currently `0.0.2`), so the script needs no edits.

For development, run from the repository root:

```bat
dotnet build MyEnv\MyEnv.csproj -c Debug
dotnet run --project MyEnv\MyEnv.csproj
```

`clean.bat` removes `MyEnv\bin`, `MyEnv\obj`, and the build output.

## Supported services and languages

| Category | Component | Versions | Status and capabilities |
| --- | --- | --- | --- |
| Database | MySQL | 8.4.13 / 9.7.4 / 5.7.44 | Available: multiple instances, initialization settings, root password management, common configuration form |
| Database | PostgreSQL | 18.7 / 17.12 / 16.16 / 15.20 | Available: multiple instances, initdb initialization, custom superuser name, superuser password management, connection scope, common configuration form (including rename), configuration editor, logs |
| Database | Redis | 6.2.24 / 7.4.11 / 8.10.3 | Available: start and stop, port editing, password management, common configuration form, redis-cli, configuration editor, logs |
| Web service | Nginx | 1.30.6 / 1.28.3 | Available: start and stop, port editing, configuration editor, logs |
| File service | FTP | Built-in (in-process) | Available: start / stop, port and bind address, root directory, max connections / idle timeout / passive port range, multiple accounts with per-user roots, read-only permission, configuration editing, logs |
| File service | WebDAV | Built-in (in-process) | Available: start / stop, port and bind address, path prefix, root directory, anonymous read-only, multiple accounts with per-user roots, read-only permission, configuration editing, logs |
| Language | Java (OpenJDK / OracleJDK / ZuluJDK) | OpenJDK: 25.0.2 / 23.0.2 / 22.0.2 / 21.0.2 / 17.0.2 / 11.0.2 / 9.0.4; OracleJDK: 25.0.5 / 21.0.12.1 / 17.0.12; ZuluJDK: 25.0.5.1 / 21.0.13.1 / 17.0.21.1 / 11.0.33.1 / 8.0.514 (all from the online catalog) | Available: three independent submenus, multiple versions, active environment switching, version search and pagination |
| Language | Node.js (includes npm) | 8 versions (26.13.1 – 12.22.12) | Available: multiple versions, PATH switching, npm version display, npm registry switching, version search and pagination |
| Language | Python / Rust | — | Menu placeholder, not available yet |

Versions and download URLs are maintained in `catalog/download-catalog.json` in this repository (format: [docs/catalog-format.md](docs/catalog-format.md)):

- After startup the app refreshes the online catalog in the background. The default source is GitHub; under Settings → Download settings you can switch to Gitee, enter a custom online JSON URL, pick a local JSON file, or refresh manually.
- If fetching fails, the last successful local cache is kept with a notice; with no cache at all, the install page offers retry or changing the catalog source.
- With the GitHub proxy enabled, GitHub-hosted catalogs and installer URLs are prefixed with the selected `gh-proxy.org` line (`gh-proxy.org` by default, or `v4.gh-proxy.org` / `v6.gh-proxy.org` / `cdn.gh-proxy.org`); Gitee, local files, and other non-GitHub addresses are not proxied.
- Nginx, MySQL, PostgreSQL, Redis, OpenJDK / OracleJDK / ZuluJDK, and Node.js entries all live in the same catalog; adding or removing versions requires only a catalog update, not a new program release.

## Data and configuration directories

By default all data is stored in `MyEnvHome` next to the executable:

```
MyEnv-0.0.2.exe
data-root.json                  # created only after moving the data root
MyEnvHome/
├─ config/                      # settings and installation records
│  ├─ settings.json             # UI, data root, hotkey, menu settings
│  ├─ installed-services.json   # installed service instances
│  ├─ installed-languages.json  # installed language versions
│  ├─ runtime-state.json        # active Java / Node.js environment and PATH bookkeeping
│  ├─ download-catalog-cache.json  # last successful online catalog cache
│  ├─ mysql-setup-drafts.json   # optional MySQL setup drafts
│  ├─ postgresql-setup-drafts.json  # optional PostgreSQL setup drafts
│  ├─ ftp.json                  # FTP config and accounts (created on first use)
│  └─ webdav.json               # WebDAV config and accounts (created on first use)
├─ cache/                       # download cache and .part resume files
├─ logs/                        # application log (app.log), ftp.log, webdav.log
├─ services/                    # services/<component>/<version>
├─ languages/                   # languages/<component>/<version>
└─ file-servers/                # default FTP / WebDAV roots (ftp/root, webdav/root)
```

| Path | Purpose |
| --- | --- |
| `config/` | Application settings, installed service and language records, the online catalog cache, and FTP / WebDAV configs and accounts (`ftp.json` / `webdav.json`); MySQL / PostgreSQL setup drafts are also kept here. |
| `cache/` | Downloaded installers, in-progress files, and resume state, so the same version can continue downloading later; expired entries are cleaned at startup according to Settings → Cache. |
| `logs/` | Application log `app.log` and in-process file server logs `ftp.log` / `webdav.log`. |
| `services/` | Nginx, MySQL, PostgreSQL, and Redis install directories, grouped by component and version. MySQL `data`, `my.ini`, and error logs; PostgreSQL `data` (including `postgresql.conf` and `pg_hba.conf`) and `data/log`; Redis `redis.conf`, `data`, and `logs` all stay inside the matching version's install directory. |
| `languages/` | Java, Node.js, and other language runtime install directories, grouped by component and version. |
| `file-servers/` | Default FTP / WebDAV file roots (`ftp/root`, `webdav/root`); can be changed to any absolute path in “Common configuration”. |
| `data-root.json` | Sits next to the executable and is created only after the data root is moved elsewhere in Settings. |

Notes:

- Copying `MyEnvHome` is enough to back up or move the complete state. You can also migrate it from Settings → Data root and optionally move the program file (`MyEnv-<version>.exe`) together with it.
- Installer cache retention is configured under Settings → Cache. MyEnv checks once in the background at each startup and does not stay running for cleanup. Removing cached installers never affects installed services or configuration; they can simply be downloaded again.
- Running services must be stopped before the data root is migrated; if migration fails, the original directory is kept and remains in use.
- Java / Node.js environment switching writes only the current user's `JAVA_HOME` and `PATH`; no system-level setting is modified. Windows always reads the system `PATH` before the user `PATH`, so other `node.exe` / `java.exe` entries you configured yourself (for example nvm link directories or other JDKs) may still win; the switch result tells you when this happens, and "Environment variable switching" below explains how to remove those entries.
- The npm registry is stored in the current user's `.npmrc` and project-level configuration is left untouched.
- MySQL root passwords are encrypted with Windows DPAPI and never stored in plain text.
- PostgreSQL superuser passwords are also encrypted with Windows DPAPI in a credential file inside the `data` directory and never stored in plain text; `pg_hba.conf` only records the authentication method, not the password itself.
- The "save account record only" option in the MySQL / PostgreSQL common configuration form updates only MyEnv's local password record (and the PostgreSQL superuser name); it does not connect to the database or change the actual account. Make sure the entered values match the database, otherwise later management operations will fail to sign in.
- Redis passwords are stored in plain text in `redis.conf` (`requirepass`), following Redis's own mechanism; restrict access to the install directory and configuration file.
- Before installing, uninstalling, starting or stopping a service, changing ports / configuration / passwords, switching language environments, or migrating the data root or executable location, the app probes actual access first. If access is denied you can restart as administrator from the prompt; the restart returns to the same page without replaying the action. Elevated restarts keep running services alive, and unfinished jobs and download resume data stay in the existing cache location.

## Environment variable switching

When MyEnv switches a Java or Node.js version, it only changes the **current user's** environment variables:

- **Java**: sets the current user's `JAVA_HOME`, moves that version's `bin` directory to the front of the user `PATH`, and removes old paths written by MyEnv earlier.
- **Node.js**: moves that version's install directory to the front of the user `PATH` (both `node.exe` and `npm.cmd` live in the version root), so npm switches together with Node.js.

Windows reads the **system `PATH` before the user `PATH`**. If you previously added `node.exe` / `java.exe` paths yourself under "System variables" (for example an nvm directory or another JDK's `bin`), the old version will still run in your terminal even after MyEnv switches successfully. MyEnv never modifies system-level variables, so you need to remove those entries yourself:

1. Press `Win + R`, type `sysdm.cpl`, and press Enter.
2. Open "Advanced" → "Environment Variables".
3. Under "System variables" (and "User variables" if you added entries there too), select `Path` and click "Edit".
4. Delete the Node.js / Java entries you added yourself (for example `D:\develop\nvm\nodejs` or a JDK's `bin` directory), keep the entry written by MyEnv, and click "OK".
5. Reopen any open terminals, command prompts, PowerShell windows, and IDEs so they pick up the new environment variables.

## Known limitations

- Nginx, MySQL, PostgreSQL, Redis, FTP, WebDAV, Java, and Node.js are fully supported; Python and Rust remain menu placeholders.
- FTP / WebDAV are in-process services (they run and stop with MyEnv and are not registered as Windows services) with no separate versions. They listen on `127.0.0.1` by default with the default account `admin / admin`; change it in “User management”. FTP and HTTP Basic authentication require plaintext password checks, so account passwords are stored in plaintext in `config/ftp.json` and `config/webdav.json`; do not share these files.
- When WebDAV binds to a non-local address (such as `0.0.0.0`), `HttpListener` may be subject to Windows URL ACL restrictions and require administrator privileges; keep `127.0.0.1` for local-only use.
- Redis uses the community-maintained `redis-windows` build rather than an official Redis Windows release.
- MySQL requires an ASCII-only install path in every supported version (5.7 / 8.4 / 9.7) and cannot be initialized or started from a Chinese path; the installer offers to change the directory or migrate `MyEnvHome`.
- PostgreSQL's initdb and password file handling are unreliable under non-ASCII paths, so every supported version requires an ASCII-only install path.
- The official MySQL ZIPs do not bundle the Visual C++ runtime: 5.7 needs VC++ 2013, while 8.x / 9.x need VC++ 2015-2022.
- MySQL and PostgreSQL run as ordinary processes, are not registered as Windows services, and do not start at boot.
- OracleJDK currently offers the officially public direct downloads for 17 / 21 / 25; Oracle JDK 8 / 11 ZIP downloads require an Oracle login and are not included in the built-in catalog, while ZuluJDK provides 8 / 11 / 17 / 21 / 25 Windows x64 ZIPs.
- Upgrading from older versions automatically removes unsupported local-import records and legacy Java installation records; only application records are removed, never old directories or user files on disk.
- Builds are not code-signed, so SmartScreen may warn when distributing the executable.

## Repository layout

```
MyEnv/                application source (WinUI 3, C#, XAML)
catalog/              online version catalog (download-catalog.json)
docs/                 documentation and screenshots (catalog-format.md describes the catalog format)
build.bat             publish the single-file executable
clean.bat             clean build output
README.md             Chinese documentation
README_EN.md          English documentation
```

## Screenshots

|  |  |
| --- | --- |
| <img src="docs/screenshots/overview.png" width="440" alt="Overview" /> | <img src="docs/screenshots/mysql-install.png" width="440" alt="Service installation" /> |
| **Overview**: running services and installed versions at a glance | **Service installation**: MySQL versions and online catalog status |
| <img src="docs/screenshots/java-install.png" width="440" alt="Language environments" /> | <img src="docs/screenshots/settings.png" width="440" alt="Settings" /> |
| **Languages**: three Java source menus, multiple versions, environment switching, and system environment info | **Settings**: appearance, hotkey, data root, and download settings |
