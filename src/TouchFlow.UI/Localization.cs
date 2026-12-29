using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Markup;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TouchFlow.UI;

/// <summary>
/// English text is the key. Other languages are JSON files in Languages\; add one there and list it in
/// <see cref="Available"/>. Missing entries show in English.
/// </summary>
public sealed class L : ObservableObject, IValueConverter
{
    public static L Instance { get; } = new();
    public static (string Code, string Name)[] Available { get; } = [("en", "English"), ("es", "Español")];

    private Dictionary<string, string> _strings = [];
    private string _language = "en";

    public int Version { get; private set; }

    public string Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            _language = value;
            _strings = Load(value);
            Version++;
            OnPropertyChanged(nameof(Version));
        }
    }

    private static Dictionary<string, string> Load(string code)
    {
        using var s = typeof(L).Assembly.GetManifestResourceStream($"TouchFlow.UI.Languages.{code}.json");
        if (s is null) return [];
        using var r = new StreamReader(s);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(r.ReadToEnd()) ?? [];
    }

    public static string T(string english) => Instance._strings.GetValueOrDefault(english, english);

    public object Convert(object value, Type t, object parameter, CultureInfo c) => T((string)parameter);
    public object ConvertBack(object value, Type t, object parameter, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Translated text that follows the language setting: Text="{ui:T 'Swipe distance'}".</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class T(string text) : MarkupExtension
{
    [ConstructorArgument("text")] public string Text { get; set; } = text;
    public override object ProvideValue(IServiceProvider sp) =>
        new Binding(nameof(L.Version)) { Source = L.Instance, Converter = L.Instance, ConverterParameter = Text, Mode = BindingMode.OneWay }.ProvideValue(sp);
}

/// <summary>Two-way binding to a stored setting; the page commits when SourceUpdated fires.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class Setting(string path) : MarkupExtension
{
    [ConstructorArgument("path")] public string Path { get; set; } = path;
    public override object ProvideValue(IServiceProvider sp) =>
        new Binding(Path)
        {
            Source = AppHost.Current.Settings, Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, NotifyOnSourceUpdated = true
        }.ProvideValue(sp);
}
