using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace PodTrackio.App.Ui;

/// <summary>Port of AppTheme.swift: the same six themes, tints and backdrop gradients.</summary>
public sealed record AppTheme(string Id, string Title, Color Tint, Color Top, Color Bottom, ElementTheme Appearance)
{
    private static Color C(double r, double g, double b) => Color.FromArgb(255, (byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));

    public static readonly AppTheme[] All =
    [
        new("system", "System", C(0.08, 0.48, 0.78), Colors.Transparent, Colors.Transparent, ElementTheme.Default),
        new("ocean", "Ocean", C(0.08, 0.48, 0.78), C(0.87, 0.95, 0.98), C(0.74, 0.87, 0.95), ElementTheme.Light),
        new("orchid", "Orchid", C(0.48, 0.27, 0.82), C(0.96, 0.91, 0.99), C(0.88, 0.81, 0.96), ElementTheme.Light),
        new("forest", "Forest", C(0.12, 0.52, 0.35), C(0.89, 0.96, 0.90), C(0.78, 0.90, 0.79), ElementTheme.Light),
        new("sunset", "Sunset", C(0.88, 0.30, 0.23), C(1.00, 0.93, 0.87), C(0.98, 0.82, 0.72), ElementTheme.Light),
        new("midnight", "Midnight", C(0.36, 0.43, 0.96), C(0.06, 0.07, 0.16), C(0.12, 0.15, 0.33), ElementTheme.Dark),
    ];

    public static AppTheme Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    public Brush? Backdrop => Id == "system" ? null : new LinearGradientBrush
    {
        StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1),
        GradientStops = { new GradientStop { Color = Top, Offset = 0 }, new GradientStop { Color = Bottom, Offset = 1 } },
    };

    /// Applies the tint to the accent resources WinUI controls read.
    public void ApplyAccent(ResourceDictionary resources)
    {
        resources["SystemAccentColor"] = Tint;
        foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush",
                     "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentAAFillColorDefaultBrush" })
            resources[key] = new SolidColorBrush(Tint);
    }
}

/// <summary>Small builders so views read like the SwiftUI they port.</summary>
public static class U
{
    public static Brush Tint { get; set; } = new SolidColorBrush(Color.FromArgb(255, 20, 122, 199));

    public static TextBlock Text(string text, double size = 14, bool bold = false, bool secondary = false, bool wrap = true) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        Opacity = secondary ? 0.68 : 1,
    };

    public static TextBlock Title(string text) => Text(text, 28, true);
    public static TextBlock Heading(string text) => Text(text, 19, true);
    public static TextBlock Caption(string text) => Text(text, 12, secondary: true);

    public static StackPanel V(double spacing, params UIElement?[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var c in children) if (c is not null) panel.Children.Add(c);
        return panel;
    }

    public static StackPanel H(double spacing, params UIElement?[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) if (c is not null) panel.Children.Add(c);
        return panel;
    }

    public static Border Card(UIElement child, double padding = 18) => new()
    {
        Child = child, Padding = new Thickness(padding), CornerRadius = new CornerRadius(16),
        Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
        BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"], BorderThickness = new Thickness(1),
    };

    public static Button Button(string text, Action onClick, bool primary = false, string? glyph = null)
    {
        object content = glyph is null ? text : H(8, new FontIcon { Glyph = glyph, FontSize = 14 }, new TextBlock { Text = text });
        var button = new Button { Content = content };
        if (primary) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        button.Click += (_, _) => onClick();
        return button;
    }

    public static ProgressBar Bar(double fraction) => new() { Minimum = 0, Maximum = 1, Value = Math.Clamp(fraction, 0, 1), Height = 8, CornerRadius = new CornerRadius(4) };

    public static ScrollViewer Page(UIElement content) => new()
    {
        Content = new Border { Child = content, Padding = new Thickness(28), MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Left },
        HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    public static Grid Columns(UIElement left, FrameworkElement right, double rightWidth = 380)
    {
        var grid = new Grid { ColumnSpacing = 22 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightWidth) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(left); grid.Children.Add(right);
        return grid;
    }

    public static InfoBar Info(string message, InfoBarSeverity severity = InfoBarSeverity.Informational, string? title = null) => new()
    {
        Message = message, Title = title ?? "", Severity = severity, IsOpen = true, IsClosable = true,
    };

    public static string Minutes(double seconds) => $"{(int)(seconds / 60)} min";

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}" : $"{t.Minutes}:{t.Seconds:D2}";
    }

    public static Image Thumbnail(string? url, double width = 160, double height = 90)
    {
        var image = new Image { Width = width, Height = height, Stretch = Stretch.UniformToFill };
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)) image.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(uri);
        return image;
    }

    public static Border Rounded(UIElement child, double radius = 10) => new() { Child = child, CornerRadius = new CornerRadius(radius) };

    public static async Task<bool> Confirm(XamlRoot root, string title, string message, string confirm)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = title, Content = Text(message), PrimaryButtonText = confirm, CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task Alert(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog { XamlRoot = root, Title = title, Content = Text(message), CloseButtonText = "OK" };
        await dialog.ShowAsync();
    }
}
