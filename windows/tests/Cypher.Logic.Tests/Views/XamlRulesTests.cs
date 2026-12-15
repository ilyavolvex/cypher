using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Cypher.Logic.Views;

namespace Cypher.Logic.Tests.Views;

// The WPF views cannot run on this Mac, so their XAML is checked as text against the rules of
// the window work order:
// - no literal colour, size, weight, font or duration: every one comes from WindowMetrics
//   through Res or x:Static (0 is allowed, as is 1 for an opacity, and grid indices)
// - every {Binding} path exists on the view model the element sees (reflection over Logic)
// - an ItemsSource's element type fits the DataType of its item template
// - every interactive control has AutomationProperties.Name
// - no stock control type is used without the app's style (implicit in Theme.xaml or explicit)
// - every window and pane merges Theme.xaml; no long dashes anywhere in the views
public class XamlRulesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace D = "http://schemas.microsoft.com/expression/blend/2008";
    private static readonly Assembly Logic = typeof(SettingsViewModel).Assembly;

    private static readonly string ViewsFolder = FindViews();

    /// <summary>The views beside this source file's repository (the build output may live elsewhere).</summary>
    private static string FindViews([CallerFilePath] string here = "")
    {
        var candidate = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Cypher.Win", "Views"));
        return Directory.Exists(candidate) ? candidate : throw new DirectoryNotFoundException(candidate);
    }

    public static IEnumerable<object[]> Files() =>
        Directory.GetFiles(FindViews(), "*.xaml").Select(f => new object[] { Path.GetFileName(f) });

    private static XDocument Load(string name) => XDocument.Load(Path.Combine(ViewsFolder, name), LoadOptions.SetLineInfo);

    private static string Where(XObject o) => o is IXmlLineInfo info ? $"line {info.LineNumber}" : "";

    [Fact]
    public void EveryViewFileIsFound()
    {
        var names = Files().Select(f => (string)f[0]).ToHashSet();
        Assert.Superset(new HashSet<string> { "Theme.xaml", "SettingsWindow.xaml", "SetupWindow.xaml", "GeneralPane.xaml", "DictionaryPane.xaml", "HistoryPane.xaml" }, names);
    }

    // Literals

    private static readonly Regex Number = new(@"^-?\d+(\.\d+)?(\s*,\s*-?\d+(\.\d+)?)*$");
    private static readonly Regex HexColour = new(@"^#[0-9A-Fa-f]{3,8}$");
    private static readonly Regex TimeSpanLiteral = new(@"^\d+:\d+:\d");
    private static readonly HashSet<string> ColourNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Transparent", "White", "Black", "Gray", "Grey", "DarkGray", "LightGray", "Silver", "DimGray", "Red", "Green", "Blue",
        "Yellow", "Orange", "Purple", "WhiteSmoke", "Gainsboro", "SteelBlue", "DodgerBlue", "CornflowerBlue", "RoyalBlue", "Navy",
    };
    private static readonly HashSet<string> TypographyProperties = ["FontWeight", "FontFamily", "FontStretch", "FontSize", "FontStyle"];
    private static readonly HashSet<string> GridIndices = ["Grid.Column", "Grid.Row", "Grid.ColumnSpan", "Grid.RowSpan"];

    [Theory]
    [MemberData(nameof(Files))]
    public void NoLiteralColourSizeOrTiming(string file)
    {
        var problems = new List<string>();
        foreach (var element in Load(file).Descendants())
        {
            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration || attribute.Name.Namespace == X || attribute.Name.Namespace == D) continue;
                string name = attribute.Name.LocalName, value = attribute.Value.Trim();
                if (value.StartsWith('{')) continue;
                // A Setter's value belongs to the property it sets.
                string property = name == "Value" && element.Name.LocalName == "Setter" ? (string?)element.Attribute("Property") ?? name : name;
                if (element.Name.LocalName == "DoubleAnimation" && name is "To" or "From") property = "Opacity";
                if (GridIndices.Contains(name)) continue;
                bool problem =
                    HexColour.IsMatch(value) || ColourNames.Contains(value) ||
                    TimeSpanLiteral.IsMatch(value) ||
                    TypographyProperties.Contains(property) ||
                    (Number.IsMatch(value) && value != "0" && !(value == "1" && property.EndsWith("Opacity", StringComparison.Ordinal)));
                // Data comparisons in triggers ("True") and plain words are fine; only the above are look.
                if (problem && !(element.Name.LocalName is "DataTrigger" or "Condition" && name == "Value" && !HexColour.IsMatch(value)))
                    problems.Add($"{Where(attribute)}: {element.Name.LocalName} {name}=\"{value}\"");
            }
        }
        Assert.True(problems.Count == 0, file + ":\n" + string.Join("\n", problems));
    }

    // Bindings

    private sealed record Binding(string? Path, string? RelativeAncestor, bool ElementName, XObject At);

    /// <summary>Reads <c>{Binding Path, Name=Value, ...}</c>; nested braces (converters) are skipped over.</summary>
    private static Binding? ParseBinding(string text, XObject at)
    {
        text = text.Trim();
        if (!text.StartsWith("{Binding", StringComparison.Ordinal)) return null;
        var body = text["{Binding".Length..^1];
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] == '{') depth++;
            else if (body[i] == '}') depth--;
            else if (body[i] == ',' && depth == 0) { parts.Add(body[start..i].Trim()); start = i + 1; }
        }
        parts.Add(body[start..].Trim());
        string? path = null, ancestor = null;
        bool elementName = false;
        foreach (var part in parts.Where(p => p.Length > 0))
        {
            int eq = part.IndexOf('=');
            if (eq < 0) { path = part; continue; }
            var key = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            if (key == "Path") path = value;
            else if (key == "ElementName" || key == "Source") elementName = true;
            else if (key == "RelativeSource")
            {
                var m = Regex.Match(value, @"AncestorType=(?:\w+:)?(\w+)");
                ancestor = m.Success ? m.Groups[1].Value : "Self";
            }
        }
        return new Binding(path, ancestor, elementName, at);
    }

    private static Type? LogicType(string? reference)
    {
        if (reference is null) return null;
        var m = Regex.Match(reference, @"m:(\w+)");
        return m.Success ? Logic.GetType("Cypher.Logic.Views." + m.Groups[1].Value) : null;
    }

    /// <summary>The type a dotted path ends on, or null when a step does not exist.</summary>
    private static Type? Resolve(Type type, string path)
    {
        Type? current = type;
        foreach (var step in path.Split('.'))
        {
            var property = current!.GetProperty(step, BindingFlags.Public | BindingFlags.Instance)
                           ?? current.GetInterfaces().Select(i => i.GetProperty(step)).FirstOrDefault(p => p is not null);
            if (property is null) return null;
            current = property.PropertyType;
        }
        return current;
    }

    private static Type? ElementType(Type collection) =>
        collection.GetInterfaces().Append(collection)
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

    /// <summary>The view model behind each file's root, and behind the window that hosts it.</summary>
    private static (Type? Root, Type? Window) Contexts(XDocument doc, string file)
    {
        var root = LogicType((string?)doc.Root!.Attribute(D + "DataContext"));
        // The panes live in the Settings window.
        var window = doc.Root.Name.LocalName == "Window" ? root : file == "Theme.xaml" ? null : typeof(SettingsViewModel);
        return (root, window);
    }

    private static Dictionary<string, Type?> KeyedTemplates(XDocument doc)
    {
        var theme = Load("Theme.xaml");
        return doc.Descendants().Concat(theme.Descendants())
            .Where(e => e.Name.LocalName == "DataTemplate" && e.Attribute(X + "Key") is not null)
            .GroupBy(e => (string)e.Attribute(X + "Key")!)
            .ToDictionary(g => g.Key, g => LogicType((string?)g.First().Attribute("DataType")));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void EveryBindingPathExists(string file)
    {
        var doc = Load(file);
        var (root, window) = Contexts(doc, file);
        var keyed = KeyedTemplates(doc);
        var problems = new List<string>();
        int checkedCount = 0;

        // The view model each enclosing element type sees, nearest first, for RelativeSource AncestorType.
        var ancestors = new Dictionary<string, Type?>();

        void Check(Binding binding, Type? context)
        {
            if (binding.ElementName || string.IsNullOrEmpty(binding.Path) || binding.Path == ".") return;
            Type? target = context;
            string path = binding.Path;
            if (binding.RelativeAncestor is { } ancestor)
            {
                // DataContext.X through the window or the pane: the view model there. Anything else
                // reads a control's own property (a button's Foreground), which XAML compiles.
                if (!path.StartsWith("DataContext.", StringComparison.Ordinal)) return;
                path = path["DataContext.".Length..];
                target = ancestors.TryGetValue(ancestor, out var seen) ? seen : ancestor == "Window" ? window : null;
                if (target is null) { problems.Add($"{Where(binding.At)}: no view model for {ancestor}"); return; }
            }
            if (target is null)
            {
                // Theme.xaml's templates bind to whatever they are given; the views must know.
                if (file != "Theme.xaml") problems.Add($"{Where(binding.At)}: {path} has no known view model here");
                return;
            }
            checkedCount++;
            if (Resolve(target, path) is null) problems.Add($"{Where(binding.At)}: {target.Name} has no {path}");
        }

        void Visit(XElement element, Type? context)
        {
            if (element.Name.LocalName == "DataTemplate")
                context = LogicType((string?)element.Attribute("DataType"));
            // DataContext="{Binding X}" is read in the outer context and sets the inner one.
            if (element.Attribute("DataContext") is { } dc && ParseBinding(dc.Value, dc) is { } dcBinding)
            {
                Check(dcBinding, context);
                context = context is null || dcBinding.Path is null ? null : Resolve(context, dcBinding.Path);
            }
            foreach (var attribute in element.Attributes().Where(a => a.Name.LocalName != "DataContext"))
            {
                // Every {Binding ...} in the value, nested ones (a trigger's Binding) included.
                if (ParseBinding(attribute.Value, attribute) is { } binding) Check(binding, context);
            }
            if (element.Name.LocalName == "Binding") Check(new Binding((string?)element.Attribute("Path"), null, element.Attribute("ElementName") is not null, element), context);

            // Items: the element type of ItemsSource must fit the item template.
            if (context is not null && element.Attribute("ItemsSource") is { } source && ParseBinding(source.Value, source) is { Path: { } sourcePath })
            {
                var item = Resolve(context, sourcePath) is { } collection ? ElementType(collection) : null;
                Type? templateType = null;
                if (element.Attribute("ItemTemplate") is { } it && Regex.Match(it.Value, @"StaticResource (\w+)") is { Success: true } key)
                    templateType = keyed.GetValueOrDefault(key.Groups[1].Value);
                else if (element.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".ItemTemplate", StringComparison.Ordinal)) is { } inline)
                    templateType = LogicType((string?)inline.Elements().First().Attribute("DataType"));
                if (templateType is not null && item is not null && !templateType.IsAssignableFrom(item))
                    problems.Add($"{Where(element)}: items are {item.Name}, template wants {templateType.Name}");
            }

            string own = element.Name.LocalName;
            bool had = ancestors.TryGetValue(own, out var outer);
            ancestors[own] = context;
            foreach (var child in element.Elements()) Visit(child, context);
            if (had) ancestors[own] = outer; else ancestors.Remove(own);
        }

        Visit(doc.Root!, root);
        Assert.True(problems.Count == 0, file + ":\n" + string.Join("\n", problems));
        if (file != "Theme.xaml") Assert.True(checkedCount > 0, file + ": no binding was checked");
    }

    // Accessibility and styles

    private static readonly HashSet<string> Interactive = ["Button", "TextBox", "ToggleButton", "CheckBox", "RadioButton", "MenuItem", "ComboBox", "ListBox", "Slider", "ScrollBar"];

    [Theory]
    [MemberData(nameof(Files))]
    public void InteractiveControlsHaveNames(string file)
    {
        var problems = new List<string>();
        foreach (var element in Load(file).Descendants())
        {
            string name = element.Name.LocalName;
            bool focusable = (string?)element.Attribute("Focusable") == "True";
            if (!Interactive.Contains(name) && !focusable) continue;
            // Parts inside a control template are the control's own pieces (a field's scroller).
            if (element.Ancestors().Any(a => a.Name.LocalName == "ControlTemplate") && name != "ScrollBar") continue;
            if (element.Attribute("AutomationProperties.Name") is null) problems.Add($"{Where(element)}: {name} without AutomationProperties.Name");
        }
        Assert.True(problems.Count == 0, file + ":\n" + string.Join("\n", problems));
    }

    /// <summary>Stock WPF controls that draw their own (blue, light) look unless restyled.</summary>
    private static readonly HashSet<string> Stock =
    [
        "Button", "ToggleButton", "RepeatButton", "TextBox", "PasswordBox", "RichTextBox", "ComboBox", "ListBox", "ListView",
        "CheckBox", "RadioButton", "Slider", "ProgressBar", "ScrollViewer", "ScrollBar", "ContextMenu", "MenuItem", "Menu",
        "Separator", "ToolTip", "Expander", "TabControl", "Thumb", "GroupBox", "Label", "DataGrid", "TreeView", "ToolBar",
        "StatusBar", "Calendar", "DatePicker",
    ];

    [Theory]
    [MemberData(nameof(Files))]
    public void NoStockControlWithoutTheAppsStyle(string file)
    {
        var implicitStyles = Load("Theme.xaml").Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Attribute(X + "Key") is null)
            .Select(e => ((string)e.Attribute("TargetType")!).Split(':').Last())
            .ToHashSet();
        var problems = new List<string>();
        foreach (var element in Load(file).Descendants())
        {
            string name = element.Name.LocalName;
            if (Stock.Contains(name) && element.Attribute("Style") is null && !implicitStyles.Contains(name))
                problems.Add($"{Where(element)}: {name} has no style");
            if (element.Attribute("ToolTip") is not null && !implicitStyles.Contains("ToolTip"))
                problems.Add($"{Where(element)}: a ToolTip would use the stock look");
        }
        Assert.True(problems.Count == 0, file + ":\n" + string.Join("\n", problems));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void WindowsAndPanesMergeTheTheme(string file)
    {
        if (file == "Theme.xaml") return;
        var merged = Load(file).Descendants().Any(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute("Source") == "Theme.xaml");
        Assert.True(merged, file + " does not merge Theme.xaml");
    }

    [Fact]
    public void NoLongDashesInTheViews()
    {
        var folders = new[] { ViewsFolder, Path.Combine(ViewsFolder, "..", "..", "Cypher.Logic", "Views") };
        var offenders = folders.SelectMany(f => Directory.GetFiles(f))
            .Where(f => f.EndsWith(".xaml") || f.EndsWith(".cs"))
            .Where(f => File.ReadAllText(f).IndexOfAny(['–', '—']) >= 0)
            .Select(Path.GetFileName);
        Assert.Empty(offenders);
    }

    [Fact]
    public void TheRulesCatchWhatTheyAreFor()
    {
        // The literal check sees a stray size, and the binding parser reads paths past converters.
        Assert.Matches(Number, "12");
        Assert.Matches(Number, "0,4,0,0");
        var binding = ParseBinding("{Binding Recorder.Keycaps, Converter={x:Static v:Upper.Instance}, Mode=OneWay}", new XText(""));
        Assert.Equal("Recorder.Keycaps", binding!.Path);
        Assert.NotNull(Resolve(typeof(GeneralViewModel), "Recorder.Keycaps"));
        Assert.Null(Resolve(typeof(GeneralViewModel), "Recorder.NoSuchThing"));
        Assert.Equal(typeof(HistoryRow), ElementType(typeof(IReadOnlyList<HistoryRow>)));
    }
}
