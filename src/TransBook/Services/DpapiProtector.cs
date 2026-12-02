using System.Runtime.InteropServices;
using System.Text;

namespace TransBook.Services;

/// <summary>
/// 使用 Windows DPAPI（当前用户范围）加密本地敏感字段，避免 config.json 里出现明文密钥。
/// 加密结果带 <c>dpapi:</c> 前缀；没有前缀的值视为旧版本明文，原样返回以便平滑迁移。
/// </summary>
internal static class DpapiProtector
{
    private const string Prefix = "dpapi:";
    private const uint CryptprotectUiForbidden = 0x1;

    internal static string Protect(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var input = DataBlob.FromBytes(Encoding.UTF8.GetBytes(value));
        try
        {
            if (!CryptProtectData(
                    ref input,
                    null,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptprotectUiForbidden,
                    out var output))
            {
                // 加密不可用时退回明文，保证功能不被阻断。
                return value;
            }

            try
            {
                return Prefix + Convert.ToBase64String(output.ToArray());
            }
            finally
            {
                output.FreeLocal();
            }
        }
        finally
        {
            input.FreeHGlobal();
        }
    }

    internal static string Unprotect(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return value;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(value[Prefix.Length..]);
        }
        catch (FormatException)
        {
            return string.Empty;
        }

        var input = DataBlob.FromBytes(raw);
        try
        {
            if (!CryptUnprotectData(
                    ref input,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptprotectUiForbidden,
                    out var output))
            {
                return string.Empty;
            }

            try
            {
                return Encoding.UTF8.GetString(output.ToArray());
            }
            finally
            {
                output.FreeLocal();
            }
        }
        finally
        {
            input.FreeHGlobal();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;

        internal static DataBlob FromBytes(byte[] bytes)
        {
            var blob = new DataBlob { Size = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) };
            Marshal.Copy(bytes, 0, blob.Data, bytes.Length);
            return blob;
        }

        internal readonly byte[] ToArray()
        {
            var array = new byte[Size];
            if (Size > 0)
            {
                Marshal.Copy(Data, array, 0, Size);
            }

            return array;
        }

        internal void FreeLocal()
        {
            if (Data != IntPtr.Zero)
            {
                LocalFree(Data);
                Data = IntPtr.Zero;
                Size = 0;
            }
        }

        internal void FreeHGlobal()
        {
            if (Data != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(Data);
                Data = IntPtr.Zero;
                Size = 0;
            }
        }
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr entropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr entropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
}
