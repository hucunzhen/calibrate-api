using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using FormsScreen = System.Windows.Forms.Screen;

namespace CalibOperatorCLI_Example
{
    /// <summary>
    /// 将弹窗限制在所属显示器工作区内。
    /// 只缩小超出部分；大屏用软上限，避免 Max 拉满后控件区跟着胀、挤占内容。
    /// </summary>
    public static class DialogWindowFit
    {
        const double MarginDip = 12;
        /// <summary>大屏上弹窗默认不超过该逻辑像素（再与工作区取较小）。</summary>
        const double SoftMaxWidthDip = 1100;
        const double SoftMaxHeightDip = 800;
        static bool _registered;

        public static void EnsureRegistered()
        {
            if (_registered)
                return;
            _registered = true;
            EventManager.RegisterClassHandler(
                typeof(Window),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnWindowLoaded));
        }

        static void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Window window)
                Clamp(window);
        }

        /// <summary>在 Show/ShowDialog 前也可手动调用，尽早限制 MaxWidth/MaxHeight。</summary>
        public static void Clamp(Window window)
        {
            if (window == null)
                return;
            // 主窗口留给布局自己分配；最大化时也不动
            if (window is MainWindow || window.WindowState == WindowState.Maximized)
                return;

            Rect wa = GetWorkingAreaDip(window);
            if (wa.Width < 80 || wa.Height < 80)
                return;

            double workW = Math.Max(160, wa.Width - MarginDip * 2);
            double workH = Math.Max(120, wa.Height - MarginDip * 2);
            // 大屏：软上限；小屏：跟工作区走（仍保证不超出桌面）
            double maxW = Math.Min(SoftMaxWidthDip, workW);
            double maxH = Math.Min(SoftMaxHeightDip, workH);

            // 已声明的 Max 只许收紧，不许被软上限抬高到接近全屏
            CapMax(window, maxW, maxH, workW, workH);

            double width = ResolveSize(window.Width, window.ActualWidth);
            double height = ResolveSize(window.Height, window.ActualHeight);
            if (width > workW)
                window.Width = workW;
            else if (width > maxW && width > SoftMaxWidthDip - 1)
                window.Width = maxW;

            if (height > workH)
                window.Height = workH;
            else if (height > maxH && height > SoftMaxHeightDip - 1)
                window.Height = maxH;

            ClampPosition(window, wa, Math.Min(width > 0 ? width : maxW, workW), Math.Min(height > 0 ? height : maxH, workH));
        }

        static void CapMax(Window window, double softW, double softH, double workW, double workH)
        {
            if (window.MinWidth > workW)
                window.MinWidth = workW;
            if (window.MinHeight > workH)
                window.MinHeight = workH;

            // Max：不得超过工作区；若原先无 Max / Max 过大，落到软上限（大屏不拉满）
            window.MaxWidth = ResolveCappedMax(window.MaxWidth, softW, workW);
            window.MaxHeight = ResolveCappedMax(window.MaxHeight, softH, workH);
        }

        static double ResolveCappedMax(double currentMax, double softMax, double workMax)
        {
            if (double.IsNaN(currentMax) || double.IsInfinity(currentMax) || currentMax <= 0)
                return softMax;
            // 已有 Max：不得超出工作区；若明显按「全屏」设的（>软上限），收到软上限
            double capped = Math.Min(currentMax, workMax);
            if (capped > softMax)
                return softMax;
            return capped;
        }

        static void ClampPosition(Window window, Rect wa, double width, double height)
        {
            if (width < 1)
                width = Math.Min(SoftMaxWidthDip, Math.Max(160, wa.Width - MarginDip * 2));
            if (height < 1)
                height = Math.Min(SoftMaxHeightDip, Math.Max(120, wa.Height - MarginDip * 2));

            double left = window.Left;
            double top = window.Top;
            if (double.IsNaN(left) || double.IsInfinity(left))
                left = wa.Left + (wa.Width - width) * 0.5;
            if (double.IsNaN(top) || double.IsInfinity(top))
                top = wa.Top + (wa.Height - height) * 0.5;

            if (left + width > wa.Right - MarginDip)
                left = wa.Right - MarginDip - width;
            if (top + height > wa.Bottom - MarginDip)
                top = wa.Bottom - MarginDip - height;
            if (left < wa.Left + MarginDip)
                left = wa.Left + MarginDip;
            if (top < wa.Top + MarginDip)
                top = wa.Top + MarginDip;

            window.Left = left;
            window.Top = top;
        }

        static double ResolveSize(double explicitSize, double actualSize)
        {
            if (!double.IsNaN(explicitSize) && !double.IsInfinity(explicitSize) && explicitSize > 0)
                return explicitSize;
            if (!double.IsNaN(actualSize) && actualSize > 0)
                return actualSize;
            return 0;
        }

        static Rect GetWorkingAreaDip(Window window)
        {
            IntPtr hwnd = IntPtr.Zero;
            try
            {
                hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero && window.Owner != null)
                    hwnd = new WindowInteropHelper(window.Owner).Handle;
            }
            catch
            {
                /* ignore */
            }

            FormsScreen screen = hwnd != IntPtr.Zero
                ? FormsScreen.FromHandle(hwnd)
                : FormsScreen.FromPoint(System.Windows.Forms.Control.MousePosition);

            var px = screen.WorkingArea;
            double scaleX = 1;
            double scaleY = 1;
            try
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(window);
                if (dpi.DpiScaleX > 0.1)
                    scaleX = dpi.DpiScaleX;
                if (dpi.DpiScaleY > 0.1)
                    scaleY = dpi.DpiScaleY;
            }
            catch
            {
                var source = PresentationSource.FromVisual(window);
                if (source?.CompositionTarget != null)
                {
                    Matrix m = source.CompositionTarget.TransformFromDevice;
                    scaleX = m.M11 != 0 ? 1.0 / m.M11 : 1;
                    scaleY = m.M22 != 0 ? 1.0 / m.M22 : 1;
                }
            }

            return new Rect(
                px.Left / scaleX,
                px.Top / scaleY,
                px.Width / scaleX,
                px.Height / scaleY);
        }
    }
}
