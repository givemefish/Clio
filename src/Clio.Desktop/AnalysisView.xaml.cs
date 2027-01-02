using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

/// <summary>趨勢與統計。此處只處理焦點、按鍵與表格選取，狀態都在 <see cref="AnalysisViewModel"/>。</summary>
public partial class AnalysisView : UserControl
{
    private const double MinimumChartHeight = 140;
    private const double MaximumChartHeight = 220;

    private const double MinimumGroupNameWidth = 130;

    private bool _isSelecting;
    private bool _focusGroup;

    public AnalysisView()
    {
        InitializeComponent();
        var columns = ((GridView)GroupList.View).Columns;
        columns.Move(columns.IndexOf(GroupNameColumn), 0);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is AnalysisViewModel old)
            {
                old.Groups.PropertyChanged -= OnGroupsChanged;
            }

            if (e.NewValue is AnalysisViewModel model)
            {
                model.Groups.PropertyChanged += OnGroupsChanged;
            }
        };
    }

    private AnalysisViewModel? Model => DataContext as AnalysisViewModel;

    /// <summary>沒有更合適的位置時，由第一個輸入欄接住焦點。</summary>
    public void FocusContent() => UriBox.Focus();

    /// <summary>從請求頁返回時，回到離開前的按鈕。</summary>
    public void FocusAfterReturn() => (ViewMatchesButton.IsEnabled ? ViewMatchesButton : (UIElement)UriBox).Focus();

    /// <summary>按下後按鈕可能消失或停用，依用途把焦點移到相鄰而仍可操作的位置。</summary>
    private void OnButtonClick(object sender, RoutedEventArgs e)
    {
        // 查看符合請求會離開這一頁，由外層移動焦點。
        if (e.OriginalSource is not FrameworkElement button || button == ViewMatchesButton)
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
            else if (button == BackStepButton)
            {
                // 還原後由原本那一組接住焦點。查詢完成前先停在按鈕或輸入欄。
                _focusGroup = true;
                FocusGroup();
                if (!BackStepButton.IsEnabled && _focusGroup)
                {
                    ByHostButton.Focus();
                }
            }
            else if (!button.IsVisible || !button.IsEnabled)
            {
                var target = button == ApplyGroupButton ? BackStepButton
                    : button == NextGroupsButton ? PreviousGroupsButton
                    : button == PreviousGroupsButton ? NextGroupsButton
                    : button == CancelGroupButton ? RetryGroupButton
                    : button == RetryGroupButton ? (CancelGroupButton.IsVisible ? CancelGroupButton : SortBox)
                    : button == ClearPeriodButton || button == ApplyPeriodButton || button == CancelPeriodButton ? EditPeriodButton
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

    /// <summary>換頁時保留表格原本的高度，捲動位置才不會跳動。</summary>
    private void OnGroupSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Height > 0)
        {
            GroupArea.MinHeight = e.NewSize.Height + GroupFrame.Margin.Top;
        }

        // GridView 沒有比例寬度，由名稱欄吸收剩餘空間。名稱欄在水平捲動時固定不動。
        var others = ((GridView)GroupList.View).Columns.Where(c => c != GroupNameColumn).Sum(c => c.Width);
        GroupNameColumn.Width = Math.Max(MinimumGroupNameWidth, e.NewSize.Width - others - SystemParameters.VerticalScrollBarWidth - 12);
    }

    private void OnGroupsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GroupListViewModel.PageText) && _focusGroup)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusGroup);
        }
    }

    /// <summary>以 Tab 進入時選取第一組，不必另外按空白鍵。</summary>
    private void OnGroupFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.OriginalSource is ListViewItem row && GroupList.SelectedItem is null)
        {
            row.IsSelected = true;
        }
    }

    /// <summary>窄視窗以左右鍵水平捲動。</summary>
    private void OnGroupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right && e.OriginalSource is ListViewItem row)
        {
            DependencyObject parent = row;
            while (parent is not (null or ScrollViewer))
            {
                parent = VisualTreeHelper.GetParent(parent);
            }

            if (parent is ScrollViewer scroll)
            {
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + (e.Key == Key.Right ? 32 : -32));
                e.Handled = true;
            }
        }
    }

    /// <summary>回上一步之後，把焦點放回原本套用的那一組。</summary>
    private void FocusGroup()
    {
        if (!_focusGroup || Model is not { Groups: { Panel.IsLoading: false } groups })
        {
            return;
        }

        _focusGroup = false;
        // 查詢期間使用者已移到別處時不搶回焦點。
        if (!BackStepButton.IsKeyboardFocused && !ByHostButton.IsKeyboardFocused && Keyboard.FocusedElement is UIElement { IsVisible: true } and not Window
            || groups.Selected is not { } row)
        {
            return;
        }

        GroupList.UpdateLayout();
        GroupList.ScrollIntoView(row);
        GroupList.UpdateLayout();
        (GroupList.ItemContainerGenerator.ContainerFromItem(row) as ListViewItem)?.Focus();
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
