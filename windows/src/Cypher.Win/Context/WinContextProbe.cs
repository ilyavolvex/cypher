using Cypher.Logic.Context;
using Cypher.Logic.Interfaces;

namespace Cypher.Win.Context;

/// <summary>The <see cref="IContextProbe"/> the app uses: the tested <see cref="ContextProbe"/> over UI Automation.</summary>
internal static class WinContextProbe
{
    /// <summary>Starts the reader thread; keep one for the app's lifetime.</summary>
    public static IContextProbe Create(IClock clock) => new ContextProbe(new UiaFocusReader(), clock);
}
