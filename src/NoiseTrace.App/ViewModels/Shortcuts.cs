using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using NoiseTrace.App.Localization;

namespace NoiseTrace.App.ViewModels;

public sealed class ShortcutInfo : ObservableObject
{
    private readonly string _textKey;

    internal ShortcutInfo(string textKey, string keys)
    {
        _textKey = textKey;
        Keys = keys;
        Loc.Current.LanguageChanged += () => OnPropertyChanged(nameof(Text));
    }

    public string Text => Loc.T(_textKey);
    public string Keys { get; }
}

/// <summary>Keyboard shortcuts of the whole app. Pages add theirs; the help overlay and the settings page list them.</summary>
public sealed class ShortcutRegistry
{
    private readonly Dictionary<(Key, KeyModifiers), Func<bool>> _actions = [];

    public ObservableCollection<ShortcutInfo> Items { get; } = [];

    /// <summary>Registers a shortcut. The action returns false when the shortcut does not apply right now, so the key stays unhandled.
    /// A null text key registers an alias that is not listed.</summary>
    public void Add(Key key, KeyModifiers modifiers, string? textKey, string display, Func<bool> action)
    {
        _actions[(key, modifiers)] = action;
        if (textKey is not null) Items.Add(new ShortcutInfo(textKey, display));
    }

    public bool TryExecute(Key key, KeyModifiers modifiers) =>
        _actions.TryGetValue((key, modifiers), out var action) && action();
}
