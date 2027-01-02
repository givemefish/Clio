using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

/// <summary>
/// 以 WPF 內建繪圖呈現最多 360 桶。此處只負責座標、繪製與輸入，數值、刻度與框選都在 <see cref="AnalysisViewModel"/>。
/// </summary>
public sealed class TrendChart : FrameworkElement
{
    private const double MaximumBarWidth = 32;
    private const double Top = 26;
    private const double Bottom = 26;
    private const double Right = 14;
    private const double TextSize = 12;

    public static readonly DependencyProperty MarkProperty = Register(nameof(Mark));
    public static readonly DependencyProperty ReferenceProperty = Register(nameof(Reference));
    public static readonly DependencyProperty SelectionProperty = Register(nameof(Selection));
    public static readonly DependencyProperty OutlineProperty = Register(nameof(Outline));
    public static readonly DependencyProperty GridProperty = Register(nameof(Grid));
    public static readonly DependencyProperty LabelProperty = Register(nameof(Label));
    public static readonly DependencyProperty SurfaceProperty = Register(nameof(Surface));

    private AnalysisViewModel? _model;
    private Rect _plot;
    private bool _isDragging;
    private Point _mouse;

    public TrendChart()
    {
        Focusable = true;
        SnapsToDevicePixels = true;
        DataContextChanged += (_, e) =>
        {
            StopDragging();
            if (_model is not null)
            {
                _model.PropertyChanged -= OnModelChanged;
            }

            _model = e.NewValue as AnalysisViewModel;
            if (_model is not null)
            {
                _model.PropertyChanged += OnModelChanged;
            }

            InvalidateVisual();
        };
    }

    /// <summary>資料的長條、線與點。</summary>
    public Brush Mark { get => (Brush)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    /// <summary>狀態條件之前的背景。</summary>
    public Brush Reference { get => (Brush)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }

    public Brush Selection { get => (Brush)GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }

    /// <summary>框選與目前位置的外框。</summary>
    public Brush Outline { get => (Brush)GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }

    public Brush Grid { get => (Brush)GetValue(GridProperty); set => SetValue(GridProperty, value); }

    public Brush Label { get => (Brush)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    public Brush Surface { get => (Brush)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }

    private double Slot => _plot.Width / Math.Max(1, _model?.Rows.Count ?? 0);

    /// <summary>某一桶在圖上的整個點選範圍。</summary>
    public Rect BucketArea(int index) => new(_plot.Left + index * Slot, _plot.Top, Slot, _plot.Height);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnRender(DrawingContext context)
    {
        // 透明底色讓空白處也能接收滑鼠。
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_model is not { Rows: { Count: > 0 } rows } model || ActualWidth < 80 || ActualHeight < 80)
        {
            _plot = default;
            return;
        }

        var scale = model.Scale;
        var ticks = scale.Ticks.Select(t => (t.Position, Text: Text(t.Label))).ToList();
        var left = Math.Ceiling(ticks.Max(t => t.Text.Width)) + 12;
        _plot = new Rect(left, Top, Math.Max(1, ActualWidth - left - Right), ActualHeight - Top - Bottom);

        if (model.SelectedBuckets is var (first, last))
        {
            context.DrawRectangle(Selection, null, Area(first, last));
        }

        context.DrawText(Text($"單位：{scale.Unit}"), new Point(0, 0));
        var grid = new Pen(Grid, 1);
        foreach (var (position, text) in ticks)
        {
            var y = Y(position * scale.Maximum, scale);
            context.DrawLine(grid, new Point(_plot.Left, y), new Point(_plot.Right, y));
            context.DrawText(text, new Point(left - 8 - text.Width, y - text.Height / 2));
        }

        if (model.Metric is TrendMetric.ErrorRate or TrendMetric.Latency)
        {
            DrawLine(context, model, rows, scale);
        }
        else
        {
            DrawBars(context, model, rows, scale);
        }

        DrawTimes(context, model.AxisLabels);
        if (model.SelectedBuckets is var (from, to))
        {
            context.DrawRectangle(null, new Pen(Outline, 2), Area(from, to));
        }

        if (model.PreviewBuckets is var (start, end))
        {
            context.DrawRectangle(null, new Pen(Outline, 2) { DashStyle = DashStyles.Dash }, Area(start, end));
        }
        else if (IsKeyboardFocused && model.CurrentIndex >= 0)
        {
            context.DrawRectangle(null, new Pen(Label, 1.5) { DashStyle = DashStyles.Dot }, Area(model.CurrentIndex, model.CurrentIndex));
        }

        if (model.HoverIndex >= 0)
        {
            var x = Center(model.HoverIndex);
            context.DrawLine(new Pen(Label, 1), new Point(x, _plot.Top), new Point(x, _plot.Bottom));
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_model is not { HasChart: true } model)
        {
            return;
        }

        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var last = model.Rows.Count - 1;
        var current = model.CurrentIndex;
        int? target = e.Key switch
        {
            // 第一次按鍵由已選取的時段開始，沒有時由頭尾開始。
            Key.Right => current < 0 ? model.SelectedBuckets?.First ?? 0 : current + 1,
            Key.Left => current < 0 ? model.SelectedBuckets?.Last ?? last : current - 1,
            Key.Home => 0,
            Key.End => last,
            _ => null,
        };
        if (target is { } index)
        {
            StopDragging();
            model.HoverIndex = -1;
            model.MoveTo(index, shift);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            StopDragging();
            model.CommitSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            StopDragging();
            e.Handled = model.CancelSelection();
        }

        if (e.Handled)
        {
            // 套用後上方會多出說明文字，等版面更新再把整張圖捲入畫面。
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => BringIntoView());
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var point = e.GetPosition(this);
        if (_model is not { HasChart: true } model || !_plot.Contains(point))
        {
            return;
        }

        Focus();
        _isDragging = CaptureMouse();
        if (_isDragging)
        {
            model.HoverIndex = -1;
            model.MoveTo(IndexAt(point), extend: false);
            model.MoveTo(IndexAt(point), extend: true);
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_model is not { HasChart: true } model)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (_isDragging)
        {
            model.MoveTo(IndexAt(point), extend: true);
        }
        else if (PointToScreen(point) is var screen && screen != _mouse)
        {
            // 版面捲動也會觸發此事件。游標沒有真的移動時，保留鍵盤的讀值。
            _mouse = screen;
            model.HoverIndex = _plot.Contains(point) ? IndexAt(point) : -1;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_model is not null)
        {
            _model.HoverIndex = -1;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_isDragging)
        {
            StopDragging();
            _model?.CommitSelection();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_isDragging)
        {
            // 切換視窗等原因中斷拖曳，不可當成放開套用。
            _isDragging = false;
            _model?.CancelSelection();
        }
    }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(TrendChart), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AnalysisViewModel.Rows))
        {
            // 資料已更換，拖曳的起點不再有意義。
            StopDragging();
        }

        InvalidateVisual();
        if (e.PropertyName is nameof(AnalysisViewModel.Readout) && UIElementAutomationPeer.FromElement(this) is Peer peer)
        {
            peer.RaiseReadout(_model!.Readout);
        }
    }

    private void StopDragging()
    {
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
        }
    }

    private int IndexAt(Point point) => Math.Clamp((int)Math.Floor((point.X - _plot.Left) / Slot), 0, _model!.Rows.Count - 1);

    private double Center(int index) => _plot.Left + (index + 0.5) * Slot;

    private double Y(double value, AxisScale scale) => _plot.Bottom - _plot.Height * Math.Clamp(value / scale.Maximum, 0, 1);

    private Rect Area(int first, int last) => new(BucketArea(first).TopLeft, BucketArea(last).BottomRight);

    private void DrawBars(DrawingContext context, AnalysisViewModel model, IReadOnlyList<TrendBucketRow> rows, AxisScale scale)
    {
        // 桶很窄時不留空隙，避免長條消失。
        var width = Math.Min(MaximumBarWidth, Slot >= 4 ? Slot - 2 : Slot);
        foreach (var row in rows)
        {
            if (model.HasStatus)
            {
                Bar(row.Reference(model.Metric), Reference, row.Index);
            }

            Bar(row.Value(model.Metric), Mark, row.Index);
        }

        void Bar(double? value, Brush brush, int index)
        {
            if (value is { } number)
            {
                // 0 畫成貼齊底線的短線，和沒有資料區分。
                var top = Math.Min(Y(number, scale), _plot.Bottom - 2);
                context.DrawRectangle(brush, null, new Rect(Center(index) - width / 2, top, width, _plot.Bottom - top));
            }
        }
    }

    private void DrawLine(DrawingContext context, AnalysisViewModel model, IReadOnlyList<TrendBucketRow> rows, AxisScale scale)
    {
        var points = rows.Select(r => r.Value(model.Metric) is { } value ? new Point(Center(r.Index), Y(value, scale)) : (Point?)null).ToList();
        var pen = new Pen(Mark, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (var i = 1; i < points.Count; i++)
        {
            if (points[i - 1] is { } from && points[i] is { } to)
            {
                context.DrawLine(pen, from, to);
            }
        }

        for (var i = 0; i < points.Count; i++)
        {
            // 桶很密時只標出前後都沒有值的點，否則單一值會看不見。
            var isolated = (i == 0 || points[i - 1] is null) && (i == points.Count - 1 || points[i + 1] is null);
            if (points[i] is { } point && (isolated || Slot >= 14))
            {
                context.DrawEllipse(Mark, new Pen(Surface, 2), point, 5, 5);
            }
        }
    }

    private void DrawTimes(DrawingContext context, IReadOnlyList<string> labels)
    {
        var widest = Text(labels.MaxBy(l => l.Length)!).Width + 16;
        var step = Math.Max(1, (int)Math.Ceiling(widest / Slot));
        for (var i = 0; i < labels.Count; i += step)
        {
            var text = Text(labels[i]);
            var x = Math.Min(Center(i) - text.Width / 2, ActualWidth - text.Width);
            context.DrawText(text, new Point(Math.Max(0, x), _plot.Bottom + 6));
        }
    }

    private FormattedText Text(string text) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        TextSize, Label, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>輔助技術讀到的內容與畫面的讀值相同。完整資料在桶資料表。</summary>
    private sealed class Peer(TrendChart owner) : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        private string _last = "";

        public bool IsReadOnly => true;

        public string Value => ((TrendChart)Owner)._model?.Readout ?? "";

        public void SetValue(string value) => throw new InvalidOperationException();

        public void RaiseReadout(string value)
        {
            var old = _last;
            _last = value;
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, value);
        }

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetLocalizedControlTypeCore() => "圖表";

        protected override string GetClassNameCore() => nameof(TrendChart);

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }
}
