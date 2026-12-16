using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>内部命令行启动参数：用于提权重启时等待旧进程退出并恢复原页面。</summary>
public sealed record StartupOptions(
    int? WaitForProcessId,
    NavigationRoute Route,
    bool HasRoute,
    bool ElevatedRestart)
{
    public const string WaitForPidArgument = "--wait-for-pid";
    public const string RouteArgument = "--route";
    public const string ElevatedRestartArgument = "--elevated-restart";

    public static StartupOptions Parse(string[] args)
    {
        int? waitForPid = null;
        string? routeValue = null;
        var elevatedRestart = false;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (string.Equals(argument, WaitForPidArgument, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 < args.Length &&
                    int.TryParse(args[index + 1], out var pid) &&
                    pid > 0)
                {
                    waitForPid = pid;
                    index++;
                }

                continue;
            }

            if (string.Equals(argument, RouteArgument, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 < args.Length)
                {
                    routeValue = args[index + 1];
                    index++;
                }

                continue;
            }

            if (string.Equals(argument, ElevatedRestartArgument, StringComparison.OrdinalIgnoreCase))
            {
                elevatedRestart = true;
            }
        }

        var route = NavigationRoute.ParseOrDefault(routeValue);
        var hasRoute = routeValue is not null &&
                       !string.IsNullOrWhiteSpace(routeValue) &&
                       route.Kind != NavigationRouteKind.Overview;
        return new StartupOptions(waitForPid, hasRoute ? route : NavigationRoute.Overview, hasRoute, elevatedRestart);
    }

    /// <summary>生成提权重启参数，等待当前进程退出后再接管单实例。</summary>
    public string BuildArguments(int currentProcessId, NavigationRoute? route)
    {
        var arguments = new List<string>
        {
            WaitForPidArgument,
            currentProcessId.ToString(),
            ElevatedRestartArgument
        };

        if (route is not null && route.Kind != NavigationRouteKind.Overview)
        {
            var value = route.ToString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                arguments.Add(RouteArgument);
                arguments.Add(value);
            }
        }

        return string.Join(' ', arguments.Select(argument => $"\"{argument}\""));
    }
}
