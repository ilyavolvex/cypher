using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Cypher.Logic.Context;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.UI.Accessibility;

namespace Cypher.Win.Context;

/// <summary>
/// Reads the focused element through the UI Automation COM client API on its own thread.
/// </summary>
/// <remarks>
/// COM API rather than <c>System.Windows.Automation</c>: the managed classes sit on the flat
/// UiaNodeFromFocus-style functions Microsoft marks "should not be used in new applications", and
/// lack <c>IUIAutomationTextPattern2.GetCaretRange</c>, the caret of fields that report no selection.
/// MTA thread that owns no windows, as Microsoft's UIA threading guidance requires for a client
/// that may also read its own UI (the self-test reads our own text box).
/// </remarks>
internal sealed unsafe class UiaFocusReader : IFocusReader, IDisposable
{
    private readonly BlockingCollection<TaskCompletionSource<FocusSnapshot?>> _requests = new();
    private int _busy;

    public UiaFocusReader()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "Cypher UI Automation" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public string ForegroundApp() => ForegroundProcess.Name();

    public Task<FocusSnapshot?> ReadAsync()
    {
        // A read stuck in a slow provider must not make the next dictation queue behind it.
        // A fault, never null: null means "UI Automation answered and nothing has focus", which the
        // flow treats as safe (FocusReading's contract); an unread field is not known to be safe.
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            return Task.FromException<FocusSnapshot?>(new InvalidOperationException("An earlier UI Automation read is still running."));
        var request = new TaskCompletionSource<FocusSnapshot?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests.Add(request);
        return request.Task;
    }

    public void Dispose() => _requests.CompleteAdding();

    private void Run()
    {
        IUIAutomation2? automation = null;
        // IUIAutomation2 is Windows 8 and later; Cypher needs Windows 10 anyway, so this check only satisfies CA1416.
        if (OperatingSystem.IsWindowsVersionAtLeast(10))
        try
        {
            automation = (IUIAutomation2)new CUIAutomation8();
            // Our own wait ends at 50 ms anyway; these keep this thread from hanging for the default
            // 2 s connect and 20 s call timeouts in a frozen app, so the next read can run.
            automation.ConnectionTimeout = 250;
            automation.TransactionTimeout = 250;
        }
        catch (COMException) { }

        foreach (var request in _requests.GetConsumingEnumerable())
        {
            // Every outcome but a finished read faults the task: the flow must not take "could
            // not read" for "read, not a password field".
            if (automation is null || !OperatingSystem.IsWindowsVersionAtLeast(10))
            {
                Volatile.Write(ref _busy, 0);
                request.SetException(new InvalidOperationException("UI Automation is not available."));
                continue;
            }
            try
            {
                var read = Read(automation);
                Volatile.Write(ref _busy, 0);
                request.SetResult(read);
            }
            // UI Automation is a system boundary: a vanished element, an elevated target (UIPI),
            // a timeout. Any exception is caught: one that escaped would end this thread, and
            // every later read would wait forever.
            catch (Exception e)
            {
                Volatile.Write(ref _busy, 0);
                request.SetException(e);
            }
        }
    }

    [SupportedOSPlatform("windows8.0")]
    internal static FocusSnapshot? Read(IUIAutomation2 automation)
    {
        var element = automation.GetFocusedElement();
        // The one null: UI Automation answered, and no element has the focus.
        if (element is null) return null;
        // First, before the control type and before any text is touched: a password field is
        // never read. If this property cannot be read, the call throws and the read faults.
        if (element.CurrentIsPassword) return new FocusSnapshot((int)element.CurrentControlType, IsPassword: true);
        var type = (int)element.CurrentControlType;
        if (!FocusReading.TextTypes.Contains(type)) return new FocusSnapshot(type, false);

        var range = Cursor(element);
        if (range is null) return new FocusSnapshot(type, false);

        // From the selection start, back up to 64 characters. A start already at the field start
        // moves 0 and reads "", which is the "field start" the Joiner wants.
        var before = range.Clone();
        before.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, range, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
        before.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, TextUnit.TextUnit_Character, -FocusReading.TailLength);

        // From the selection end, forward one character: "" at the field end.
        var after = range.Clone();
        after.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, range, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
        after.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, range, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
        after.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, TextUnit.TextUnit_Character, 1);
        var next = Text(after);
        var probe = after.Clone();
        var isLast = probe.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, TextUnit.TextUnit_Character, 1) == 0;

        return new FocusSnapshot(type, false, Text(before), next, isLast);
    }

    /// <summary>The selection (or the caret as an empty selection), or null when the field offers neither.</summary>
    [SupportedOSPlatform("windows8.0")]
    private static IUIAutomationTextRange? Cursor(IUIAutomationElement element)
    {
        if (element.GetCurrentPattern(UIA_PATTERN_ID.UIA_TextPatternId) is not IUIAutomationTextPattern text) return null;
        var selection = text.GetSelection();
        if (selection is not null && selection.Length > 0) return selection.GetElement(0);
        // Some fields report no selection while the caret blinks; TextPattern2 (Windows 8+) asks for the caret itself.
        if (element.GetCurrentPattern(UIA_PATTERN_ID.UIA_TextPattern2Id) is IUIAutomationTextPattern2 text2)
        {
            BOOL active;
            return text2.GetCaretRange(&active);
        }
        return null;
    }

    private static string Text(IUIAutomationTextRange range)
    {
        var text = range.GetText(-1);
        try { return text.ToString() ?? ""; }
        // TRAP: the BSTR is ours to free; the generated signature hands back the raw pointer.
        finally { Marshal.FreeBSTR(text); }
    }
}
