using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Accounting.Security;

/// <summary>
/// Windows implementation of <see cref="IDeviceIdentityProvider"/>.
///
/// The fingerprint combines the volume serial number with the physical device
/// serial read over WMI, then hashes the pair. Using both means a plain reformat
/// (which changes the volume serial) and a straight file copy to another stick
/// (which changes the hardware serial) are each detected.
///
/// Both values are forgeable. See the commentary on <see cref="DeviceBinding"/>:
/// this layer raises the effort required, it does not make copying impossible.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDeviceIdentityProvider : IDeviceIdentityProvider
{
    public string GetFingerprint(string path)
    {
        var root = GetRoot(path);
        if (root is null) return "";

        var volumeSerial = GetVolumeSerial(root);
        var hardwareSerial = GetHardwareSerial(root);

        // If WMI gives nothing, fall back to the volume serial alone rather than
        // failing shut. The user is told in Settings that the weaker check is in use.
        var material = $"v1|{volumeSerial}|{hardwareSerial}";
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(material)))[..32];
    }

    public string GetVolumeLabel(string path)
    {
        var root = GetRoot(path);
        if (root is null) return "";
        try
        {
            var info = new DriveInfo(root);
            return info.IsReady ? info.VolumeLabel : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException)
        {
            return "";
        }
    }

    public bool IsPresent(string path)
    {
        var root = GetRoot(path);
        if (root is null) return false;
        try
        {
            var info = new DriveInfo(root);
            return info.IsReady && Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>True when the hardware serial could not be read, so only the weaker check applies.</summary>
    public bool IsUsingWeakIdentityOnly(string path)
    {
        var root = GetRoot(path);
        return root is not null && string.IsNullOrEmpty(GetHardwareSerial(root));
    }

    private static string? GetRoot(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return Path.GetPathRoot(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                                      or PathTooLongException)
        {
            return null;
        }
    }

    private static string GetVolumeSerial(string root)
    {
        try
        {
            // Reading the volume serial through WMI avoids a P/Invoke and works
            // the same on 32-bit and 64-bit Windows.
            var letter = root.TrimEnd('\\');
            using var searcher = new System.Management.ManagementObjectSearcher(
                $"SELECT VolumeSerialNumber FROM Win32_LogicalDisk WHERE DeviceID = '{letter}'");
            foreach (var item in searcher.Get())
                return item["VolumeSerialNumber"]?.ToString() ?? "";
        }
        catch (Exception ex) when (ex is System.Management.ManagementException
                                      or UnauthorizedAccessException or InvalidOperationException)
        {
            // WMI unavailable or blocked: fall through to the empty string.
        }
        return "";
    }

    private static string GetHardwareSerial(string root)
    {
        try
        {
            var letter = root.TrimEnd('\\');
            // Logical disk -> partition -> physical drive, the standard WMI walk.
            using var partitions = new System.Management.ManagementObjectSearcher(
                $"ASSOCIATORS OF {{Win32_LogicalDisk.DeviceID='{letter}'}} " +
                "WHERE AssocClass = Win32_LogicalDiskToPartition");

            foreach (var partition in partitions.Get())
            {
                using var drives = new System.Management.ManagementObjectSearcher(
                    $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{partition["DeviceID"]}'}} " +
                    "WHERE AssocClass = Win32_DiskDriveToDiskPartition");

                foreach (var drive in drives.Get())
                {
                    var serial = drive["SerialNumber"]?.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(serial)) return serial;
                }
            }
        }
        catch (Exception ex) when (ex is System.Management.ManagementException
                                      or UnauthorizedAccessException or InvalidOperationException)
        {
            // Some USB bridge chipsets report no serial at all. Handled by the caller.
        }
        return "";
    }
}
