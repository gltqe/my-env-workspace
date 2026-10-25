using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyEnv.Core;

/// <summary>JSON 读写工具，负责统一的序列化配置、原子写入和损坏文件备份。</summary>
public static class JsonFile
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static T? Load<T>(string filePath) where T : class
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(filePath);
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (Exception ex)
        {
            AppLog.Error($"读取配置失败：{filePath}", ex);
            BackupBrokenFile(filePath);
            return null;
        }
    }

    public static void Save<T>(string filePath, T value)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("无法确定配置文件目录。");
        }

        Directory.CreateDirectory(directory);

        // 先写临时文件，再替换正式文件，避免中途崩溃导致 JSON 被截断。
        var temporaryPath = filePath + ".tmp";
        var json = JsonSerializer.Serialize(value, Options);
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, filePath, overwrite: true);
    }

    private static void BackupBrokenFile(string filePath)
    {
        try
        {
            var backupPath = $"{filePath}.corrupt-{DateTime.Now:yyyyMMddHHmmss}";
            File.Copy(filePath, backupPath, overwrite: true);
            AppLog.Warn($"损坏的配置文件已备份到：{backupPath}");
        }
        catch (Exception ex)
        {
            AppLog.Error($"备份损坏配置失败：{filePath}", ex);
        }
    }
}
