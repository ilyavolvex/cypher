using System.Text.Json;
using Cypher.Core;
using Cypher.Logic.Language;
using Xunit.Abstractions;

namespace Cypher.Logic.Tests.Language;

public class NameTaggerTests(ITestOutputHelper output)
{
    private static readonly NameTagger Names = new(LanguageData.Words);

    /// <summary>The Swift Joiner test: on the Mac Apple's tagger keeps "Anna" capitalised.</summary>
    [Fact]
    public void NamesKeepTheirCapital()
    {
        var d = Joiner.Decide(new Joiner.Context.Known("We met"), "a", 0, null, Joiner.Activity.None, "Anna Smith came from London.", names: Names);
        Assert.True(d.Space);
        Assert.False(d.LowercaseFirst);
        Assert.True(Joiner.Decide(new Joiner.Context.Known("We met"), "a", 0, null, Joiner.Activity.None, "Then we left.", names: Names).LowercaseFirst);
    }

    [Theory]
    [InlineData("Anna came.", true)]
    [InlineData("London is big.", true)]
    [InlineData("LONDON is big.", true)]
    [InlineData("Microsoft makes Windows.", true)]
    [InlineData("Москве нужен офис.", true)]
    [InlineData("Анне понравилось.", true)]
    [InlineData("Then we left.", false)]
    [InlineData("Will you come?", false)]
    [InlineData("Вера в себя.", false)]
    [InlineData("Потом созвонимся.", false)]
    [InlineData("Θα σου στείλω", false)]
    [InlineData("", false)]
    public void FirstWord(string text, bool name) => Assert.Equal(name, Names.StartsWithName(text));

    /// <summary>
    /// 200 dictations continuing a sentence, half opening with a name, labelled by the Mac's
    /// NLTagger (data/language/label_names.swift). Measured 2026-12-04; see NameTagger for the
    /// numbers and what it gets wrong.
    /// </summary>
    [Fact]
    public void TestSetAgainstTheMacAndTheIntendedAnswers()
    {
        var rows = File.ReadLines(Path.Combine(LanguageData.Fixtures, "names-v1-mac.tsv")).Skip(1)
            .Select(l => l.Split('\t')).ToList();
        foreach (var lang in new[] { "en", "ru" })
        {
            var sub = rows.Where(r => r[0] == lang).ToList();
            int mac = 0, intended = 0, falseNames = 0;
            foreach (var r in sub)
            {
                var ours = Names.StartsWithName(r[4]) ? "name" : "word";
                mac += ours == r[2] ? 1 : 0;
                intended += ours == r[1] ? 1 : 0;
                if (ours == "name" && r[1] == "word") falseNames++;
                if (ours != r[1]) output.WriteLine($"{lang} {r[1]} -> {ours} (Mac {r[2]}): {r[4]}");
            }
            output.WriteLine($"{lang}: agrees with Mac {mac}/{sub.Count}, with intended {intended}/{sub.Count}");
            Assert.Equal(0, falseNames);
            Assert.True(intended >= (lang == "en" ? 86 : 88));
            Assert.True(mac >= (lang == "en" ? 78 : 75));
        }
    }

    /// <summary>
    /// The Joiner's decisions on the Core port's Swift reference rows (made with the Mac's
    /// tagger), replayed with this tagger: how many first-letter decisions change.
    /// </summary>
    [Fact]
    public void SwiftReferenceJoins()
    {
        var path = Path.Combine(LanguageData.Fixtures, "..", "..", "..", "Cypher.Core.Tests", "Fixtures", "swift-reference.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, differ = 0;
        foreach (var row in doc.RootElement.GetProperty("joins").EnumerateArray())
        {
            string before = row.GetProperty("before").GetString()!, text = row.GetProperty("text").GetString()!;
            var d = Joiner.Decide(new Joiner.Context.Known(before), "a", 0, null, Joiner.Activity.None, text, keepCapitals: ["Acme"], names: Names);
            total++;
            if (d.LowercaseFirst != row.GetProperty("result").GetProperty("lower").GetBoolean())
            {
                differ++;
                output.WriteLine($"differs: {JsonSerializer.Serialize(before)} + {JsonSerializer.Serialize(text)}");
            }
        }
        output.WriteLine($"joins: {differ} of {total} first-letter decisions differ from the Mac");
        Assert.True(differ <= total / 100);
    }
}
