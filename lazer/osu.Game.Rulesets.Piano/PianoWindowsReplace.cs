using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace osu.Game.Rulesets.Piano;

internal static class PianoWindowsReplace
{
    // FILE_RENAME_INFO with POSIX semantics lets the current process retain its mapped image.
    // The next process opening the same path sees the new file.
    internal static void Rename(string source, string target)
    {
        const uint deleteAccess = 0x10000;
        const uint openExisting = 3;
        const int fileRenameInfoEx = 22;
        const int replaceExistingWithPosixSemantics = 1 | 2;
        using var handle = CreateFileW(source, deleteAccess, FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero, openExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        byte[] name = Encoding.Unicode.GetBytes(target);
        int lengthOffset = 2 * IntPtr.Size; // flags, padding and a NULL root directory handle
        int nameOffset = lengthOffset + sizeof(int);
        byte[] info = new byte[nameOffset + name.Length + sizeof(char)];
        BitConverter.TryWriteBytes(info.AsSpan(), replaceExistingWithPosixSemantics);
        BitConverter.TryWriteBytes(info.AsSpan(lengthOffset), name.Length);
        name.CopyTo(info, nameOffset);
        if (!SetFileInformationByHandle(handle, fileRenameInfoEx, info, (uint)info.Length))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not replace the Piano DLL. Use the Releases page to update with osu! closed.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, IntPtr security,
                                                     uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] data, uint size);
}
