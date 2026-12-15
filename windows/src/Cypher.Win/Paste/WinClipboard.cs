using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cypher.Logic.Paste;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.System.Memory;
using global::Windows.Win32.UI.WindowsAndMessaging;

namespace Cypher.Win.Paste;

/// <summary>What <see cref="WinClipboard.ReadSnapshot"/> found; finer than Logic's <see cref="SnapshotOutcome"/>, for the self-test.</summary>
internal enum SnapshotResult
{
    /// <summary>Copied whole; the snapshot can be put back.</summary>
    Kept,
    /// <summary>The clipboard could not be opened (another app holds it) or reading failed; nothing was touched.</summary>
    Busy,
    /// <summary>Readable, but over <see cref="WinClipboard.MaxSnapshotBytes"/>: it cannot be kept, so a paste will replace it for good.</summary>
    TooLarge,
    /// <summary>Readable, but its owner took over <see cref="WinClipboard.MaxSnapshotTime"/> to render it: same consequence.</summary>
    TooSlow,
}

/// <summary>
/// The Win32 clipboard for <see cref="Paster"/>: one attempt per call, false on any failure.
/// </summary>
/// <remarks>
/// Create and use it on the controller's (WPF dispatcher) thread. Its owner window lives on that
/// thread, and Windows sends the owner messages (WM_DESTROYCLIPBOARD when another app empties the
/// clipboard) with SendMessage, so that thread must pump messages or the other app hangs.
/// </remarks>
internal sealed unsafe class WinClipboard : IClipboard, IDisposable
{
    internal const uint CfUnicodeText = 13;

    /// <summary>Microsoft Learn, "Cloud Clipboard and Clipboard History Formats" (clipboard-formats).</summary>
    internal static readonly uint ExcludeFormat = PInvoke.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    internal static readonly uint HistoryFormat = PInvoke.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    internal static readonly uint CloudFormat = PInvoke.RegisterClipboardFormat("CanUploadToCloudClipboard");

    /// <summary>Reading a delayed-rendered format makes its owner render it now; past these limits the snapshot is dropped.</summary>
    internal const long MaxSnapshotBytes = 50L * 1024 * 1024;
    internal static readonly TimeSpan MaxSnapshotTime = TimeSpan.FromSeconds(1);

    private HWND _owner;

    public uint SequenceNumber => PInvoke.GetClipboardSequenceNumber();

    /// <summary>
    /// <see cref="IClipboard"/>'s contract: true with a null snapshot when the clipboard was read
    /// but cannot be kept. <see cref="LastSnapshot"/> says which of the two reasons it was.
    /// </summary>
    public bool TrySnapshot(out ClipboardSnapshot? snapshot)
    {
        LastSnapshot = ReadSnapshot(out snapshot);
        return LastSnapshot != SnapshotResult.Busy;
    }

    /// <summary>
    /// What <see cref="Paster"/> calls: too large and too slow both become NotKept, which makes the
    /// flow tell the user once that the previous clipboard could not be kept.
    /// </summary>
    public SnapshotOutcome Snapshot(out ClipboardSnapshot? snapshot)
    {
        LastSnapshot = ReadSnapshot(out snapshot);
        return LastSnapshot switch
        {
            SnapshotResult.Kept => SnapshotOutcome.Kept,
            SnapshotResult.Busy => SnapshotOutcome.Busy,
            _ => SnapshotOutcome.NotKept,
        };
    }

    /// <summary>The result of the latest snapshot, with the reason when it could not be kept.</summary>
    public SnapshotResult LastSnapshot { get; private set; } = SnapshotResult.Kept;

    /// <summary>Copies the clipboard and says why when it could not be kept. Sets <paramref name="snapshot"/> only for Kept.</summary>
    public SnapshotResult ReadSnapshot(out ClipboardSnapshot? snapshot)
    {
        snapshot = null;
        if (!Open()) return SnapshotResult.Busy;
        try
        {
            var items = new List<ClipboardItem>();
            var marked = false;
            long total = 0;
            var clock = Stopwatch.StartNew();
            for (uint format = PInvoke.EnumClipboardFormats(0); format != 0; format = PInvoke.EnumClipboardFormats(format))
            {
                if (!IsMemoryFormat(format)) continue;
                // TRAP: a delayed-rendered format blocks here until its owner renders it, and that
                // call cannot be cut short; the time limit is only checked between formats.
                var data = Read(format);
                if (data is null) continue;
                total += data.Length;
                if (total > MaxSnapshotBytes) return SnapshotResult.TooLarge;
                if (clock.Elapsed > MaxSnapshotTime) return SnapshotResult.TooSlow;
                items.Add(new ClipboardItem(format, data));
                if (format == ExcludeFormat || (format == HistoryFormat && data.Length >= 4 && BitConverter.ToUInt32(data) == 0))
                    marked = true;
            }
            snapshot = new ClipboardSnapshot(items, marked);
            return SnapshotResult.Kept;
        }
        catch (Exception) { return SnapshotResult.Busy; }
        finally { PInvoke.CloseClipboard(); }
    }

    public bool TrySetText(string text)
    {
        if (!Open()) return false;
        try
        {
            if (!PInvoke.EmptyClipboard()) return false;
            var bytes = new byte[(text.Length + 1) * 2];
            System.Text.Encoding.Unicode.GetBytes(text, 0, text.Length, bytes, 0);
            var zero = new byte[4];
            // Exclude takes any data; the two others take a DWORD 0 meaning "no".
            return Put(CfUnicodeText, bytes) && Put(ExcludeFormat, zero) && Put(HistoryFormat, zero) && Put(CloudFormat, zero);
        }
        catch (Exception) { return false; }
        finally { PInvoke.CloseClipboard(); }
    }

    public bool TryRestore(ClipboardSnapshot snapshot)
    {
        if (!Open()) return false;
        try
        {
            if (!PInvoke.EmptyClipboard()) return false;
            var ok = true;
            foreach (var item in snapshot.Items) ok &= Put(item.Format, item.Data);
            return ok;
        }
        catch (Exception) { return false; }
        finally { PInvoke.CloseClipboard(); }
    }

    public bool TryClear()
    {
        if (!Open()) return false;
        try { return PInvoke.EmptyClipboard(); }
        finally { PInvoke.CloseClipboard(); }
    }

    /// <summary>The bytes of one format, for the self-test. Null when absent.</summary>
    internal byte[]? ReadFormat(uint format)
    {
        if (!Open()) return null;
        try { return Read(format); }
        finally { PInvoke.CloseClipboard(); }
    }

    public void Dispose()
    {
        if (_owner != HWND.Null) PInvoke.DestroyWindow(_owner);
        _owner = HWND.Null;
    }

    private bool Open()
    {
        if (_owner == HWND.Null)
        {
            // TRAP: OpenClipboard(NULL) makes EmptyClipboard set a NULL owner, and SetClipboardData
            // then fails (OpenClipboard docs). A message-only window of the built-in STATIC class
            // is the cheapest real owner.
            _owner = PInvoke.CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, new HWND((nint)(-3)), null, null, null);
            if (_owner == HWND.Null) return false;
        }
        // Another app holding the clipboard open makes this fail; Paster retries.
        return PInvoke.OpenClipboard(_owner);
    }

    /// <summary>
    /// Formats whose handle is an HGLOBAL the system frees on empty, so a byte copy is the whole
    /// thing. Not these: CF_BITMAP, CF_METAFILEPICT, CF_PALETTE, CF_ENHMETAFILE and their DSP
    /// variants are GDI handles or point at one (CF_DIB, synthesized from a bitmap, carries the
    /// image instead); CF_OWNERDISPLAY has no data; the private and GDIOBJ ranges are freed by
    /// their owner, not the system, so a copy we put back would leak (standard-clipboard-formats).
    /// </summary>
    private static bool IsMemoryFormat(uint format) => format switch
    {
        2 or 3 or 9 or 14 or 0x80 or 0x82 or 0x83 or 0x8E => false,
        >= 0x200 and <= 0x3FF => false,
        _ => true,
    };

    private static byte[]? Read(uint format)
    {
        var handle = (HGLOBAL)(nint)PInvoke.GetClipboardData(format).Value;
        if (handle == HGLOBAL.Null) return null;
        var size = PInvoke.GlobalSize(handle);
        var source = PInvoke.GlobalLock(handle);
        if (source is null) return null;
        try
        {
            // TRAP: the clipboard still owns this handle; read it, never free it.
            var data = new byte[(int)size];
            Marshal.Copy((nint)source, data, 0, data.Length);
            return data;
        }
        finally { PInvoke.GlobalUnlock(handle); }
    }

    private static bool Put(uint format, byte[] data)
    {
        // TRAP: SetClipboardData requires GMEM_MOVEABLE memory, takes ownership only on success,
        // and the block must be unlocked before it is handed over. On failure it is still ours to free.
        var handle = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, (nuint)Math.Max(data.Length, 1));
        if (handle == HGLOBAL.Null) return false;
        var target = PInvoke.GlobalLock(handle);
        if (target is null)
        {
            PInvoke.GlobalFree(handle);
            return false;
        }
        Marshal.Copy(data, 0, (nint)target, data.Length);
        PInvoke.GlobalUnlock(handle);
        if (PInvoke.SetClipboardData(format, (HANDLE)(nint)handle.Value) == HANDLE.Null)
        {
            PInvoke.GlobalFree(handle);
            return false;
        }
        return true;
    }
}
