using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WhereFrom.App;

public partial class MainWindow
{
    private Button[] motionButtons = [];
    private bool landingDragActive;
    private int navigationMotionRequest;
    private static bool MotionAllowed => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    private void ConfigureMotion()
    {
        motionButtons = [SelectFileButton, ChangeBatchButton, BatchSaveButton, SaveSourceButton,
            SearchSavedSourcesButton, CheckForUpdatesButton, InstallUpdateButton];

        foreach (var button in motionButtons)
        {
            button.RenderTransformOrigin = new Point(0.5, 0.5);
            button.RenderTransform = new ScaleTransform(1, 1);
            button.PreviewMouseLeftButtonDown += (_, _) =>
            {
                if (button.IsEnabled)
                    PressButton(button, pressed: true);
            };
            button.PreviewMouseLeftButtonUp += (_, _) => PressButton(button, pressed: false);
            button.LostMouseCapture += (_, _) => PressButton(button, pressed: false);
            button.MouseLeave += (_, _) => PressButton(button, pressed: false);
            button.IsEnabledChanged += (_, _) =>
            {
                if (!button.IsEnabled)
                    PressButton(button, pressed: false);
            };
            button.IsVisibleChanged += (_, _) =>
            {
                if (!button.IsVisible)
                    PressButton(button, pressed: false);
            };
        }

        PreviewDragLeave += (_, _) => SetLandingDragFeedback(false);
        DropPanel.IsVisibleChanged += (_, _) =>
        {
            if (!DropPanel.IsVisible)
                SetLandingDragFeedback(false);
        };
        Deactivated += (_, _) => SetLandingDragFeedback(false);
        SystemParameters.StaticPropertyChanged += MotionPreferenceChanged;
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= MotionPreferenceChanged;
    }

    private ContentPresenter? NavigationSurface =>
        Navigation.Template.FindName("PART_SelectedContentHost", Navigation) as ContentPresenter;

    private void AnimateSelectedTab(int direction)
    {
        var request = ++navigationMotionRequest;
        if (!IsLoaded || !MotionAllowed)
            return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (request == navigationMotionRequest && IsVisible)
                Reveal(NavigationSurface, shift: 0, initialOpacity: 0.58, milliseconds: 230,
                    horizontal: direction < 0 ? -14 : 14);
        }));
    }

    private void SetLandingDragFeedback(bool active)
    {
        if (active == landingDragActive)
            return;
        landingDragActive = active;
        if (FindName("DropTargetHighlight") is not FrameworkElement highlight)
            return;

        var current = highlight.Opacity;
        highlight.BeginAnimation(OpacityProperty, null);
        highlight.Opacity = active ? 1 : 0;
        if (MotionAllowed && highlight.IsVisible)
            highlight.BeginAnimation(OpacityProperty, Transition(current, highlight.Opacity, active ? 100 : 125));
    }

    private static void Reveal(FrameworkElement? surface, double shift = 5, double initialOpacity = 0.77,
        int milliseconds = 150, double horizontal = 0)
    {
        if (surface is null || !surface.IsVisible || !MotionAllowed)
            return;

        // Render transforms do not change layout, focus order, or query timing.
        surface.BeginAnimation(OpacityProperty, Transition(initialOpacity, 1, milliseconds));
        if (shift == 0 && horizontal == 0)
            return;
        if (surface.RenderTransform is not TranslateTransform translation || translation.IsFrozen)
        {
            translation = new TranslateTransform();
            surface.RenderTransform = translation;
        }
        if (shift != 0)
            translation.BeginAnimation(TranslateTransform.YProperty, Transition(shift, 0, milliseconds));
        if (horizontal != 0)
            translation.BeginAnimation(TranslateTransform.XProperty, Transition(horizontal, 0, milliseconds));
    }

    private static void PressButton(Button button, bool pressed)
    {
        if (button.RenderTransform is not ScaleTransform scale)
            return;
        var currentX = scale.ScaleX;
        var currentY = scale.ScaleY;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = scale.ScaleY = pressed && MotionAllowed ? 0.98 : 1;
        if (MotionAllowed && button.IsVisible && (currentX != scale.ScaleX || currentY != scale.ScaleY))
        {
            var duration = pressed ? 70 : 110;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Transition(currentX, scale.ScaleX, duration));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Transition(currentY, scale.ScaleY, duration));
        }
    }

    private void MotionPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast)))
            return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => MotionPreferenceChanged(sender, e)));
            return;
        }
        if (MotionAllowed)
            return;
        navigationMotionRequest++;
        foreach (var surface in new[] { NavigationSurface, FindName("ResultCard") as FrameworkElement,
            FindName("BatchHeader") as FrameworkElement, FindName("DropTargetHighlight") as FrameworkElement })
        {
            surface?.BeginAnimation(OpacityProperty, null);
            if (surface?.RenderTransform is TranslateTransform translation && !translation.IsFrozen)
            {
                translation.BeginAnimation(TranslateTransform.YProperty, null);
                translation.BeginAnimation(TranslateTransform.XProperty, null);
            }
        }
        foreach (var button in motionButtons)
            PressButton(button, pressed: false);
    }

    private static DoubleAnimation Transition(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
}
