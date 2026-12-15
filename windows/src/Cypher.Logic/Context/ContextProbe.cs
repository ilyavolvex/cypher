using Cypher.Logic.Interfaces;
using Cypher.Logic.Paste;

namespace Cypher.Logic.Context;

/// <summary>
/// Starts the read of the text around the cursor at key up. How long to wait for it is the
/// caller's choice at the point of use (Mac: <c>ContextProbe.finished()</c>, which waits only what
/// is left of the 50 ms limit). Terminals are never read.
/// </summary>
public sealed class ContextProbe(IFocusReader reader, IClock clock) : IContextProbe
{
    public PendingContextRead Start()
    {
        var app = reader.ForegroundApp();
        var started = clock.Now;
        // Terminals expose their whole scrollback, and the UIA caret is not the prompt cursor there.
        if (Terminals.Contains(app))
            return new(app, started, Task.FromResult(ContextRead.Unknown(app) with { Status = ContextReadStatus.Skipped }));
        return new(app, started, Read(app));
    }

    /// <summary>The reader's answer as a <see cref="ContextRead"/>; never faults.</summary>
    private async Task<ContextRead> Read(string app)
    {
        try
        {
            // Pure work after the await, so it need not come back to the controller's thread.
            var snapshot = await reader.ReadAsync().ConfigureAwait(false);
            return FocusReading.Interpret(app, snapshot);
        }
        // UI Automation is a system boundary; any failure means "not known", and not safe for History.
        catch (Exception)
        {
            return ContextRead.Failed(app);
        }
    }
}
