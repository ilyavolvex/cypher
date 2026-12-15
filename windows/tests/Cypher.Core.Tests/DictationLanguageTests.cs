// Ported from dictation-own/Tests/DictationCoreTests/DictationLanguageTests.swift, case for case.
// Test list, written before the code (Mac):
// - English is first in the picker; the rest are sorted by name; every language appears once
// - every language has a plain English name, and no two share a name or a code
// - alphabets: Russian and Ukrainian are Cyrillic, Greek is Greek, English and Polish are Latin
// - the list is the model's 25 languages; Bosnian, Belarusian and Serbian are not offered, and a
//   stored selection that names one of them loads without it

using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class DictationLanguageTests
{
    [Fact]
    public void PickerOrder()
    {
        var order = DictationLanguages.PickerOrder;
        Assert.Equal(English, order[0]);
        var rest = order.Skip(1).Select(l => l.Name()).ToList();
        Assert.Equal(rest.Order(StringComparer.Ordinal), rest);
        Assert.Equal(DictationLanguages.All.ToHashSet(), order.ToHashSet());
        Assert.Equal(DictationLanguages.All.Count, order.Count);
    }

    [Fact]
    public void NamesAndCodesAreUnique()
    {
        var all = DictationLanguages.All;
        Assert.Equal(all.Count, all.Select(l => l.Name()).ToHashSet().Count);
        Assert.Equal(all.Count, all.Select(l => l.Code()).ToHashSet().Count);
        Assert.All(all, l => Assert.NotEmpty(l.Name()));
        Assert.Equal("English", English.Name());
    }

    [Fact]
    public void Scripts()
    {
        Assert.Equal(Script.Cyrillic, Russian.Script());
        Assert.Equal(Script.Cyrillic, Ukrainian.Script());
        Assert.Equal(Script.Greek, Greek.Script());
        Assert.Equal(Script.Latin, English.Script());
        Assert.Equal(Script.Latin, Polish.Script());
    }

    [Fact]
    public void OnlyTheModelsLanguages()
    {
        Assert.Equal(25, DictationLanguages.All.Count);
        foreach (var code in new[] { "bs", "be", "sr" }) Assert.Null(DictationLanguages.FromCode(code));
        var loaded = LanguageSelection.Load(["en", "sr", "ru"], null, [], []);
        Assert.Equal([English, Russian], loaded);
    }
}
