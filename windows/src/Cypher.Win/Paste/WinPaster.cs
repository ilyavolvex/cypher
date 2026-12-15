using Cypher.Logic.Interfaces;
using Cypher.Logic.Paste;

namespace Cypher.Win.Paste;

/// <summary>The <see cref="IPaster"/> the app uses: the tested <see cref="Paster"/> over the Win32 clipboard and SendInput.</summary>
internal static class WinPaster
{
    /// <summary>Call on the WPF dispatcher thread; the clipboard owner window is created there on first use.</summary>
    public static IPaster Create(IClock clock) => new Paster(new WinClipboard(), new WinKeyInjector(), clock);
}
