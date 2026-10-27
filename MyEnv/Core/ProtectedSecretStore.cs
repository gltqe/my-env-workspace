using System.Runtime.InteropServices;
using System.Text;

namespace MyEnv.Core;

/// <summary>
/// 用 Windows DPAPI 加密小段敏感文本（目前用于 MySQL root 密码）。
/// 加密结果只能由当前 Windows 用户解密，文件放在应用自己的目录里，
/// 即使被复制走也无法在其他用户或其他电脑上还原。
/// </summary>
internal static class ProtectedSecretStore
{
    private const int CryptProtectUiForbidden = 0x1;

    /// <summary>加密文本并写入文件；失败时返回 false，不影响主流程。</summary>
    public static bool TryWrite(string filePath, string plaintext)
    {
        try
        {
            var plainBytes = Encoding.UTF8.GetBytes(plaintext);
            if (!TryProtect(plainBytes, out var protectedBytes))
            {
                return false;
            }

            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // 先写临时文件再替换，避免写到一半退出导致凭据文件损坏。
            var temporaryPath = filePath + ".tmp";
            File.WriteAllBytes(temporaryPath, protectedBytes);
            File.Move(temporaryPath, filePath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"保存加密凭据失败：{filePath}，{ex.Message}");
            return false;
        }
    }

    /// <summary>读取并解密文件；不存在或解密失败时返回 null。</summary>
    public static string? TryRead(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            return TryUnprotect(File.ReadAllBytes(filePath), out var plaintext)
                ? plaintext
                : null;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取加密凭据失败：{filePath}，{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 加密文本并返回 Base64 字符串，供需要把密文写进 JSON 的场景使用。
    /// 返回 null 表示加密失败；调用方应放弃保存，绝不能退回明文。
    /// </summary>
    public static string? ProtectToBase64(string plaintext)
    {
        try
        {
            if (!TryProtect(Encoding.UTF8.GetBytes(plaintext), out var protectedBytes))
            {
                return null;
            }

            return Convert.ToBase64String(protectedBytes);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"加密文本失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>解密 Base64 密文；空值或解密失败时返回 null。</summary>
    public static string? TryUnprotectFromBase64(string? protectedBase64)
    {
        if (string.IsNullOrWhiteSpace(protectedBase64))
        {
            return null;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(protectedBase64);
            return TryUnprotect(protectedBytes, out var plaintext) ? plaintext : null;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"解密文本失败：{ex.Message}");
            return null;
        }
    }

    public static bool TryDelete(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"删除加密凭据失败：{filePath}，{ex.Message}");
            return false;
        }
    }

    private static bool TryProtect(byte[] plaintext, out byte[] protectedBytes)
    {
        protectedBytes = [];
        var input = CreateBlob(plaintext);
        var output = new DataBlob();
        try
        {
            if (!CryptProtectData(
                    ref input,
                    null,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    ref output))
            {
                return false;
            }

            protectedBytes = CopyBlob(output);
            return true;
        }
        finally
        {
            FreeBlob(ref input);
            FreeBlob(ref output);
        }
    }

    private static bool TryUnprotect(byte[] protectedData, out string plaintext)
    {
        plaintext = string.Empty;
        var input = CreateBlob(protectedData);
        var output = new DataBlob();
        try
        {
            if (!CryptUnprotectData(
                    ref input,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    0,
                    ref output))
            {
                return false;
            }

            plaintext = Encoding.UTF8.GetString(CopyBlob(output));
            return true;
        }
        finally
        {
            FreeBlob(ref input);
            FreeBlob(ref output);
        }
    }

    private static DataBlob CreateBlob(byte[] data)
    {
        var buffer = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, buffer, data.Length);
        return new DataBlob { Size = data.Length, Data = buffer };
    }

    private static byte[] CopyBlob(DataBlob blob)
    {
        if (blob.Data == IntPtr.Zero || blob.Size <= 0)
        {
            return [];
        }

        var result = new byte[blob.Size];
        Marshal.Copy(blob.Data, result, 0, blob.Size);
        return result;
    }

    private static void FreeBlob(ref DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero)
        {
            // DPAPI 返回的缓冲区必须用 LocalFree 释放。
            LocalFree(blob.Data);
            blob.Data = IntPtr.Zero;
            blob.Size = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        int flags,
        ref DataBlob dataOut);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        int flags,
        ref DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
