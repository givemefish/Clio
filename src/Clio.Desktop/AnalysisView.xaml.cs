using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

/// <summary>趨勢與統計。此處只處理焦點、按鍵與表格選取，狀態都在 <see cref="AnalysisViewModel"/>。</summary>
public partial class AnalysisView : UserControl
{
    private const double MinimumChartHeight = 140;
    private const double MaximumChartHeight = 220;

    private bool _isSelecting;

    public AnalysisView() => InitializeComponent();

    private AnalysisViewModel? Model => DataContext as AnalysisViewModel;

    /// <summary>沒有更合適的位置時，由第一個輸入欄接住焦點。</summary>
    public void FocusContent() => UriBox.Focus();

    /// <summary>按下後按鈕可能消失或停用，依用途把焦點移到相鄰而仍可操作的位置。</summary>
    private void OnButtonClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement button)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (button == EditPeriodButton && StartBox.IsVisible)
            {
                FocusAll(StartBox);
            }
            else if (button == ApplyPeriodButton && StartBox.IsVisible)
            {
                // 輸入無效，焦點指向出錯的欄位。
                FocusAll(Model?.StartError is not null ? StartBox : EndBox);
            }
            else if (button == ApplyButton && Model?.StatusError is not null)
            {
                FocusAll(StatusCodeBox);
            }
            else if (!button.IsVisible || !button.IsEnabled)
            {
                var target = button == ClearPeriodButton || button == ApplyPeriodButton || button == CancelPeriodButton ? EditPeriodButton
                    : button == CancelQueryButton && RetryQueryButton.IsVisible ? RetryQueryButton
                    : button == RetryQueryButton && CancelQueryButton.IsVisible ? CancelQueryButton
                    : (UIElement)UriBox;
                (target.IsEnabled ? target : UriBox).Focus();
            }
        });
    }

    /// <summary>視窗很矮時縮小圖表，讓整張圖不必捲動就能框選。</summary>
    private void OnScrollSizeChanged(object sender, SizeChangedEventArgs e) =>
        Chart.Height = Math.Clamp(e.NewSize.Height - 12, MinimumChartHeight, MaximumChartHeight);

    /// <summary>重新查詢時保留摘要原本的高度，下方的圖才不會跳動。</summary>
    private void OnSummarySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Height > 0)
        {
            SummaryArea.MinHeight = e.NewSize.Height;
        }
    }

    private static void FocusAll(TextBox box)
    {
        box.Focus();
        box.SelectAll();
        // 連同下方的錯誤訊息一起捲入畫面。
        (box.Parent as FrameworkElement)?.BringIntoView();
    }

    private void OnConditionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Model?.ApplyCommand.Execute();
            e.Handled = true;
        }
    }

    private void OnEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is TextBox)
        {
            Model?.ApplyPeriodCommand.Execute();
            FocusAfterEditing();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Model?.CancelEditPeriodCommand.Execute();
            FocusAfterEditing();
            e.Handled = true;
        }
    }

    private void FocusAfterEditing() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (StartBox.IsVisible)
        {
            FocusAll(Model?.StartError is not null ? StartBox : EndBox);
        }
        else
        {
            (EditPeriodButton.IsEnabled ? EditPeriodButton : (UIElement)UriBox).Focus();
        }
    });

    /// <summary>表格選取就是尚未套用的框選。以 Ctrl 造成的不連續選取補成連續範圍，與實際套用的範圍一致。</summary>
    private void OnBucketsSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_isSelecting || Model is not { } model || BucketTable.SelectedItems.Count == 0)
        {
            return;
        }

        var selected = BucketTable.SelectedItems.Cast<TrendBucketRow>().ToList();
        var (first, last) = (selected.Min(r => r.Index), selected.Max(r => r.Index));
        if (selected.Count != last - first + 1)
        {
            _isSelecting = true;
            foreach (var row in model.Rows.Skip(first).Take(last - first + 1).Except(selected))
            {
                BucketTable.SelectedItems.Add(row);
            }

            _isSelecting = false;
        }

        model.MoveTo(first, extend: false);
        if (last > first)
        {
            model.MoveTo(last, extend: true);
        }
    }

    private void OnTableKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is ListViewItem)
        {
            Model?.CommitSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && Model is { PreviewBuckets: not null } model)
        {
            model.CancelSelection();
            BucketTable.SelectedIndex = model.CurrentIndex;
            e.Handled = true;
        }
    }
}
