using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// Hands a reviewed diagnostic log archive to the user's own mail program through the
/// DIAGNOSTIC-REPORT 0.16 desktop native ladder: Simple MAPI composer modal to the host window first,
/// then clipboard file copy + Explorer file reveal + registered-handler-checked <c>mailto:</c>.
/// </summary>
/// <remarks>
/// The application never opens a background network connection to send logs. Every path hands off to a
/// local user-confirmed channel, and a blind <c>mailto:</c> launch is skipped when Windows has no
/// registered mail handler.
/// </remarks>
internal static class LogReportMailer
{
    private const uint MapiLogonUi = 0x1;
    private const uint MapiDialog = 0x8;
    private const uint MapiTo = 1;
    private const uint AssocFNone = 0;
    private const uint AssocStrExecutable = 2;

    /// <summary>
    /// Opens the default Simple MAPI mail composer modal to <paramref name="ownerHandle"/> with
    /// <paramref name="attachmentPath"/> attached and <paramref name="recipient"/> addressed. The composer holds its
    /// thread until the mail is sent or closed, so it gets an STA thread of its own: on the UI thread it froze every
    /// player window for that long.
    /// </summary>
    public static Task<NativeMailOutcome> SendViaSimpleMapiAsync(
        string recipient,
        string attachmentPath,
        string subject,
        string body,
        nint ownerHandle)
    {
        var outcome = new TaskCompletionSource<NativeMailOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                outcome.SetResult(SendViaSimpleMapi(recipient, attachmentPath, subject, body, ownerHandle));
            }
            catch (Exception exception)
            {
                outcome.SetException(exception);
            }
        })
        {
            IsBackground = true,
            Name = "Simple MAPI composer"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return outcome.Task;
    }

    private static NativeMailOutcome SendViaSimpleMapi(
        string recipient,
        string attachmentPath,
        string subject,
        string body,
        nint ownerHandle)
    {
        if (string.IsNullOrWhiteSpace(attachmentPath) || !File.Exists(attachmentPath))
        {
            return NativeMailOutcome.Unavailable;
        }

        try
        {
            if (TrySendUnicodeMapi(recipient, attachmentPath, subject, body, ownerHandle, out var unicodeCode))
            {
                return DiagnosticMailHandoff.ClassifyMapiResult(unicodeCode);
            }

            if (TrySendAnsiMapi(recipient, attachmentPath, subject, body, ownerHandle, out var ansiCode))
            {
                return DiagnosticMailHandoff.ClassifyMapiResult(ansiCode);
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or SEHException or ExternalException or IOException)
        {
            return NativeMailOutcome.Unavailable;
        }

        return NativeMailOutcome.Unavailable;
    }

    /// <summary>Checks whether Windows has a registered mailto/MAPI handler before launching mailto.</summary>
    public static bool HasMailHandler()
    {
        string? userChoice = null;
        string? openCommand = null;
        var mapiClients = new List<string>();

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\mailto\UserChoice", writable: false);
            userChoice = key?.GetValue("ProgId") as string;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            userChoice = null;
        }

        var assocExecutable = QueryMailtoExecutable();

        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(@"mailto\shell\open\command", writable: false);
            openCommand = key?.GetValue(null) as string;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            openCommand = null;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Clients\Mail", writable: false);
            if (key is not null)
            {
                mapiClients.AddRange(key.GetSubKeyNames());
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            mapiClients.Clear();
        }

        return DiagnosticMailHandoff.IsMailHandlerRegistered(
            userChoice,
            assocExecutable,
            openCommand,
            mapiClients,
            File.Exists);
    }

    /// <summary>Places the archive file onto the Windows clipboard as a file drop list. Best-effort, never throws.</summary>
    public static bool CopyFileToClipboard(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            var files = new StringCollection { filePath };
            Clipboard.SetFileDropList(files);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    /// <summary>Opens Windows Explorer with the archive selected in its folder.</summary>
    public static bool RevealFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        return TryStart(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
    }

    /// <summary>Opens the redacted archive using its default Windows handler for pre-send inspection.</summary>
    public static bool OpenFile(string filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        TryStart(new ProcessStartInfo(filePath) { UseShellExecute = true });

    /// <summary>Opens the default mail program with recipient, subject and body prepared.</summary>
    public static bool Compose(string recipient, string subject, string body) =>
        TryStart(new ProcessStartInfo(DiagnosticMailLink.Build(recipient, subject, body)) { UseShellExecute = true });

    /// <summary>Opens the archive's containing folder after the user explicitly asks for it.</summary>
    public static bool OpenFolder(string folder) =>
        TryStart(new ProcessStartInfo(folder) { UseShellExecute = true });

    private static bool TrySendUnicodeMapi(
        string recipient,
        string attachmentPath,
        string subject,
        string body,
        nint ownerHandle,
        out int returnCode)
    {
        returnCode = -1;
        var fileDesc = new MapiFileDescW
        {
            Position = unchecked((uint)-1),
            Path = attachmentPath,
            FileName = Path.GetFileName(attachmentPath)
        };
        var recipDesc = new MapiRecipDescW
        {
            RecipClass = MapiTo,
            Name = recipient,
            Address = "SMTP:" + recipient
        };

        var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFileDescW>());
        var recipPtr = Marshal.AllocHGlobal(Marshal.SizeOf<MapiRecipDescW>());
        var fileInit = false;
        var recipInit = false;
        try
        {
            Marshal.StructureToPtr(fileDesc, filePtr, fDeleteOld: false);
            fileInit = true;
            Marshal.StructureToPtr(recipDesc, recipPtr, fDeleteOld: false);
            recipInit = true;

            var message = new MapiMessageW
            {
                Subject = subject,
                NoteText = body,
                RecipCount = 1,
                Recips = recipPtr,
                FileCount = 1,
                Files = filePtr
            };

            returnCode = MAPISendMailW(IntPtr.Zero, ownerHandle, ref message, MapiLogonUi | MapiDialog, 0);
            return returnCode != DiagnosticMailHandoff.MapiNotSupported;
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
        finally
        {
            if (fileInit)
            {
                Marshal.DestroyStructure<MapiFileDescW>(filePtr);
            }

            if (recipInit)
            {
                Marshal.DestroyStructure<MapiRecipDescW>(recipPtr);
            }

            Marshal.FreeHGlobal(filePtr);
            Marshal.FreeHGlobal(recipPtr);
        }
    }

    private static bool TrySendAnsiMapi(
        string recipient,
        string attachmentPath,
        string subject,
        string body,
        nint ownerHandle,
        out int returnCode)
    {
        returnCode = -1;
        var fileDesc = new MapiFileDesc
        {
            Position = unchecked((uint)-1),
            Path = attachmentPath,
            FileName = Path.GetFileName(attachmentPath)
        };
        var recipDesc = new MapiRecipDesc
        {
            RecipClass = MapiTo,
            Name = recipient,
            Address = "SMTP:" + recipient
        };

        var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFileDesc>());
        var recipPtr = Marshal.AllocHGlobal(Marshal.SizeOf<MapiRecipDesc>());
        var fileInit = false;
        var recipInit = false;
        try
        {
            Marshal.StructureToPtr(fileDesc, filePtr, fDeleteOld: false);
            fileInit = true;
            Marshal.StructureToPtr(recipDesc, recipPtr, fDeleteOld: false);
            recipInit = true;

            var message = new MapiMessage
            {
                Subject = subject,
                NoteText = body,
                RecipCount = 1,
                Recips = recipPtr,
                FileCount = 1,
                Files = filePtr
            };

            returnCode = MAPISendMail(IntPtr.Zero, ownerHandle, ref message, MapiLogonUi | MapiDialog, 0);
            return true;
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
        finally
        {
            if (fileInit)
            {
                Marshal.DestroyStructure<MapiFileDesc>(filePtr);
            }

            if (recipInit)
            {
                Marshal.DestroyStructure<MapiRecipDesc>(recipPtr);
            }

            Marshal.FreeHGlobal(filePtr);
            Marshal.FreeHGlobal(recipPtr);
        }
    }

    private static string? QueryMailtoExecutable()
    {
        try
        {
            uint length = 0;
            var hr = AssocQueryStringW(AssocFNone, AssocStrExecutable, "mailto", null, null, ref length);
            if (length == 0 || (hr != 0 && hr != 1))
            {
                return null;
            }

            var buffer = new char[length];
            hr = AssocQueryStringW(AssocFNone, AssocStrExecutable, "mailto", null, buffer, ref length);
            if (hr != 0 || length == 0)
            {
                return null;
            }

            var charCount = (int)Math.Min(length, (uint)buffer.Length);
            return new string(buffer, 0, charCount).TrimEnd('\0');
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static bool TryStart(ProcessStartInfo start)
    {
        try
        {
            Process.Start(start);
            return true;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or ObjectDisposedException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiRecipDescW
    {
        public uint Reserved;
        public uint RecipClass;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Address;
        public uint EntryIdSize;
        public nint EntryId;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiFileDescW
    {
        public uint Reserved;
        public uint Flags;
        public uint Position;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Path;
        [MarshalAs(UnmanagedType.LPWStr)] public string? FileName;
        public nint FileType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiMessageW
    {
        public uint Reserved;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Subject;
        [MarshalAs(UnmanagedType.LPWStr)] public string? NoteText;
        [MarshalAs(UnmanagedType.LPWStr)] public string? MessageType;
        [MarshalAs(UnmanagedType.LPWStr)] public string? DateReceived;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ConversationId;
        public uint Flags;
        public nint Originator;
        public uint RecipCount;
        public nint Recips;
        public uint FileCount;
        public nint Files;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct MapiRecipDesc
    {
        public uint Reserved;
        public uint RecipClass;
        [MarshalAs(UnmanagedType.LPStr)] public string? Name;
        [MarshalAs(UnmanagedType.LPStr)] public string? Address;
        public uint EntryIdSize;
        public nint EntryId;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct MapiFileDesc
    {
        public uint Reserved;
        public uint Flags;
        public uint Position;
        [MarshalAs(UnmanagedType.LPStr)] public string? Path;
        [MarshalAs(UnmanagedType.LPStr)] public string? FileName;
        public nint FileType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct MapiMessage
    {
        public uint Reserved;
        [MarshalAs(UnmanagedType.LPStr)] public string? Subject;
        [MarshalAs(UnmanagedType.LPStr)] public string? NoteText;
        [MarshalAs(UnmanagedType.LPStr)] public string? MessageType;
        [MarshalAs(UnmanagedType.LPStr)] public string? DateReceived;
        [MarshalAs(UnmanagedType.LPStr)] public string? ConversationId;
        public uint Flags;
        public nint Originator;
        public uint RecipCount;
        public nint Recips;
        public uint FileCount;
        public nint Files;
    }

    [DllImport("MAPI32.DLL", EntryPoint = "MAPISendMailW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MAPISendMailW(nint session, nint uiParam, ref MapiMessageW message, uint flags, uint reserved);

    [DllImport("MAPI32.DLL", EntryPoint = "MAPISendMail", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern int MAPISendMail(nint session, nint uiParam, ref MapiMessage message, uint flags, uint reserved);

    [DllImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(
        uint flags,
        uint str,
        [MarshalAs(UnmanagedType.LPWStr)] string pszAssoc,
        [MarshalAs(UnmanagedType.LPWStr)] string? pszExtra,
        [Out] char[]? pszOut,
        ref uint pcchOut);
}
