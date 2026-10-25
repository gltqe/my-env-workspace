namespace MyEnv.Pages;

/// <summary>带组件参数的页面（服务页、语言页、安装页）实现的接口，便于主窗口同步左侧菜单选中项。</summary>
public interface IComponentPage
{
    string ComponentId { get; }
}
