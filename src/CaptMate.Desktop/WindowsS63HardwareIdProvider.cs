using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using CaptMate.Core.S57;

namespace CaptMate.Desktop;

/// <summary>Reads the OEM-provisioned, machine-protected S-63 HW_ID without exposing it in the UI.</summary>
public sealed class WindowsS63HardwareIdProvider : IS63HardwareIdProvider
{
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly string HardwareIdPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "CaptMate", "Security", "hwid.bin");

    public string GetHardwareId()
    {
        if (!File.Exists(HardwareIdPath))
            throw new FileNotFoundException(
                "S-63 hardware identity has not been provisioned by the OEM. Install the protected HW_ID file before loading encrypted cells.",
                HardwareIdPath);

        var protectedBytes = File.ReadAllBytes(HardwareIdPath);
        var input = new DataBlob { Length = protectedBytes.Length, Data = Marshal.AllocHGlobal(protectedBytes.Length) };
        try
        {
            Marshal.Copy(protectedBytes, 0, input.Data, protectedBytes.Length);
            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, out var output))
                throw new CryptographicException($"Unable to unprotect the OEM S-63 hardware identity. Win32 error {Marshal.GetLastWin32Error()}.");

            try
            {
                if (output.Length != 5)
                    throw new InvalidDataException("OEM-provisioned S-63 HW_ID must contain exactly five ASCII hexadecimal characters.");
                var hardwareId = new byte[output.Length];
                try
                {
                    Marshal.Copy(output.Data, hardwareId, 0, output.Length);
                    if (hardwareId.Any(value => !Uri.IsHexDigit((char)value)))
                        throw new InvalidDataException("OEM-provisioned S-63 HW_ID contains non-hexadecimal characters.");
                    return Convert.ToHexString(hardwareId);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(hardwareId);
                    Marshal.Copy(hardwareId, 0, output.Data, output.Length);
                }
            }
            finally
            {
                if (output.Data != IntPtr.Zero)
                {
                    for (var index = 0; index < output.Length; index++)
                        Marshal.WriteByte(output.Data, index, 0);
                    LocalFree(output.Data);
                }
            }
        }
        finally
        {
            if (input.Data != IntPtr.Zero) Marshal.FreeHGlobal(input.Data);
            CryptographicOperations.ZeroMemory(protectedBytes);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input, IntPtr description, IntPtr optionalEntropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
