namespace CaptMate.Core.S57;

public interface IS63HardwareIdProvider
{
    /// <summary>Returns the OEM-issued five-byte HW_ID as ten hexadecimal characters.</summary>
    string GetHardwareId();
}
