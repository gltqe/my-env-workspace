namespace MyEnv.Pages;

/// <summary>带组件参数的页面（服务页、语言页、安装页）实现的接口，便于主窗口同步左侧菜单选中项。</summary>
public interface IComponentPage
{
    string ComponentId { get; }
}

/// <summary>
/// 数据在后台发生变化（例如安装任务完成）后需要自动刷新的页面。
/// 主窗口监听仓库与安装任务事件，只刷新当前正在显示的页面，
/// 用户不需要手动切换页面才能看到新安装的版本。
/// </summary>
public interface IRefreshablePage
{
    /// <summary>重新读取页面数据并更新界面。实现必须能在 UI 线程上安全调用。</summary>
    Task RefreshFromExternalChangeAsync();
}
