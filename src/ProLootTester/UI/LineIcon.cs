using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ProLootTester.UI;

/// <summary>
/// Линейный значок из набора lucide (ISC), одинаковый в Windows, Linux и macOS.
/// Цвет берётся из Foreground родителя, как у текста; толщина линии 1,5 px при любом размере.
/// </summary>
public sealed class LineIcon : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<LineIcon>();
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<LineIcon, double>(nameof(Size), 16);

    static LineIcon() => AffectsRender<LineIcon>(ForegroundProperty, SizeProperty);

    private readonly Geometry? _geometry;

    public LineIcon(string glyph, double size = 16)
    {
        _geometry = Icons.Get(glyph);
        Size = size;
        Width = size;
        Height = size;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (_geometry == null || Foreground == null) return;
        double k = Size / 24.0;
        var pen = new Pen(Foreground, 1.5 / k, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(k, k)))
            context.DrawGeometry(null, pen, _geometry);
    }
}

/// <summary>Контуры значков lucide (viewBox 24×24) по прежним кодам Segoe, чтобы страницы не менять.</summary>
public static class Icons
{
    private static readonly Dictionary<char, string> Paths = new()
    {
        ['\uE706'] = "M8 12A4 4 0 1 0 16 12A4 4 0 1 0 8 12Z M12 2 v2 M12 20 v2 M4.93 4.93 l1.41 1.41 M17.66 17.66 l1.41 1.41 M2 12 h2 M20 12 h2 M6.34 17.66 l-1.41 1.41 M19.07 4.93 l-1.41 1.41", // sun
        ['\uE70F'] = "M21.174 6.812 a1 1 0 0 0 -3.986 -3.987 L3.842 16.174 a2 2 0 0 0 -.5 .83 l-1.321 4.352 a.5 .5 0 0 0 .623 .622 l4.353 -1.32 a2 2 0 0 0 .83 -.497 Z M15 5 l4 4", // pencil
        ['\uE711'] = "M18 6 L6 18 M6 6 l12 12", // x
        ['\uE71A'] = "M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3Z", // square
        ['\uE71C'] = "M10 20 a1 1 0 0 0 .553 .895 l2 1 A1 1 0 0 0 14 21 v-7 a2 2 0 0 1 .517 -1.341 L21.74 4.67 A1 1 0 0 0 21 3 H3 a1 1 0 0 0 -.742 1.67 l7.225 7.989 A2 2 0 0 1 10 14 Z", // funnel
        ['\uE720'] = "M12 19 v3 M19 10 v2 a7 7 0 0 1 -14 0 v-2 M12 2H12A3 3 0 0 1 15 5V12A3 3 0 0 1 12 15H12A3 3 0 0 1 9 12V5A3 3 0 0 1 12 2Z", // mic
        ['\uE722'] = "M13.997 4 a2 2 0 0 1 1.76 1.05 l.486 .9 A2 2 0 0 0 18.003 7 H20 a2 2 0 0 1 2 2 v9 a2 2 0 0 1 -2 2 H4 a2 2 0 0 1 -2 -2 V9 a2 2 0 0 1 2 -2 h1.997 a2 2 0 0 0 1.759 -1.048 l.489 -.904 A2 2 0 0 1 10.004 4 Z M9 13A3 3 0 1 0 15 13A3 3 0 1 0 9 13Z", // camera
        ['\uE724'] = "M10.03 15.76 a3 3 0 0 0 -1.8 -1.8 l-5.71 -2.08 a1 1 0 0 1 .1 -1.8 l17 -7 a1 1 0 0 1 1.3 1.3 l-7 17 a1 1 0 0 1 -1.86 -.04 Z M20.7 3.3 L9.34 14.66", // send
        ['\uE72C'] = "M3 12 a9 9 0 0 1 9 -9 a9.75 9.75 0 0 1 6.74 2.74 L21 8 M21 3 v5 h-5 M21 12 a9 9 0 0 1 -9 9 a9.75 9.75 0 0 1 -6.74 -2.74 L3 16 M8 16 H3 v5", // refresh-cw
        ['\uE734'] = "M11.525 2.295 a.53 .53 0 0 1 .95 0 l2.31 4.679 a2.12 2.12 0 0 0 1.595 1.16 l5.166 .756 a.53 .53 0 0 1 .294 .904 l-3.736 3.638 a2.12 2.12 0 0 0 -.611 1.878 l.882 5.14 a.53 .53 0 0 1 -.771 .56 l-4.618 -2.428 a2.12 2.12 0 0 0 -1.973 0 L6.396 21.01 a.53 .53 0 0 1 -.77 -.56 l.881 -5.139 a2.12 2.12 0 0 0 -.611 -1.879 L2.16 9.795 a.53 .53 0 0 1 .294 -.906 l5.165 -.755 a2.12 2.12 0 0 0 1.597 -1.16 Z", // star
        ['\uE73E'] = "M20 6 L9 17 l-5 -5", // check
        ['\uE74D'] = "M10 11 v6 M14 11 v6 M19 6 v14 a2 2 0 0 1 -2 2 H7 a2 2 0 0 1 -2 -2 V6 M3 6 h18 M8 6 V4 a2 2 0 0 1 2 -2 h4 a2 2 0 0 1 2 2 v2", // trash-2
        ['\uE74E'] = "M15.2 3 a2 2 0 0 1 1.4 .6 l3.8 3.8 a2 2 0 0 1 .6 1.4 V19 a2 2 0 0 1 -2 2 H5 a2 2 0 0 1 -2 -2 V5 a2 2 0 0 1 2 -2 Z M17 21 v-7 a1 1 0 0 0 -1 -1 H8 a1 1 0 0 0 -1 1 v7 M7 3 v4 a1 1 0 0 0 1 1 h7", // save
        ['\uE765'] = "M10 8 h.01 M12 12 h.01 M14 8 h.01 M16 12 h.01 M18 8 h.01 M6 8 h.01 M7 16 h10 M8 12 h.01 M4 4H20A2 2 0 0 1 22 6V18A2 2 0 0 1 20 20H4A2 2 0 0 1 2 18V6A2 2 0 0 1 4 4Z", // keyboard
        ['\uE767'] = "M11 4.702 a.705 .705 0 0 0 -1.203 -.498 L6.413 7.587 A1.4 1.4 0 0 1 5.416 8 H3 a1 1 0 0 0 -1 1 v6 a1 1 0 0 0 1 1 h2.416 a1.4 1.4 0 0 1 .997 .413 l3.383 3.384 A.705 .705 0 0 0 11 19.298 Z M16 9 a5 5 0 0 1 0 6 M19.364 18.364 a9 9 0 0 0 0 -12.728", // volume-2
        ['\uE768'] = "M5 5 a2 2 0 0 1 3.008 -1.728 l11.997 6.998 a2 2 0 0 1 .003 3.458 l-12 7 A2 2 0 0 1 5 19 Z", // play
        ['\uE76B'] = "M15 18 l-6 -6 l6 -6", // chevron-left
        ['\uE76C'] = "M9 18 l6 -6 l-6 -6", // chevron-right
        ['\uE770'] = "M18 5 a2 2 0 0 1 2 2 v8.526 a2 2 0 0 0 .212 .897 l1.068 2.127 a1 1 0 0 1 -.9 1.45 H3.62 a1 1 0 0 1 -.9 -1.45 l1.068 -2.127 A2 2 0 0 0 4 15.526 V7 a2 2 0 0 1 2 -2 Z M20.054 15.987 H3.946", // laptop
        ['\uE774'] = "M2 12A10 10 0 1 0 22 12A10 10 0 1 0 2 12Z M12 2 a14.5 14.5 0 0 0 0 20 a14.5 14.5 0 0 0 0 -20 M2 12 h20", // globe
        ['\uE790'] = "M12 22 a1 1 0 0 1 0 -20 a10 9 0 0 1 10 9 a5 5 0 0 1 -5 5 h-2.25 a1.75 1.75 0 0 0 -1.4 2.8 l.3 .4 a1.75 1.75 0 0 1 -1.4 2.8 Z M13 6.5A0.5 0.5 0 1 0 14 6.5A0.5 0.5 0 1 0 13 6.5Z M17 10.5A0.5 0.5 0 1 0 18 10.5A0.5 0.5 0 1 0 17 10.5Z M6 12.5A0.5 0.5 0 1 0 7 12.5A0.5 0.5 0 1 0 6 12.5Z M8 7.5A0.5 0.5 0 1 0 9 7.5A0.5 0.5 0 1 0 8 7.5Z", // palette
        ['\uE7BA'] = "M21.73 18 l-8 -14 a2 2 0 0 0 -3.48 0 l-8 14 A2 2 0 0 0 4 21 h16 a2 2 0 0 0 1.73 -3 M12 9 v4 M12 17 h.01", // triangle-alert
        ['\uE7C0'] = "M21.3 15.3 a2.4 2.4 0 0 1 0 3.4 l-2.6 2.6 a2.4 2.4 0 0 1 -3.4 0 L2.7 8.7 a2.41 2.41 0 0 1 0 -3.4 l2.6 -2.6 a2.41 2.41 0 0 1 3.4 0 Z M14.5 12.5 l2 -2 M11.5 9.5 l2 -2 M8.5 6.5 l2 -2 M17.5 15.5 l2 -2", // ruler
        ['\uE7C8'] = "M11 12A1 1 0 1 0 13 12A1 1 0 1 0 11 12Z M2 12A10 10 0 1 0 22 12A10 10 0 1 0 2 12Z", // circle-dot
        ['\uE7C9'] = "M22 14 a8 8 0 0 1 -8 8 M18 11 v-1 a2 2 0 0 0 -2 -2 a2 2 0 0 0 -2 2 M14 10 V9 a2 2 0 0 0 -2 -2 a2 2 0 0 0 -2 2 v1 M10 9.5 V4 a2 2 0 0 0 -2 -2 a2 2 0 0 0 -2 2 v10 M18 11 a2 2 0 1 1 4 0 v3 a8 8 0 0 1 -8 8 h-2 c-2.8 0 -4.5 -.86 -5.99 -2.34 l-3.6 -3.6 a2 2 0 0 1 2.83 -2.82 L7 15", // pointer
        ['\uE7EF'] = "M9.671 4.136 a2.34 2.34 0 0 1 4.659 0 a2.34 2.34 0 0 0 3.319 1.915 a2.34 2.34 0 0 1 2.33 4.033 a2.34 2.34 0 0 0 0 3.831 a2.34 2.34 0 0 1 -2.33 4.033 a2.34 2.34 0 0 0 -3.319 1.915 a2.34 2.34 0 0 1 -4.659 0 a2.34 2.34 0 0 0 -3.32 -1.915 a2.34 2.34 0 0 1 -2.33 -4.033 a2.34 2.34 0 0 0 0 -3.831 A2.34 2.34 0 0 1 6.35 6.051 a2.34 2.34 0 0 0 3.319 -1.915 M9 12A3 3 0 1 0 15 12A3 3 0 1 0 9 12Z", // settings
        ['\uE7F4'] = "M4 3H20A2 2 0 0 1 22 5V15A2 2 0 0 1 20 17H4A2 2 0 0 1 2 15V5A2 2 0 0 1 4 3Z M8 21L16 21 M12 17L12 21", // monitor
        ['\uE7F6'] = "M3 14 h3 a2 2 0 0 1 2 2 v3 a2 2 0 0 1 -2 2 H5 a2 2 0 0 1 -2 -2 v-7 a9 9 0 0 1 18 0 v7 a2 2 0 0 1 -2 2 h-1 a2 2 0 0 1 -2 -2 v-3 a2 2 0 0 1 2 -2 h3", // headphones
        ['\uE7F8'] = "M18 5 a2 2 0 0 1 2 2 v8.526 a2 2 0 0 0 .212 .897 l1.068 2.127 a1 1 0 0 1 -.9 1.45 H3.62 a1 1 0 0 1 -.9 -1.45 l1.068 -2.127 A2 2 0 0 0 4 15.526 V7 a2 2 0 0 1 2 -2 Z M20.054 15.987 H3.946", // laptop
        ['\uE7FC'] = "M6 11L10 11 M8 9L8 13 M15 12L15.01 12 M18 10L18.01 10 M17.32 5 H6.68 a4 4 0 0 0 -3.978 3.59 l-.017 .152 C2.604 9.416 2 14.456 2 16 a3 3 0 0 0 3 3 c1 0 1.5 -.5 2 -1 l1.414 -1.414 A2 2 0 0 1 9.828 16 h4.344 a2 2 0 0 1 1.414 .586 L17 18 c.5 .5 1 1 2 1 a3 3 0 0 0 3 -3 c0 -1.545 -.604 -6.584 -.685 -7.258 q-.01 -.075 -.017 -.151 A4 4 0 0 0 17.32 5", // gamepad-2
        ['\uE838'] = "M6 14 l1.5 -2.9 A2 2 0 0 1 9.24 10 H20 a2 2 0 0 1 1.94 2.5 l-1.54 6 a2 2 0 0 1 -1.95 1.5 H4 a2 2 0 0 1 -2 -2 V5 a2 2 0 0 1 2 -2 h3.9 a2 2 0 0 1 1.69 .9 l.81 1.2 a2 2 0 0 0 1.67 .9 H18 a2 2 0 0 1 2 2 v2", // folder-open
        ['\uE83F'] = "M22 14 v-4 M4 6H16A2 2 0 0 1 18 8V16A2 2 0 0 1 16 18H4A2 2 0 0 1 2 16V8A2 2 0 0 1 4 6Z", // battery
        ['\uE896'] = "M12 15 V3 M21 15 v4 a2 2 0 0 1 -2 2 H5 a2 2 0 0 1 -2 -2 v-4 M7 10 l5 5 l5 -5", // download
        ['\uE8A5'] = "M6 22 a2 2 0 0 1 -2 -2 V4 a2 2 0 0 1 2 -2 h8 a2.4 2.4 0 0 1 1.704 .706 l3.588 3.588 A2.4 2.4 0 0 1 20 8 v12 a2 2 0 0 1 -2 2 Z M14 2 v5 a1 1 0 0 0 1 1 h5 M10 9 H8 M16 13 H8 M16 17 H8", // file-text
        ['\uE8A7'] = "M15 3 h6 v6 M10 14 L21 3 M18 13 v6 a2 2 0 0 1 -2 2 H5 a2 2 0 0 1 -2 -2 V8 a2 2 0 0 1 2 -2 h6", // external-link
        ['\uE8BD'] = "M2.992 16.342 a2 2 0 0 1 .094 1.167 l-1.065 3.29 a1 1 0 0 0 1.236 1.168 l3.413 -.998 a2 2 0 0 1 1.099 .092 a10 10 0 1 0 -4.777 -4.719", // message-circle
        ['\uE8C8'] = "M10 8H20A2 2 0 0 1 22 10V20A2 2 0 0 1 20 22H10A2 2 0 0 1 8 20V10A2 2 0 0 1 10 8Z M4 16 c-1.1 0 -2 -.9 -2 -2 V4 c0 -1.1 .9 -2 2 -2 h10 c1.1 0 2 .9 2 2", // copy
        ['\uE916'] = "M10 2L14 2 M12 14L15 11 M4 14A8 8 0 1 0 20 14A8 8 0 1 0 4 14Z", // timer
        ['\uE945'] = "M15.914 4 a1.5 1.5 0 0 0 -2.474 -1.561 l-9 9 A1.5 1.5 0 0 0 5.5 14 h4.002 a.5 .5 0 0 1 .471 .666 L8.086 20 a1.5 1.5 0 0 0 2.475 1.56 l9 -9 A1.5 1.5 0 0 0 18.5 10 h-3.997 a.5 .5 0 0 1 -.472 -.667 Z", // zap
        ['\uE950'] = "M12 20 v2 M12 2 v2 M17 20 v2 M17 2 v2 M2 12 h2 M2 17 h2 M2 7 h2 M20 12 h2 M20 17 h2 M20 7 h2 M7 20 v2 M7 2 v2 M6 4H18A2 2 0 0 1 20 6V18A2 2 0 0 1 18 20H6A2 2 0 0 1 4 18V6A2 2 0 0 1 6 4Z M9 8H15A1 1 0 0 1 16 9V15A1 1 0 0 1 15 16H9A1 1 0 0 1 8 15V9A1 1 0 0 1 9 8Z", // cpu
        ['\uE962'] = "M12 2H12A7 7 0 0 1 19 9V15A7 7 0 0 1 12 22H12A7 7 0 0 1 5 15V9A7 7 0 0 1 12 2Z M12 6 v4", // mouse
        ['\uE9D9'] = "M22 12 h-2.48 a2 2 0 0 0 -1.93 1.46 l-2.35 8.36 a.25 .25 0 0 1 -.48 0 L9.24 2.18 a.25 .25 0 0 0 -.48 0 l-2.35 8.36 A2 2 0 0 1 4.49 12 H2", // activity
        ['\uE9F5'] = "M11 10.27 L7 3.34 M11 13.73 l-4 6.93 M12 22 v-2 M12 2 v2 M14 12 h8 M17 20.66 l-1 -1.73 M17 3.34 l-1 1.73 M2 12 h2 M20.66 17 l-1.73 -1 M20.66 7 l-1.73 1 M3.34 17 l1.73 -1 M3.34 7 l1.73 1 M10 12A2 2 0 1 0 14 12A2 2 0 1 0 10 12Z M4 12A8 8 0 1 0 20 12A8 8 0 1 0 4 12Z", // cog
        ['\uE9F9'] = "M9 2H15A1 1 0 0 1 16 3V5A1 1 0 0 1 15 6H9A1 1 0 0 1 8 5V3A1 1 0 0 1 9 2Z M16 4 h2 a2 2 0 0 1 2 2 v14 a2 2 0 0 1 -2 2 H6 a2 2 0 0 1 -2 -2 V6 a2 2 0 0 1 2 -2 h2 M12 11 h4 M12 16 h4 M8 11 h.01 M8 16 h.01", // clipboard-list
        ['\uEC4A'] = "M12 14 l4 -4 M3.34 19 a10 10 0 1 1 17.32 0", // gauge
        ['\uEDA2'] = "M10 16 h.01 M2.212 11.577 a2 2 0 0 0 -.212 .896 V18 a2 2 0 0 0 2 2 h16 a2 2 0 0 0 2 -2 v-5.527 a2 2 0 0 0 -.212 -.896 L18.55 5.11 A2 2 0 0 0 16.76 4 H7.24 a2 2 0 0 0 -1.79 1.11 Z M21.946 12.013 H2.054 M6 16 h.01", // hard-drive
        ['\uEDC6'] = "M13 21 h8 M21.174 6.812 a1 1 0 0 0 -3.986 -3.987 L3.842 16.174 a2 2 0 0 0 -.5 .83 l-1.321 4.352 a.5 .5 0 0 0 .623 .622 l4.353 -1.32 a2 2 0 0 0 .83 -.497 Z", // pen-line
        ['\uEEA1'] = "M12 12 v-2 M12 18 v-2 M16 12 v-2 M16 18 v-2 M2 11 h1.5 M20 18 v-2 M20.5 11 H22 M4 18 v-2 M8 12 v-2 M8 18 v-2 M4 6H20A2 2 0 0 1 22 8V14A2 2 0 0 1 20 16H4A2 2 0 0 1 2 14V8A2 2 0 0 1 4 6Z", // memory-stick
        ['\uEFA5'] = "M4 5H20A2 2 0 0 1 22 7V17A2 2 0 0 1 20 19H4A2 2 0 0 1 2 17V7A2 2 0 0 1 4 5Z", // rectangle-horizontal
        // Дополнительные значки (свои коды вне набора Segoe)
        ['\uF100'] = "M3 16 l4 4 l4 -4 M7 20 V4 M21 8 l-4 -4 l-4 4 M17 4 v16", // arrow-down-up
        ['\uF101'] = "M20.985 12.486 a9 9 0 1 1 -9.473 -9.472 c.405 -.022 .617 .46 .402 .803 a6 6 0 0 0 8.268 8.268 c.344 -.215 .825 -.004 .803 .401", // moon
        ['\uF102'] = "M12 2 v2 M14.837 16.385 a6 6 0 1 1 -7.223 -7.222 c.624 -.147 .97 .66 .715 1.248 a4 4 0 0 0 5.26 5.259 c.589 -.255 1.396 .09 1.248 .715 M16 12 a4 4 0 0 0 -4 -4 M19 5 l-1.256 1.256 M20 12 h2", // sun-moon
        ['\uF106'] = "M12 2 v20 M15 19 l-3 3 l-3 -3 M19 9 l3 3 l-3 3 M2 12 h20 M5 9 l-3 3 l3 3 M9 5 l3 -3 l3 3", // move
        ['\uF107'] = "M2 8 l2 2 l-2 2 l2 2 l-2 2 M22 8 l-2 2 l2 2 l-2 2 l2 2 M10 5H14A2 2 0 0 1 16 7V17A2 2 0 0 1 14 19H10A2 2 0 0 1 8 17V7A2 2 0 0 1 10 5Z", // vibrate
        ['\uF108'] = "M12 22 v-5 M15 8 V2 M17 8 a1 1 0 0 1 1 1 v4 a4 4 0 0 1 -4 4 h-4 a4 4 0 0 1 -4 -4 V9 a1 1 0 0 1 1 -1 Z M9 8 V2", // plug
        ['\uF109'] = "M10 16 h.01 M10 8 v4 M14 6 h2 a2 2 0 0 1 2 2 v8 a2 2 0 0 1 -2 2 h-2 M22 14 v-4 M6 18 H4 a2 2 0 0 1 -2 -2 V8 a2 2 0 0 1 2 -2 h2", // battery-warning
    };

    private static readonly Dictionary<char, Geometry> Cache = [];

    public static Geometry? Get(string glyph)
    {
        if (string.IsNullOrEmpty(glyph)) return null;
        char c = glyph[0];
        if (Cache.TryGetValue(c, out var g)) return g;
        if (!Paths.TryGetValue(c, out var d)) return null;
        g = StreamGeometry.Parse(d);
        Cache[c] = g;
        return g;
    }
}
