using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

/// <summary>匯出畫面。此處只處理焦點、按鍵與預覽表格的欄位，狀態都在 <see cref="ExportViewModel"/>。</summary>
public partial class ExportView : UserControl
{
    private ExportViewModel? _model;
    private IReadOnlyList<string> _columns = [];

    public ExportView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    public void FocusContent()
    {
        ExportScroll.ScrollToTop();
        DatasetBox.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // 匯出中不能返回，須先取消。
        if (e.Key == Key.Escape && _model is not null)
        {
            _model.CloseCommand.Execute();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = e.NewValue as ExportViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
            ShowColumns(_model.PreviewColumns);
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ExportViewModel.PreviewColumns):
                ShowColumns(_model!.PreviewColumns);
                break;
            case nameof(ExportViewModel.PreviewRows):
                // 重新查詢時保留原本的高度，避免勾選欄位時整頁跳動。
                PreviewArea.MinHeight = _model!.Preview.IsLoading ? PreviewArea.ActualHeight : 0;
                break;
            case nameof(ExportViewModel.PreviewText):
                Announce(PreviewText);
                break;
            case nameof(ExportViewModel.HasNoFields):
                Announce(NoFieldsText);
                break;
            case nameof(ExportViewModel.BusyTitle):
                Announce(ExportHeading);
                break;
            case nameof(ExportViewModel.IsBusy):
            case nameof(ExportViewModel.HasResult) when _model is { HasResult: true, IsBusy: false }:
                // 等新畫面完成配置後再移動焦點。
                Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusState);
                break;
        }
    }

    private void FocusState()
    {
        if (_model is { IsBusy: true })
        {
            ExportHeading.Focus();
        }
        else if (_model is { HasResult: true })
        {
            ExportScroll.ScrollToTop();
            ResultCard.Focus();
        }
    }

    private void ShowColumns(IReadOnlyList<string> columns)
    {
        if (columns.SequenceEqual(_columns))
        {
            return;
        }

        _columns = columns;
        var view = new GridView { AllowsColumnReorder = false };
        for (var index = 0; index < columns.Count; index++)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetResourceReference(StyleProperty, "MonoCell");
            text.SetBinding(TextBlock.TextProperty, new Binding($"{nameof(ExportPreviewRow.Cells)}[{index}]") { Mode = BindingMode.OneTime });
            view.Columns.Add(new GridViewColumn
            {
                // 底線在標題中不是快速鍵。
                Header = new TextBlock { Text = columns[index] },
                Width = columns[index] is "time_utc" or "uri_stem" ? 230 : Math.Max(90, columns[index].Length * 8 + 24),
                CellTemplate = new DataTemplate { VisualTree = text },
            });
        }

        PreviewList.View = view;
    }

    private void OnPreviewWheel(object sender, MouseWheelEventArgs e)
    {
        // 表格本身不垂直捲動，滾輪改為捲動整頁。
        ExportScroll.ScrollToVerticalOffset(ExportScroll.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private void Announce(UIElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (element.IsVisible)
        {
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    });
}
