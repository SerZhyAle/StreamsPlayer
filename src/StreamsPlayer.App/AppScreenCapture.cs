using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0342 / <c>REMOTE-CONTROL</c> rule 26: one picture of the whole virtual screen, saved as one PNG whose name and
/// <c>tIME</c> chunk carry the capture time (CAPTURE-OUTPUT's <c>screenshot</c> kind), and answered with the file's full
/// path - never with the picture. Read through GDI on a worker thread.
/// </summary>
internal static class AppScreenCapture
{
    public const string Saved = "A screenshot was saved.";
    public const string SavedInFallback = "A screenshot was saved in the next folder, because the first one took no file.";
    public const string Locked = "The device is locked, so its screen cannot be captured; nothing was saved.";
    public const string NotCaptured = "Windows gave no picture of the screen; nothing was saved.";
    public const string NotWritten = "No folder took the screenshot.";

    private const string PathMember = "path";

    // SM_XVIRTUALSCREEN, SM_YVIRTUALSCREEN, SM_CXVIRTUALSCREEN, SM_CYVIRTUALSCREEN.
    private const int VirtualLeft = 76;
    private const int VirtualTop = 77;
    private const int VirtualWidth = 78;
    private const int VirtualHeight = 79;

    /// <summary>SRCCOPY with CAPTUREBLT, so layered windows are in the picture as the person sees them.</summary>
    private const uint CopyWithLayered = 0x00CC0020 | 0x40000000;

    internal static Task<AppCommandResponse> SaveAsync(
        string requestId, IReadOnlyList<string> chain, CurrentLog? log, CancellationToken cancellationToken) =>
        Task.Run(() => Save(requestId, chain, log), cancellationToken);

    private static AppCommandResponse Save(string requestId, IReadOnlyList<string> chain, CurrentLog? log)
    {
        // The secure desktop is not the person's program's to read; a black picture reported as done would not be true.
        if (AppDeviceInterop.IsWorkstationLocked())
        {
            return AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed, Locked);
        }

        var takenAt = DateTimeOffset.Now;
        byte[] png;
        try
        {
            png = PngTimeChunk.Insert(Capture(), takenAt.DateTime);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException
                                              or InvalidDataException or NotSupportedException or OverflowException
                                              or OutOfMemoryException)
        {
            log?.Error("Screenshot capture failed", exception);
            return AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed, NotCaptured);
        }

        try
        {
            var (path, skipped) = CapturedFrameWriter.WriteToChain(
                chain, CaptureFileName.For(CaptureKind.Screenshot, takenAt, null), png);
            log?.Event("SCREENSHOT", "result=saved", $"fallback={skipped is not null}");
            // CAPTURE-OUTPUT rule 11: the path in the answer is where the person who asked is told it went.
            return AppCommandResponse.Done(requestId, skipped is null ? Saved : SavedInFallback,
                new JsonObject { [PathMember] = path });
        }
        catch (Exception exception) when (CaptureFolders.IsFolderRefusal(exception))
        {
            log?.Error("Screenshot write failed", exception);
            return AppCommandResponse.Failed(requestId, AppCommandReason.IoError, AppCommandExit.Io, NotWritten);
        }
    }

    private static byte[] Capture()
    {
        var left = GetSystemMetrics(VirtualLeft);
        var top = GetSystemMetrics(VirtualTop);
        var width = GetSystemMetrics(VirtualWidth);
        var height = GetSystemMetrics(VirtualHeight);
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("The virtual screen has no size.");
        }

        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
        {
            throw new Win32Exception();
        }

        var memory = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var previous = IntPtr.Zero;
        try
        {
            memory = CreateCompatibleDC(screen);
            // A negative height asks for rows from the top, the order the encoder reads them in.
            var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero)
            {
                throw new Win32Exception();
            }

            previous = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, screen, left, top, CopyWithLayered))
            {
                throw new Win32Exception();
            }

            _ = GdiFlush();
            var stride = checked(width * 4);
            var pixels = new byte[checked(stride * height)];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            // The encoder lives on this worker: it is a DispatcherObject and saves where it was made.
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(
                BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride)));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            return buffer.ToArray();
        }
        finally
        {
            if (previous != IntPtr.Zero)
            {
                _ = SelectObject(memory, previous);
            }

            if (bitmap != IntPtr.Zero)
            {
                _ = DeleteObject(bitmap);
            }

            if (memory != IntPtr.Zero)
            {
                _ = DeleteDC(memory);
            }

            _ = ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint Used, Important;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr handle);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
}
