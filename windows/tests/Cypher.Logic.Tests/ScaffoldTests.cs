using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Tests;

/// <summary>Keeps the test project running until the flow tests (W2, W3) arrive.</summary>
public class ScaffoldTests
{
    [Fact]
    public void PasteOutcomeWithoutBlockerCountsAsPasted()
    {
        Assert.True(PasteOutcome.Pasted.WasPasted);
        Assert.False(new PasteOutcome(PasteBlocker.ElevatedTarget).WasPasted);
    }
}
