using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using JoyDesk.Core;
using JoyDesk.UI.Helpers;
using WpfColor = System.Windows.Media.Color;

namespace JoyDesk;

public partial class OsdOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private static readonly SolidColorBrush AmberRing = CreateFrozenBrush(254, 243, 199);
    private static readonly SolidColorBrush AmberDot = CreateFrozenBrush(146, 64, 14);
    private static readonly SolidColorBrush AmberBorder = CreateFrozenBrush(253, 230, 138);

    private static readonly SolidColorBrush SlateRing = CreateFrozenBrush(241, 245, 249);
    private static readonly SolidColorBrush SlateDot = CreateFrozenBrush(100, 116, 139);
    private static readonly SolidColorBrush SlateBorder = CreateFrozenBrush(203, 213, 225);

    private static readonly SolidColorBrush GreenRing = CreateFrozenBrush(220, 252, 231);
    private static readonly SolidColorBrush GreenDot = CreateFrozenBrush(21, 128, 61);
    private static readonly SolidColorBrush GreenBorder = CreateFrozenBrush(134, 239, 172);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly DispatcherTimer _hideTimer;
    private int _toastGen;

    public OsdOverlayWindow()
    {
        InitializeComponent();
        Left = -10000;
        Top = -10000;
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1750) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            FadeOutAndHide();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    private Rect GetActiveCursorWorkArea()
    {
        try
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var screen = System.Windows.Forms.Screen.FromPoint(cursor);
            var wa = screen.WorkingArea;
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget is not null)
            {
                var m = src.CompositionTarget.TransformFromDevice;
                var tl = m.Transform(new System.Windows.Point(wa.Left, wa.Top));
                var br = m.Transform(new System.Windows.Point(wa.Right, wa.Bottom));
                return new Rect(tl, br);
            }
            var dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            return new Rect(wa.Left / sx, wa.Top / sy, wa.Width / sx, wa.Height / sy);
        }
        catch
        {
            return SystemParameters.WorkArea;
        }
    }

    public void ShowToast(OsdNotification note)
    {
        _toastGen++;
        bool alreadyShowing = IsVisible && Opacity > 0.5;

        TitleText.Text = note.Title;
        SubtitleText.Text = note.Subtitle;

        switch (note.AccentKind)
        {
            case "amber":
                AccentRing.Background = AmberRing;
                AccentDot.Fill = AmberDot;
                RootPill.BorderBrush = AmberBorder;
                break;
            case "slate":
                AccentRing.Background = SlateRing;
                AccentDot.Fill = SlateDot;
                RootPill.BorderBrush = SlateBorder;
                break;
            default:
                AccentRing.Background = GreenRing;
                AccentDot.Fill = GreenDot;
                RootPill.BorderBrush = GreenBorder;
                break;
        }

        _hideTimer.Stop();
        BeginAnimation(OpacityProperty, null);
        PillSlide.BeginAnimation(TranslateTransform.YProperty, null);
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        if (!IsVisible)
        {
            Opacity = 0;
            Left = -10000;
            Top = -10000;
            Show();
        }
        UpdateLayout();

        var area = GetActiveCursorWorkArea();
        Left = area.Left + (area.Width - ActualWidth) / 2.0;
        Top = area.Bottom - ActualHeight - 24;

        if (MotionHelper.ReducedMotion)
        {
            Opacity = 1.0;
            PillSlide.Y = 0;
            PillScale.ScaleX = 1.0;
            PillScale.ScaleY = 1.0;
            _hideTimer.Start();
            return;
        }

        if (alreadyShowing)
        {
            // In-place refresh with subtle scale pulse — prevents flicker on rapid consecutive toasts
            Opacity = 1.0;
            PillSlide.Y = 0;
            var pulse = new DoubleAnimationUsingKeyFrames();
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.025, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(75)), MotionHelper.CubicOut));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(165)), MotionHelper.CubicInOut));
            PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }
        else
        {
            Opacity = 0;
            PillSlide.Y = 16;
            PillScale.ScaleX = 0.94;
            PillScale.ScaleY = 0.94;

            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = MotionHelper.CubicOut });
            PillSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = MotionHelper.BackOut });
            PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = MotionHelper.CubicOut });
            PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = MotionHelper.CubicOut });
        }

        _hideTimer.Start();
    }

    private void FadeOutAndHide()
    {
        int gen = _toastGen;
        if (MotionHelper.ReducedMotion)
        {
            Opacity = 0;
            Hide();
            return;
        }

        var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = MotionHelper.QuadIn };
        fadeOut.Completed += (_, _) =>
        {
            if (_toastGen == gen && !_hideTimer.IsEnabled)
                Hide();
        };
        BeginAnimation(OpacityProperty, fadeOut);
        PillSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 10, TimeSpan.FromMilliseconds(140)) { EasingFunction = MotionHelper.QuadIn });
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.96, TimeSpan.FromMilliseconds(140)) { EasingFunction = MotionHelper.QuadIn });
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.96, TimeSpan.FromMilliseconds(140)) { EasingFunction = MotionHelper.QuadIn });
    }
}
