using Windows.Storage.Pickers;
using WinRT.Interop;

namespace MyEnv.Core;

/// <summary>
/// 文件夹选择器的统一封装。非打包 WinUI 3 应用必须把选择器绑定到窗口句柄，
/// 否则调用时会直接失败。
/// </summary>
public static class FolderPickerHelper
{
    public static async Task<string?> PickFolderAsync()
    {
        if (App.Shell is null)
        {
            return null;
        }

        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        picker.FileTypeFilter.Add("*");

        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.Shell));

        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }
}
