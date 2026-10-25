using Microsoft.UI.Xaml.Controls;
using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv.Dialogs;

/// <summary>
/// 本地导入确认框：展示自动检测到的版本，并让用户决定是否复制文件。
/// 选择目录后直接弹出这个对话框，用户确认后才真正开始导入。
/// </summary>
public sealed partial class LocalImportDialog : ContentDialog
{
    private readonly ComponentDefinition _definition;

    public LocalImportDialog(
        ComponentDefinition definition,
        string sourceDirectory,
        LocalVersionDetectionResult detection,
        IReadOnlyList<SupportedVersion> supportedVersions)
    {
        InitializeComponent();

        _definition = definition;
        SourceDirectoryText.Text = sourceDirectory;

        // 下拉框既包含内置支持的版本，也包含检测到但尚未内置的版本，
        // 这样用户导入新版 Nginx / Java 时不会被强制改成列表里的旧版本。
        var versions = supportedVersions.Select(version => version.Version).ToList();
        if (detection.Success &&
            !versions.Contains(detection.Version!, StringComparer.OrdinalIgnoreCase))
        {
            versions.Insert(0, detection.Version!);
        }

        VersionComboBox.ItemsSource = versions;
        VersionComboBox.SelectedItem = detection.Success
            ? versions.FirstOrDefault(version =>
                string.Equals(version, detection.Version, StringComparison.OrdinalIgnoreCase))
            : versions.FirstOrDefault();

        if (detection.Success)
        {
            var isSupported = ComponentCatalog.FindVersion(definition, detection.Version!) is not null;
            DetectedHeadlineText.Text = $"检测到 {definition.DisplayName} {detection.Version}";
            DetectionDetailText.Text = isSupported
                ? "该版本在内置支持列表中，可以直接导入。"
                : "该版本不在内置支持列表中，仍可导入，但可能存在兼容性问题。";
        }
        else
        {
            DetectedHeadlineText.Text = $"未能自动识别 {definition.DisplayName} 版本";
            DetectionDetailText.Text = $"{detection.Detail} 请在下方手动选择要记录的版本。";
        }

        UpdateModeHint();
    }

    /// <summary>用户最终确认导入的版本号。</summary>
    public string? SelectedVersion => VersionComboBox.SelectedItem as string;

    /// <summary>用户选择的文件处理方式。</summary>
    public LocalImportMode ImportMode => ImportModeRadioButtons.SelectedIndex == 0
        ? LocalImportMode.CopyToInstallDirectory
        : LocalImportMode.UseSourceDirectory;

    private void ImportModeRadioButtons_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e) => UpdateModeHint();

    private void UpdateModeHint()
    {
        if (ImportModeHintText is null)
        {
            return;
        }

        ImportModeHintText.Text = ImportMode switch
        {
            LocalImportMode.CopyToInstallDirectory =>
                "安装文件会复制到 MyEnv 管理的安装目录，原始目录保持不变。",
            _ when _definition.Kind == ComponentKind.Service =>
                "不会复制文件；导入后会为该服务分配端口并写入原目录中的配置，卸载时只移除记录，不删除原目录。",
            _ => "不会复制文件；卸载时只移除安装记录，不删除原目录。"
        };
    }
}
