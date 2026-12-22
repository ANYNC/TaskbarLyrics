using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TaskbarLyrics.App;

internal partial class TraySwitchIndicator : Grid
{
    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.Register(
        nameof(IsChecked), typeof(bool), typeof(TraySwitchIndicator),
        new PropertyMetadata(false, (target, _) => ((TraySwitchIndicator)target).UpdateVisuals()));

    public TraySwitchIndicator() => InitializeComponent();

    public bool IsChecked
    {
        get => (bool)GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    private void UpdateVisuals()
    {
        var offset = IsChecked ? 12.0 : 0.0;
        var opacity = IsChecked ? 1.0 : 0.0;
        var animate = IsLoaded && IsVisible && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

        // Sample both clocks before replacing them so a rapid reversal starts where the thumb is.
        var currentOffset = ThumbOffset.X;
        var currentOpacity = CheckedTrack.Opacity;
        ThumbOffset.BeginAnimation(TranslateTransform.XProperty, null);
        CheckedTrack.BeginAnimation(OpacityProperty, null);
        ThumbOffset.X = animate ? currentOffset : offset;
        CheckedTrack.Opacity = animate ? currentOpacity : opacity;
        if (animate)
        {
            ThumbOffset.BeginAnimation(TranslateTransform.XProperty, TransitionTo(offset));
            CheckedTrack.BeginAnimation(OpacityProperty, TransitionTo(opacity));
        }
    }

    private static DoubleAnimationUsingKeyFrames TransitionTo(double value) => new()
    {
        KeyFrames =
        {
            new SplineDoubleKeyFrame(value, TimeSpan.FromMilliseconds(150), new KeySpline(0.4, 0, 0.2, 1))
        }
    };
}
