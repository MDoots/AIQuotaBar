using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace AIQuotaBar.App.Pro;

internal static class LocalHistoryPath
{
    private static readonly char[] Separators = ['\\', '/'];
    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    internal static string EnsureLocalFile(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || path.Length < 4 || !char.IsAsciiLetter(path[0]) ||
                path[1] != ':' || path[2] is not ('\\' or '/'))
            {
                throw Unavailable();
            }

            var parts = path[3..].Split(Separators);
            if (parts.Any(part => part.Length == 0 || part[^1] is ' ' or '.' ||
                part.IndexOfAny(InvalidFileNameChars) >= 0 || IsReservedDeviceName(part)))
            {
                throw Unavailable();
            }

            var fullPath = Path.GetFullPath(path);
            var root = Path.GetPathRoot(fullPath)!;
            if (!IsLocalVolume(root))
                throw Unavailable();

            CheckEntry(root, directory: true, allowMissing: false);
            var current = root;
            for (int i = 0; i < parts.Length; i++)
            {
                current = Path.Combine(current, parts[i]);
                if (!CheckEntry(current, directory: i < parts.Length - 1, allowMissing: true))
                    break;
            }

            return fullPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or
            ArgumentException or NotSupportedException)
        {
            throw Unavailable();
        }
    }

    private static bool IsLocalVolume(string root)
    {
        // A substituted drive can hide unchecked ancestors of its backing directory.
        var device = new StringBuilder(1024);
        return QueryDosDeviceW(root[..2], device, (uint)device.Capacity) != 0 &&
            device.ToString().StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) &&
            new DriveInfo(root).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram;
    }

    private static bool CheckEntry(string path, bool directory, bool allowMissing)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                ((attributes & FileAttributes.Directory) != 0) != directory)
            {
                throw Unavailable();
            }

            return true;
        }
        catch (Exception ex) when (allowMissing && ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static bool IsReservedDeviceName(string name)
    {
        var extension = name.IndexOf('.');
        var stem = (extension < 0 ? name : name[..extension]).TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                (char.IsAsciiDigit(stem[3]) || "¹²³".Contains(stem[3])));
    }

    private static IOException Unavailable() => new("History requires a regular file on a local drive.");

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint QueryDosDeviceW(string deviceName, StringBuilder targetPath, uint maximumLength);
}
