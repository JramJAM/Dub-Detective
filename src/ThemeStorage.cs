using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace DubDetective;

internal static class ThemeStorage
{
    public static string DefaultDirectory
    {
        get
        {
            const Environment.SpecialFolderOption option = Environment.SpecialFolderOption.DoNotVerify;
            var root = OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, option)
                : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, option);
                if (!Path.IsPathFullyQualified(home)) throw new DirectoryNotFoundException("Cannot locate your profile.");
                root = Path.Combine(home, OperatingSystem.IsWindows() ? @"AppData\Local" : ".config");
            }
            return Path.Combine(root, "JAM Dub Detective");
        }
    }

    // Opening a Linux named pipe as a JSON file can block the UI indefinitely.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx { [FieldOffset(28)] public ushort Mode; }

    [DllImport("libc", EntryPoint = "statx")]
    private static extern int StatAt(int directory, string path, int flags, uint mask, out Statx status);

    internal static bool IsRegularFile(string path)
    {
        const int currentDirectory = -100, noFollow = 0x100, type = 1;
        return !OperatingSystem.IsLinux() ||
            (StatAt(currentDirectory, path, noFollow, type, out var status) == 0 && (status.Mode & 0xf000) == 0x8000);
    }

    internal static JsonElement Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        if (OperatingSystem.IsWindows())
            data = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        return JsonElement.Parse(data, new JsonDocumentOptions { AllowDuplicateProperties = false });
    }

    internal static void Write(string path, JsonElement value)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else
        {
            Directory.CreateDirectory(directory, owner | UnixFileMode.UserExecute);
            options.UnixCreateMode = owner;
        }
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(value);
        if (OperatingSystem.IsWindows())
            data = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, options))
            {
                file.Write(data);
                file.Flush(true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
