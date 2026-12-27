using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Moneta.Infrastructure.Storage;

internal static class StorageCompanions
{
    internal static bool HasRecoveryFiles(string database) =>
        EntryExists(database + "-wal") || EntryExists(database + "-shm") || EntryExists(database + "-journal");

    private static bool EntryExists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
    }

    internal static FileStream OpenLease(string marker)
    {
        if (!OperatingSystem.IsWindows())
            return new FileStream(marker, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        const uint readWrite = 0xC0000000;
        const uint readWriteData = 0x80100006; // GENERIC_READ | SYNCHRONIZE | FILE_WRITE_DATA | FILE_APPEND_DATA
        const uint delete = 0x00010000;
        const uint openAlways = 4;
        const uint openReparsePoint = 0x00200000;
        const int accessDenied = 5;
        const int fileDispositionInfo = 4;
        var canDelete = true;
        SafeFileHandle Open(uint access) => CreateFile(marker, access, 0, IntPtr.Zero, openAlways,
            openReparsePoint | (uint)FileAttributes.Hidden, IntPtr.Zero);
        var handle = Open(readWrite | delete);
        if (handle.IsInvalid && Marshal.GetLastWin32Error() == accessDenied)
        {
            // Some folders allow ordinary writes without allowing deletion or attribute changes.
            handle.Dispose();
            canDelete = false;
            handle = Open(readWrite);
            if (handle.IsInvalid && Marshal.GetLastWin32Error() == accessDenied)
            {
                handle.Dispose();
                handle = Open(readWriteData);
            }
        }
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            // A held delete-pending lock reports ERROR_ACCESS_DENIED on Windows; keep IOException so callers report InUse.
            throw new IOException(new Win32Exception(error).Message, unchecked((int)(0x80070000u | (uint)error)));
        }

        try
        {
            var attributes = File.GetAttributes(handle);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException(L.Get("MonetaFile.ThisDocumentIsAlreadyOpenOrItsLock"));
            if (RandomAccess.GetLength(handle) != 0)
                return new FileStream(handle, FileAccess.ReadWrite);
            try { File.SetAttributes(handle, (attributes & ~FileAttributes.Normal) | FileAttributes.Hidden); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }

            // The OS removes this empty marker when the held handle closes, including process exit.
            // Checking while holding the handle avoids deleting a file reserved by a competing opener.
            byte deleteFile = 1;
            if (canDelete) _ = SetFileInformationByHandle(handle, fileDispositionInfo, in deleteFile, 1);
            return new FileStream(handle, FileAccess.ReadWrite);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static void HideWalFiles(string database)
    {
        if (!OperatingSystem.IsWindows()) return;
        Hide(database + "-wal");
        Hide(database + "-shm");
    }

    private static void Hide(string path)
    {
        try
        {
            var flags = File.GetAttributes(path);
            if ((flags & (FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0)
                File.SetAttributes(path, flags | FileAttributes.Hidden);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint attributes, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, in byte info, uint size);
}
