using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Krypt.Controls;

public sealed partial class SettingsRow : ContentControl
{
    private const double StackWidth = 560;

    private FontIcon? _icon;
    private TextBlock? _title;
    private TextBlock? _description;
    private ContentPresenter? _slot;

    public SettingsRow()
    {
        DefaultStyleKey = typeof(SettingsRow);
        SizeChanged += (_, _) => Arrange();
    }

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(string), typeof(SettingsRow),
            new PropertyMetadata("", OnChanged));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingsRow),
            new PropertyMetadata("", OnChanged));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingsRow),
            new PropertyMetadata("", OnChanged));

    public static readonly DependencyProperty BodyProperty =
        DependencyProperty.Register(nameof(Body), typeof(object), typeof(SettingsRow),
            new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty IconForegroundProperty =
        DependencyProperty.Register(nameof(IconForeground), typeof(Brush), typeof(SettingsRow),
            new PropertyMetadata(null, OnChanged));

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public object? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public Brush? IconForeground
    {
        get => (Brush?)GetValue(IconForegroundProperty);
        set => SetValue(IconForegroundProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _icon = GetTemplateChild("IconHost") as FontIcon;
        _title = GetTemplateChild("TitleText") as TextBlock;
        _description = GetTemplateChild("DescText") as TextBlock;
        _slot = GetTemplateChild("Slot") as ContentPresenter;

        Apply();
        Arrange();
    }

    private void Arrange()
    {
        if (_slot == null)
        {
            return;
        }

        bool stacked = ActualWidth > 0 && ActualWidth < StackWidth;

        if (stacked)
        {
            Grid.SetRow(_slot, 1);
            Grid.SetColumn(_slot, 0);
            Grid.SetColumnSpan(_slot, 2);
            _slot.HorizontalAlignment = HorizontalAlignment.Left;
            _slot.Margin = new Thickness(0, 12, 0, 0);
        }
        else
        {
            Grid.SetRow(_slot, 0);
            Grid.SetColumn(_slot, 1);
            Grid.SetColumnSpan(_slot, 1);
            _slot.HorizontalAlignment = HorizontalAlignment.Right;
            _slot.Margin = new Thickness(16, 0, 0, 0);
        }
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SettingsRow)d).Apply();

    private void Apply()
    {
        if (_icon != null)
        {
            _icon.Glyph = Icon;
            _icon.Visibility = string.IsNullOrEmpty(Icon) ? Visibility.Collapsed : Visibility.Visible;
            if (IconForeground != null)
            {
                _icon.Foreground = IconForeground;
            }
        }

        if (_title != null)
        {
            _title.Text = Title;
            _title.Visibility = string.IsNullOrEmpty(Title) ? Visibility.Collapsed : Visibility.Visible;
        }

        if (_description != null)
        {
            _description.Text = Description;
            _description.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
