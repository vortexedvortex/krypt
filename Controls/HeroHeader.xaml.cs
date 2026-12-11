using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Krypt.Controls;

public sealed partial class HeroHeader : UserControl
{
    public HeroHeader()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(HeroHeader),
            new PropertyMetadata("", (d, e) => ((HeroHeader)d).TitleText.Text = (string)e.NewValue));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(HeroHeader),
            new PropertyMetadata("", (d, e) => ((HeroHeader)d).SubText.Text = (string)e.NewValue));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public object? Extra
    {
        get => ExtraSlot.Content;
        set => ExtraSlot.Content = value;
    }
}
