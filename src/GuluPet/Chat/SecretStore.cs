using System;
using System.Runtime.InteropServices;
using System.Text;

namespace GuluPet.Chat
{
    /// <summary>
    /// API Key 的本地加密存储（Windows DPAPI，绑定当前用户）。
    /// 失败时退化为明文但带前缀标记，保证功能可用又不至于静默丢配置。
    /// </summary>
    public static class SecretStore
    {
        private const string PlainPrefix = "plain:";

        [StructLayout(LayoutKind.Sequential)]
        private struct DATA_BLOB
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string szDataDescr,
            ref DATA_BLOB pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr,
            ref DATA_BLOB pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            try
            {
                var input = Encoding.UTF8.GetBytes(plain);
                var inBlob = new DATA_BLOB { cbData = input.Length, pbData = Marshal.AllocHGlobal(input.Length) };
                Marshal.Copy(input, 0, inBlob.pbData, input.Length);
                var outBlob = new DATA_BLOB();
                var empty = new DATA_BLOB();
                bool ok = CryptProtectData(ref inBlob, "GuluPet.ChatApiKey", ref empty, IntPtr.Zero, IntPtr.Zero, 0, ref outBlob);
                Marshal.FreeHGlobal(inBlob.pbData);
                if (!ok) return PlainPrefix + plain;
                var outBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, outBytes, 0, outBlob.cbData);
                LocalFree(outBlob.pbData);
                return Convert.ToBase64String(outBytes);
            }
            catch
            {
                return PlainPrefix + plain;
            }
        }

        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            if (stored.StartsWith(PlainPrefix, StringComparison.Ordinal)) return stored.Substring(PlainPrefix.Length);
            try
            {
                var data = Convert.FromBase64String(stored);
                var inBlob = new DATA_BLOB { cbData = data.Length, pbData = Marshal.AllocHGlobal(data.Length) };
                Marshal.Copy(data, 0, inBlob.pbData, data.Length);
                var outBlob = new DATA_BLOB();
                var empty = new DATA_BLOB();
                bool ok = CryptUnprotectData(ref inBlob, IntPtr.Zero, ref empty, IntPtr.Zero, IntPtr.Zero, 0, ref outBlob);
                Marshal.FreeHGlobal(inBlob.pbData);
                if (!ok) return "";
                var outBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, outBytes, 0, outBlob.cbData);
                LocalFree(outBlob.pbData);
                return Encoding.UTF8.GetString(outBytes);
            }
            catch
            {
                return "";
            }
        }
    }
}
