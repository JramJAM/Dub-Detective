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

    internal static AppAppearance LegacyMode(string path)
    {
        if (!Path.Exists(path)) return AppAppearance.System;
        try
        {
            var old = Read(path, out _);
            if (old.TryGetProperty("selected", out var selection))
                return selection.GetString() switch
                {
                    "light" => AppAppearance.Light, "dark" => AppAppearance.Dark, _ => AppAppearance.System
                };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or CryptographicException) { }
        return AppAppearance.System;
    }

    internal static JsonElement Read(string path, out byte[] original)
    {
        FileAccessPolicy.RejectLink(path);
        if (!IsRegularFile(path) || new FileInfo(path).Length > ThemeFile.MaxBytes + 65536)
            throw new InvalidDataException();
        byte[] data = original = File.ReadAllBytes(path);
        if (OperatingSystem.IsWindows())
            data = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        return JsonElement.Parse(data, new JsonDocumentOptions { AllowDuplicateProperties = false });
    }

    internal static byte[] Write(string path, JsonElement value, byte[]? expected = null)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        FileAccessPolicy.RejectLink(directory);
        FileAccessPolicy.RejectLink(path);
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
            if (expected != null && !Matches(path, expected))
                throw new IOException("The saved appearance has changed in another window.");
            File.Move(temporary, path, overwrite: expected != null);
            return data;
        }
        finally { File.Delete(temporary); }
    }

    internal static bool Matches(string path, byte[] expected)
    {
        FileAccessPolicy.RejectLink(path);
        if (!IsRegularFile(path)) return false;
        using var stream = File.OpenRead(path);
        if (stream.Length != expected.Length) return false;
        Span<byte> block = stackalloc byte[4096];
        for (int i = 0; i < expected.Length; i += block.Length)
        {
            var bytes = block[..Math.Min(block.Length, expected.Length - i)];
            stream.ReadExactly(bytes);
            if (!bytes.SequenceEqual(expected.AsSpan(i, bytes.Length))) return false;
        }
        return true;
    }
}
