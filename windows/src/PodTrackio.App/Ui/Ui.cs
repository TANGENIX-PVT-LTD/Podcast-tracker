using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace PodTrackio.App.Ui;

/// <summary>Port of AppTheme.swift: the same six themes, tints, preview gradients and backdrops.</summary>
public sealed record AppTheme(string Id, string Title, string Detail, Color Tint, Color Accent2, Color Top, Color Bottom, ElementTheme Appearance)
{
    private static Color C(double r, double g, double b) => Color.FromArgb(255, (byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));

    /// "System" uses the blue of the PodTrackio glass icon, since Windows has no per-app accent.
    public static readonly AppTheme[] All =
    [
        new("system", "System", "Follows your Windows appearance", C(0.08, 0.48, 0.78), C(0.19, 0.72, 0.82), Colors.Transparent, Colors.Transparent, ElementTheme.Default),
        new("ocean", "Ocean", "Clear blue for focused listening", C(0.08, 0.48, 0.78), C(0.19, 0.72, 0.82), C(0.87, 0.95, 0.98), C(0.74, 0.87, 0.95), ElementTheme.Light),
        new("orchid", "Orchid", "A calm violet workspace", C(0.48, 0.27, 0.82), C(0.78, 0.35, 0.72), C(0.96, 0.91, 0.99), C(0.88, 0.81, 0.96), ElementTheme.Light),
        new("forest", "Forest", "Grounded green for steady progress", C(0.12, 0.52, 0.35), C(0.42, 0.70, 0.30), C(0.89, 0.96, 0.90), C(0.78, 0.90, 0.79), ElementTheme.Light),
        new("sunset", "Sunset", "Warm coral energy", C(0.88, 0.30, 0.23), C(0.97, 0.61, 0.18), C(1.00, 0.93, 0.87), C(0.98, 0.82, 0.72), ElementTheme.Light),
        new("midnight", "Midnight", "Deep indigo with a dark appearance", C(0.36, 0.43, 0.96), C(0.19, 0.22, 0.48), C(0.06, 0.07, 0.16), C(0.12, 0.15, 0.33), ElementTheme.Dark),
    ];

    public static AppTheme Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    /// ThemeBackdrop: the theme gradient (System keeps the Mica window material showing through).
    public Brush Backdrop => Id == "system"
        ? new SolidColorBrush(Colors.Transparent)
        : U.Gradient(Top, Bottom, diagonal: true);

    /// Applies the tint to the accent resources WinUI controls read (toggles, sliders, focus).
    public void ApplyAccent(ResourceDictionary resources)
    {
        resources["SystemAccentColor"] = Tint;
        resources["SystemAccentColorLight1"] = Play.Lighten(Tint, 0.2);
        resources["SystemAccentColorLight2"] = Play.Lighten(Tint, 0.4);
        resources["SystemAccentColorDark1"] = Play.Shade(Tint, 0.15);
        foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentAAFillColorDefaultBrush", "AccentTextFillColorPrimaryBrush",
                     "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush", "ToggleSwitchFillOn", "ProgressRingForegroundThemeBrush" })
            resources[key] = new SolidColorBrush(Tint);
        resources["AccentFillColorSecondaryBrush"] = new SolidColorBrush(Play.Lighten(Tint, 0.1));
        resources["AccentFillColorTertiaryBrush"] = new SolidColorBrush(Play.Shade(Tint, 0.1));
        resources["ToggleSwitchFillOnPointerOver"] = new SolidColorBrush(Play.Lighten(Tint, 0.1));
        resources["ToggleSwitchFillOnPressed"] = new SolidColorBrush(Play.Shade(Tint, 0.1));
    }
}

/// <summary>Port of PlayTokens.swift: one tactile vocabulary. Theme tint is the brand colour; these carry meaning.</summary>
public static class Play
{
    private static Color Hex(uint hex) => Color.FromArgb(255, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public static readonly Color Flame = Hex(0xFF9600), FlameDeep = Hex(0xFF4B00), FlameCore = Hex(0xFFD54A);
    public static readonly Color Success = Hex(0x58CC02), SuccessLip = Hex(0x46A302);
    public static readonly Color Gem = Hex(0x1CB0F6), GemLip = Hex(0x1899D6);
    public static readonly Color Gold = Hex(0xFFC800), GoldLip = Hex(0xE5A400);
    public static readonly Color Error = Hex(0xFF4B4B), ErrorLip = Hex(0xEA2B2B);
    public static readonly Color Ice = Hex(0x84D8FF), IceDeep = Hex(0x49C0F8);
    public static readonly Color Ash = Hex(0xAFAFAF), Ink = Hex(0x2B2F3A), Purple = Hex(0xCE82FF);
    public static readonly Color[] TierColors = [Hex(0xCD7F32), Hex(0xA8B4C0), Hex(0xFFC800), Hex(0x6ED8D0), Hex(0x8FB8FF)];

    public static Color Shade(Color c, double amount) => Mix(c, Colors.Black, amount);
    public static Color Lighten(Color c, double amount) => Mix(c, Colors.White, amount);
    public static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B);

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(a.A,
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
}

public enum Chunk { Primary, Secondary, Success, Danger, Gem, Flame, Gold }

/// <summary>Small builders so views read like the SwiftUI they port.</summary>
public static class U
{
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Body = new("Segoe UI Variable Text, Segoe UI");

    /// The theme tint (Play.themeTint) and whether the current appearance is dark. Set by MainWindow.ApplyTheme.
    public static Color TintColor { get; set; } = AppTheme.All[0].Tint;
    public static Brush Tint => new SolidColorBrush(TintColor);
    public static bool Dark { get; set; }

    public static Brush Solid(Color c) => new SolidColorBrush(c);
    public static Brush Gradient(Color a, Color b, bool diagonal = false) => new LinearGradientBrush
    {
        StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = diagonal ? new Windows.Foundation.Point(1, 1) : new Windows.Foundation.Point(0, 1),
        GradientStops = { new GradientStop { Color = a, Offset = 0 }, new GradientStop { Color = b, Offset = 1 } },
    };
    /// SwiftUI's `color.gradient`: a gentle top-to-bottom lift of one colour.
    public static Brush Lift(Color c) => Gradient(Play.Lighten(c, 0.12), c);

    // Chunky surfaces (ChunkyCardModifier).
    public static Color SurfaceColor => Dark ? Color.FromArgb(255, 0x1D, 0x22, 0x30) : Colors.White;
    public static Color EdgeColor => Dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(255, 0xE5, 0xE5, 0xE5);
    public static Color LipColor => Dark ? Color.FromArgb(115, 0, 0, 0) : Color.FromArgb(255, 0xE5, 0xE5, 0xE5);
    public static Color TrackColor => Dark ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0);
    /// Text never gets a null brush: WinUI draws nothing with one, it does not fall back to the theme colour.
    public static Color PrimaryText => Dark ? Color.FromArgb(255, 0xF4, 0xF6, 0xFA) : Play.Ink;
    public static Color SecondaryText => Dark ? Color.FromArgb(166, 255, 255, 255) : Color.FromArgb(255, 0x6B, 0x70, 0x7B);

    // MARK: Type

    public static TextBlock Text(string text, double size = 14, bool bold = false, bool secondary = false, bool wrap = true) => new()
    {
        Text = text, FontSize = size, FontFamily = Body, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        Foreground = Solid(secondary ? SecondaryText : PrimaryText), MaxLines = wrap ? 0 : 1,
    };

    /// Play.rounded: the heavy display face for titles, numbers and card headings.
    public static TextBlock Strong(string text, double size, Color? color = null, bool wrap = true, int maxLines = 0) => new()
    {
        Text = text, FontSize = size, FontFamily = Display, FontWeight = size >= 20 ? FontWeights.Bold : FontWeights.SemiBold,
        Foreground = Solid(color ?? PrimaryText), TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = maxLines, LineHeight = size >= 26 ? size * 1.12 : 0,
    };

    /// Uppercase tracked label ("LEVEL 3", "UP NEXT", the date line).
    public static TextBlock Eyebrow(string text, Color? color = null, double size = 12) => new()
    {
        Text = text.ToUpperInvariant(), FontSize = size, FontFamily = Display, FontWeight = FontWeights.Bold, CharacterSpacing = 80,
        Foreground = Solid(color ?? SecondaryText),
    };

    public static TextBlock Title(string text) => Strong(text, 34);
    public static TextBlock Heading(string text) => Strong(text, 20);
    public static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 12, FontFamily = Body, TextWrapping = TextWrapping.Wrap, Foreground = Solid(SecondaryText),
    };

    public static FontIcon Icon(string glyph, double size = 16, Color? color = null) => new()
    {
        Glyph = glyph, FontSize = size, Foreground = Solid(color ?? PrimaryText),
    };

    // MARK: Layout

    /// Views keep some controls (search box, lists) across rebuilds; a XAML element can have one parent,
    /// so it is taken out of the previous tree before it is placed in the new one.
    public static T Detach<T>(T element) where T : UIElement
    {
        switch (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
        {
            case Panel panel: panel.Children.Remove(element); break;
            case Border border when border.Child == element: border.Child = null; break;
            case ContentPresenter presenter when presenter.Content == element: presenter.Content = null; break;
            case ContentControl control when control.Content == element: control.Content = null; break;
        }
        if (element is FrameworkElement { Parent: ContentControl owner } && owner.Content == element) owner.Content = null;
        return element;
    }

    /// Keeps decorative overflow (the tint glows) inside the element, on screen and in screenshots.
    public static T ClipToBounds<T>(T element) where T : FrameworkElement
    {
        element.SizeChanged += (_, e) => element.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        return element;
    }

    public static StackPanel V(double spacing, params UIElement?[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var c in children) if (c is not null) panel.Children.Add(Detach(c));
        return panel;
    }

    public static StackPanel H(double spacing, params UIElement?[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) if (c is not null) { if (c is FrameworkElement f && f.VerticalAlignment == VerticalAlignment.Stretch) f.VerticalAlignment = VerticalAlignment.Center; panel.Children.Add(Detach(c)); }
        return panel;
    }

    /// A row: leading content stretches, trailing items sit at the end (SwiftUI HStack with a Spacer).
    /// A horizontal line whose last item takes the remaining width, so its text wraps instead of clipping
    /// (a horizontal StackPanel measures children with infinite width).
    public static Grid Line(double spacing, params UIElement?[] children)
    {
        var items = children.Where(c => c is not null).Cast<UIElement>().ToList();
        var grid = new Grid { ColumnSpacing = spacing };
        for (var i = 0; i < items.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == items.Count - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (items[i] is FrameworkElement f && f.VerticalAlignment == VerticalAlignment.Stretch) f.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn((FrameworkElement)items[i], i);
            grid.Children.Add(Detach(items[i]));
        }
        return grid;
    }

    public static Grid Row(UIElement leading, params UIElement?[] trailing)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Detach(leading));
        var column = 1;
        foreach (var t in trailing)
        {
            if (t is null) continue;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (t is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn((FrameworkElement)t, column++);
            grid.Children.Add(Detach(t));
        }
        if (leading is FrameworkElement l) l.VerticalAlignment = VerticalAlignment.Center;
        return grid;
    }

    public static ScrollViewer Page(UIElement content, double maxWidth = 1180) => new()
    {
        Content = new Border { Child = content, Padding = new Thickness(28, 24, 28, 36), MaxWidth = maxWidth, HorizontalAlignment = HorizontalAlignment.Left },
        HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    /// Main column plus a side column; below the width both need, the side column moves underneath.
    public static Grid Columns(UIElement left, FrameworkElement right, double rightWidth = 380)
    {
        var grid = new Grid { ColumnSpacing = 22, RowSpacing = 22 };
        var main = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var side = new ColumnDefinition { Width = new GridLength(rightWidth) };
        grid.ColumnDefinitions.Add(main);
        grid.ColumnDefinitions.Add(side);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(Detach(left)); grid.Children.Add(Detach(right));
        void Layout(double width)
        {
            var stacked = width > 0 && width < 460 + 22 + rightWidth;
            side.Width = stacked ? new GridLength(0) : new GridLength(rightWidth);
            grid.ColumnSpacing = stacked ? 0 : 22;
            Grid.SetColumn(right, stacked ? 0 : 1);
            Grid.SetRow(right, stacked ? 1 : 0);
        }
        Layout(0);
        grid.SizeChanged += (_, e) => Layout(e.NewSize.Width);
        return grid;
    }

    // MARK: Chunky surfaces

    /// ChunkyCardModifier: a solid surface with a 2px edge and a bottom lip.
    public static Grid Card(UIElement child, double padding = 16, double radius = 20, double lip = 4, Color? fill = null, Color? border = null)
    {
        var grid = new Grid();
        grid.Children.Add(new Border { Margin = new Thickness(0, lip, 0, 0), CornerRadius = new CornerRadius(radius), Background = Solid(border ?? LipColor) });
        grid.Children.Add(new Border
        {
            Margin = new Thickness(0, 0, 0, lip), CornerRadius = new CornerRadius(radius), Padding = new Thickness(padding),
            Background = Solid(fill ?? SurfaceColor), BorderBrush = Solid(border ?? EdgeColor), BorderThickness = new Thickness(2), Child = Detach(child),
        });
        return grid;
    }

    private static (Color Face, Color Lip, Color Foreground) ChunkColors(Chunk kind) => kind switch
    {
        Chunk.Secondary => (SurfaceColor, LipColor, Dark ? Microsoft.UI.Colors.White : TintColor),
        Chunk.Success => (Play.Success, Play.SuccessLip, Microsoft.UI.Colors.White),
        Chunk.Danger => (Play.Error, Play.ErrorLip, Microsoft.UI.Colors.White),
        Chunk.Gem => (Play.Gem, Play.GemLip, Microsoft.UI.Colors.White),
        Chunk.Flame => (Play.Flame, Play.FlameDeep, Microsoft.UI.Colors.White),
        Chunk.Gold => (Play.Gold, Play.GoldLip, Play.Ink),
        _ => (TintColor, Play.Shade(TintColor, 0.22), Microsoft.UI.Colors.White),
    };

    /// ChunkyButtonStyle: the face sits on a darker lip and drops onto it when pressed.
    public static Button Chunky(string text, Action onClick, Chunk kind = Chunk.Primary, bool small = true, string? glyph = null, bool fullWidth = false)
    {
        var (face, lip, foreground) = ChunkColors(kind);
        var label = new TextBlock
        {
            Text = small ? text : text.ToUpperInvariant(), FontFamily = Display, FontWeight = FontWeights.Bold, FontSize = small ? 14 : 16,
            CharacterSpacing = small ? 0 : 60, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        object content = glyph is null ? label : H(8, Icon(glyph, small ? 14 : 16), label);
        if (text.Length == 0 && glyph is not null) content = Icon(glyph, 15);
        var button = new Button
        {
            Content = content, Style = ChunkyStyles.Get(small ? 3 : 5, kind != Chunk.Secondary),
            Background = Solid(face), BorderBrush = Solid(lip), Foreground = Solid(foreground),
            BorderThickness = new Thickness(kind == Chunk.Secondary ? 2 : 0), CornerRadius = new CornerRadius(small ? 12 : 16),
            Padding = small ? new Thickness(14, 8, 14, 8) : new Thickness(20, 13, 20, 13),
            HorizontalAlignment = fullWidth ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        if (text.Length > 0) AutomationName(button, text);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// The previous builder signature, now chunky: primary uses the theme tint, others the white secondary face.
    public static Button Button(string text, Action onClick, bool primary = false, string? glyph = null) =>
        Chunky(text, onClick, primary ? Chunk.Primary : Chunk.Secondary, small: true, glyph: glyph);

    /// ChunkyTileStyle: a pressable card that sinks into its lip (episodes, quests, the streak hero).
    public static Button Tile(UIElement content, Action onClick, bool selected = false, Color? tint = null, double radius = 18, double padding = 12)
    {
        var accent = tint ?? TintColor;
        var face = selected ? (Dark ? Play.WithAlpha(accent, 0.22) : Play.Lighten(accent, 0.86)) : SurfaceColor;
        var button = new Button
        {
            Content = content, Style = ChunkyStyles.Get(4, gloss: false),
            Background = Solid(face), BorderBrush = Solid(selected ? accent : LipColor), BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(radius), Padding = new Thickness(padding),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    public static void AutomationName(DependencyObject element, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, name);

    // MARK: Progress

    /// PlayProgressBar: a rounded capsule track and fill.
    public static Grid Bar(double fraction, Color? tint = null, double height = 12)
    {
        var value = Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1);
        var grid = new Grid { Height = height, CornerRadius = new CornerRadius(height / 2), Background = Solid(TrackColor) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(value, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - value, GridUnitType.Star) });
        if (value > 0) grid.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2), Background = Solid(tint ?? Play.Success) });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(grid, $"Progress {(int)(value * 100)} percent");
        return grid;
    }

    /// PlayRing: a circular goal ring with a round-capped arc.
    public static Grid Ring(double fraction, Color tint, double size = 62, double thickness = 7, UIElement? center = null)
    {
        var value = Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1);
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Stroke = Solid(Dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(255, 0xE5, 0xE5, 0xE5)), StrokeThickness = thickness });
        var r = (size - thickness) / 2;
        var c = size / 2;
        if (value >= 0.999) grid.Children.Add(new Ellipse { Stroke = Solid(tint), StrokeThickness = thickness });
        else if (value > 0)
        {
            var angle = value * 2 * Math.PI;
            var figure = new PathFigure { StartPoint = new Windows.Foundation.Point(c, c - r), IsClosed = false };
            figure.Segments.Add(new ArcSegment
            {
                Point = new Windows.Foundation.Point(c + r * Math.Sin(angle), c - r * Math.Cos(angle)), Size = new Windows.Foundation.Size(r, r),
                SweepDirection = SweepDirection.Clockwise, IsLargeArc = angle > Math.PI,
            });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            grid.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = geometry, Stroke = Solid(tint), StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
        }
        if (center is FrameworkElement f) { f.HorizontalAlignment = HorizontalAlignment.Center; f.VerticalAlignment = VerticalAlignment.Center; grid.Children.Add(f); }
        return grid;
    }

    // MARK: Drawn symbols (the Mac draws these; Segoe has no flame, gem or league shield)

    private const string FlamePath = "M12,0 C13,6 20,9.5 20,18.5 C20,25 16.4,29.5 12,29.5 C7.6,29.5 4,25 4,18.5 C4,13.5 6.6,10.6 8.4,7.4 C9,10.4 10.1,11.9 11.4,12.6 C10.8,8 11,3.6 12,0 Z";
    private const string FlameCorePath = "M12,14.5 C13.2,17.6 16,19 16,22.8 C16,25.8 14.2,27.8 12,27.8 C9.8,27.8 8,25.8 8,22.8 C8,20.4 9.4,18.9 10.4,17.4 C10.9,18.9 11.4,19.4 12,19.6 C11.7,17.7 11.7,16 12,14.5 Z";
    private const string GemPath = "M7,2 L17,2 L22,8.5 L12,22 L2,8.5 Z";
    private const string GemFacets = "M2,8.5 L22,8.5 M7,2 L9.6,8.5 L12,22 L14.4,8.5 L17,2";
    private const string ShieldPath = "M12,0.5 L22.5,4.5 L22.5,12 C22.5,18.5 18,23 12,25.5 C6,23 1.5,18.5 1.5,12 L1.5,4.5 Z";

    private static Microsoft.UI.Xaml.Shapes.Path Shape(string data) =>
        (Microsoft.UI.Xaml.Shapes.Path)XamlReader.Load($"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}'/>");

    private static Viewbox Boxed(double width, double height, double size, params UIElement[] layers)
    {
        var canvas = new Grid { Width = width, Height = height };
        foreach (var layer in layers) canvas.Children.Add(layer);
        return new Viewbox { Width = size * width / height, Height = size, Child = canvas };
    }

    /// StreakFlame without the face: lit (orange) or ash (grey).
    public static Viewbox Flame(double size, bool lit = true)
    {
        var outer = Shape(FlamePath);
        outer.Fill = lit ? Gradient(Play.Flame, Play.FlameDeep) : Solid(Play.Ash);
        var core = Shape(FlameCorePath);
        core.Fill = lit ? Gradient(Play.FlameCore, Play.Flame) : Solid(Play.Lighten(Play.Ash, 0.4));
        return Boxed(24, 30, size, outer, core);
    }

    public static Viewbox Gem(double size)
    {
        var body = Shape(GemPath);
        body.Fill = Gradient(Play.Lighten(Play.Gem, 0.25), Play.GemLip);
        var facets = Shape(GemFacets);
        facets.Stroke = Solid(Color.FromArgb(110, 255, 255, 255)); facets.StrokeThickness = 1.2;
        return Boxed(24, 24, size, body, facets);
    }

    public static Grid Shield(double size, Color color, string glyph)
    {
        var shield = Shape(ShieldPath);
        shield.Fill = Lift(color);
        var grid = new Grid { Width = size * 24 / 26, Height = size };
        grid.Children.Add(Boxed(24, 26, size, shield));
        grid.Children.Add(new FontIcon { Glyph = glyph, FontSize = size * 0.36, Foreground = Solid(Microsoft.UI.Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, size * 0.08) });
        return grid;
    }

    /// Rounded square with a white symbol (rescue, quests, library kinds).
    public static Border Badge(string glyph, Color color, double size = 46, double radius = 14, double glyphSize = 20) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = Lift(color),
        Child = new FontIcon { Glyph = glyph, FontSize = glyphSize, Foreground = Solid(Microsoft.UI.Colors.White) },
    };

    /// PlayStatPill: symbol plus a bold number in the same colour.
    public static StackPanel Pill(UIElement symbol, string value, Color color) =>
        H(5, symbol, Strong(value, 15, color, wrap: false));

    // MARK: Messages

    public static InfoBar Info(string message, InfoBarSeverity severity = InfoBarSeverity.Informational, string? title = null) => new()
    {
        Message = message, Title = title ?? "", Severity = severity, IsOpen = true, IsClosable = true, CornerRadius = new CornerRadius(12),
    };

    /// ContentUnavailableView: a centred symbol, title, message and optional action.
    public static UIElement Empty(string glyph, string title, string message, UIElement? action = null)
    {
        var panel = V(12,
            new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(36), Background = Solid(Play.WithAlpha(TintColor, Dark ? 0.25 : 0.12)), Child = Icon(glyph, 30, TintColor), HorizontalAlignment = HorizontalAlignment.Center },
            Strong(title, 22).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            Text(message, 14, secondary: true).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; t.MaxWidth = 420; }),
            action);
        if (action is FrameworkElement f) f.HorizontalAlignment = HorizontalAlignment.Center;
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Margin = new Thickness(0, 48, 0, 48);
        return panel;
    }

    // MARK: Formatting and media

    public static string Minutes(double seconds) => $"{(int)(seconds / 60)} min";

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, double.IsFinite(seconds) ? seconds : 0));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}" : $"{t.Minutes}:{t.Seconds:D2}";
    }

    /// Episode artwork with a placeholder while it loads (or when offline).
    public static Grid Thumbnail(string? url, double width = 160, double height = 90, double radius = 12)
    {
        var grid = new Grid { Width = width, Height = height, CornerRadius = new CornerRadius(radius), Background = Solid(TrackColor) };
        grid.Children.Add(Icon("", 22, SecondaryText));
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            grid.Children.Add(new Image { Stretch = Stretch.UniformToFill, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(uri) });
        return grid;
    }

    public static Border Rounded(UIElement child, double radius = 12) => new() { Child = child, CornerRadius = new CornerRadius(radius) };

    public static Color CategoryColor(Core.Models.LearningCategory? category) =>
        category is null ? TintColor : Color.FromArgb(255, category.Rgb.R, category.Rgb.G, category.Rgb.B);

    public static async Task<bool> Confirm(XamlRoot root, string title, string message, string confirm)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = title, Content = Text(message), PrimaryButtonText = confirm, CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close, RequestedTheme = Dark ? ElementTheme.Dark : ElementTheme.Light,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task Alert(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog { XamlRoot = root, Title = title, Content = Text(message), CloseButtonText = "OK", RequestedTheme = Dark ? ElementTheme.Dark : ElementTheme.Light };
        await dialog.ShowAsync();
    }
}

/// <summary>
/// The chunky button template, built once per (depth, gloss). Background is the face, BorderBrush the
/// lip (and the 2px edge of secondary buttons); pressing drops the face onto the lip.
/// </summary>
internal static class ChunkyStyles
{
    private static readonly Dictionary<(int, bool), Style> Cache = [];

    public static Style Get(int depth, bool gloss)
    {
        if (Cache.TryGetValue((depth, gloss), out var style)) return style;
        var template = (ControlTemplate)XamlReader.Load($$"""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
              <Grid x:Name="Root" Background="Transparent">
                <VisualStateManager.VisualStateGroups>
                  <VisualStateGroup x:Name="CommonStates">
                    <VisualState x:Name="Normal"/>
                    <VisualState x:Name="PointerOver">
                      <VisualState.Setters><Setter Target="Hover.Opacity" Value="1"/></VisualState.Setters>
                    </VisualState>
                    <VisualState x:Name="Pressed">
                      <VisualState.Setters>
                        <Setter Target="Face.(UIElement.RenderTransform).(TranslateTransform.Y)" Value="{{depth}}"/>
                      </VisualState.Setters>
                    </VisualState>
                    <VisualState x:Name="Disabled">
                      <VisualState.Setters><Setter Target="Root.Opacity" Value="0.45"/></VisualState.Setters>
                    </VisualState>
                  </VisualStateGroup>
                </VisualStateManager.VisualStateGroups>
                <Border x:Name="Lip" Margin="0,{{depth}},0,0" CornerRadius="{TemplateBinding CornerRadius}" Background="{TemplateBinding BorderBrush}"/>
                <Grid x:Name="Face" Margin="0,0,0,{{depth}}">
                  <Grid.RenderTransform><TranslateTransform/></Grid.RenderTransform>
                  <Border CornerRadius="{TemplateBinding CornerRadius}" Background="{TemplateBinding Background}"
                          BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"/>
                  <Border x:Name="Gloss" Height="4" CornerRadius="2" VerticalAlignment="Top" Margin="11,5,11,0"
                          Background="#38FFFFFF" Visibility="{{(gloss ? "Visible" : "Collapsed")}}"/>
                  <Border x:Name="Hover" CornerRadius="{TemplateBinding CornerRadius}" Background="#14FFFFFF" Opacity="0"/>
                  <ContentPresenter x:Name="Content" Padding="{TemplateBinding Padding}"
                                    HorizontalContentAlignment="{TemplateBinding HorizontalContentAlignment}"
                                    VerticalContentAlignment="Center"
                                    Content="{TemplateBinding Content}" ContentTemplate="{TemplateBinding ContentTemplate}"
                                    Foreground="{TemplateBinding Foreground}" FontFamily="{TemplateBinding FontFamily}"
                                    FontSize="{TemplateBinding FontSize}" FontWeight="{TemplateBinding FontWeight}"/>
                </Grid>
              </Grid>
            </ControlTemplate>
            """);
        style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0d));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, U.Display));
        style.Setters.Add(new Setter(UIElement.UseSystemFocusVisualsProperty, true));
        Cache[(depth, gloss)] = style;
        return style;
    }
}

internal static class FluentExtensions
{
    public static T With<T>(this T value, Action<T> configure) { configure(value); return value; }
}
