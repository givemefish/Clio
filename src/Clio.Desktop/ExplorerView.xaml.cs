using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

/// <summary>來源、清單與明細。此處只處理版面、焦點與按鍵，狀態都在 <see cref="ExplorerViewModel"/>。</summary>
public partial class ExplorerView : UserControl
{
    /// <summary>視窗寬度達到此值時並排顯示，否則以來源或明細覆蓋清單。</summary>
    private const double WideWindowWidth = 1131;
    private const double SourcePanelWidth = 244;
    private const double SourcePanelGap = 14;
    private const double MinimumPathWidth = 160;
    private const double MinimumListWidth = 480;
    private const double MinimumDetailWidth = 280;
    private const double MinimumListHeight = 150;

    public static readonly DependencyProperty OpenFilesCommandProperty =
        DependencyProperty.Register(nameof(OpenFilesCommand), typeof(ICommand), typeof(ExplorerView));

    public static readonly DependencyProperty OpenFolderCommandProperty =
        DependencyProperty.Register(nameof(OpenFolderCommand), typeof(ICommand), typeof(ExplorerView));

    private ExplorerViewModel? _model;
    private double _detailWidth = 340;
    private bool _isWide = true;
    private Panels _panels = new(true, false, false);

    private sealed record Panels(bool IsWide, bool Detail, bool Source)
    {
        public bool DetailCovers => Detail && !IsWide;

        public bool SourceCovers => Source && !IsWide;
    }

    public ExplorerView()
    {
        InitializeComponent();
        // 分析頁與請求頁互相切換時，原本的焦點會隨頁籤內容消失。
        AnalysisPage.ViewMatchesButton.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusList);
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) =>
        {
            var window = Window.GetWindow(this);
            window.SizeChanged += (_, _) => UpdateWidth(window.ActualWidth);
            UpdateWidth(window.ActualWidth);
        };
        Results.SizeChanged += (_, _) => LimitDetailWidth();
        // Width 是使用者調整的值。視窗縮小時 ActualWidth 會受限，不可拿來覆寫偏好。
        Splitter.DragCompleted += (_, _) => _detailWidth = DetailColumn.Width.Value;
        Splitter.KeyUp += (_, _) => _detailWidth = DetailColumn.Width.Value;
    }

    public ICommand? OpenFilesCommand
    {
        get => (ICommand?)GetValue(OpenFilesCommandProperty);
        set => SetValue(OpenFilesCommandProperty, value);
    }

    public ICommand? OpenFolderCommand
    {
        get => (ICommand?)GetValue(OpenFolderCommandProperty);
        set => SetValue(OpenFolderCommandProperty, value);
    }

    private ListView ActiveList => _model?.Tab == ExplorerTab.Issues ? IssueList : RequestList;

    /// <summary>完成匯入或回到結果時，把焦點放在可操作的位置。</summary>
    public void FocusContent()
    {
        if (_model is null)
        {
            return;
        }

        if (_model.IsSessionEmpty)
        {
            ReopenButton.Focus();
        }
        else if (_panels.DetailCovers)
        {
            CloseDetailButton.Focus();
        }
        else if (_panels.SourceCovers)
        {
            FocusTree();
        }
        else
        {
            FocusList();
        }
    }

    /// <summary>關閉匯出畫面後回到入口。</summary>
    public void FocusExport() => ExportButton.Focus();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _model is not null)
        {
            if (_panels.Source && (SourcePanel.IsKeyboardFocusWithin || _panels.SourceCovers))
            {
                _model.IsSourcePanelOpen = false;
                e.Handled = true;
            }
            else if (_panels.Detail)
            {
                _model.CloseDetailCommand.Execute();
                e.Handled = true;
            }
        }

        base.OnKeyDown(e);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = e.NewValue as ExplorerViewModel;
        if (_model is not null)
        {
            _model.IsWide = _isWide;
            _model.PropertyChanged += OnModelChanged;
        }

        UpdatePanels();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.Detail))
        {
            DetailScroll.ScrollToTop();
            UpdatePanels();
        }
        else if (e.PropertyName == nameof(ExplorerViewModel.IsSourcePanelOpen))
        {
            UpdatePanels();
        }
        else if (e.PropertyName is nameof(ExplorerViewModel.Requests) or nameof(ExplorerViewModel.Issues))
        {
            ResetScroll(e.PropertyName == nameof(ExplorerViewModel.Issues) ? IssueList : RequestList);
        }
    }

    private void UpdateWidth(double windowWidth)
    {
        _isWide = windowWidth >= WideWindowWidth;
        if (_model is not null)
        {
            _model.IsWide = _isWide;
        }

        UpdatePanels();
    }

    /// <summary>套用版面，並在原本的焦點被隱藏時移到仍可見的位置。</summary>
    private void UpdatePanels()
    {
        var previous = _panels;
        var next = new Panels(_isWide, _model?.Detail is not null, _model is { IsSourcePanelOpen: true });
        if (next == previous)
        {
            return;
        }

        var inSource = SourcePanel.IsKeyboardFocusWithin;
        var inSplitter = Splitter.IsKeyboardFocusWithin;
        var inDetail = DetailPanel.IsKeyboardFocusWithin || inSplitter;
        var inList = ListPanel.IsKeyboardFocusWithin;
        _panels = next;
        ApplyLayout();

        Action? focus = null;
        if (next.DetailCovers)
        {
            if (!previous.Detail || inList || inSource || inSplitter)
            {
                focus = () => CloseDetailButton.Focus();
            }
        }
        else if (next.SourceCovers)
        {
            if (!previous.SourceCovers)
            {
                focus = FocusTree;
            }
        }
        else if (inSource && !next.Source)
        {
            focus = next.IsWide ? () => SourceButton.Focus() : FocusList;
        }
        else if (inDetail && !next.Detail)
        {
            focus = FocusList;
        }

        if (focus is not null)
        {
            // 等新版面完成配置後再移動焦點。
            Dispatcher.BeginInvoke(DispatcherPriority.Input, focus);
        }
    }

    private void ApplyLayout()
    {
        var detailBeside = _panels is { Detail: true, IsWide: true };
        var sourceBeside = _panels is { Source: true, IsWide: true };
        var covered = _panels.DetailCovers || _panels.SourceCovers;

        SourcePanel.Visibility = _panels.Source && !_panels.DetailCovers ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Visibility = _panels.Detail ? Visibility.Visible : Visibility.Collapsed;
        Splitter.Visibility = detailBeside ? Visibility.Visible : Visibility.Collapsed;
        SourceBackText.Visibility = _panels.SourceCovers ? Visibility.Visible : Visibility.Collapsed;
        BackText.Visibility = _panels.DetailCovers ? Visibility.Visible : Visibility.Collapsed;
        ListPanel.Visibility = covered ? Visibility.Hidden : Visibility.Visible;

        SourceColumn.Width = new GridLength(sourceBeside ? SourcePanelWidth + SourcePanelGap : 0);
        SourcePanel.Margin = new Thickness(0, 0, sourceBeside ? SourcePanelGap : 0, 0);
        Grid.SetColumnSpan(SourcePanel, _panels.SourceCovers ? 4 : 1);

        // 拖曳分隔線會改寫兩欄的寬度，每次都重設。
        ListColumn.Width = new GridLength(1, GridUnitType.Star);
        ListColumn.MinWidth = detailBeside ? MinimumListWidth : 0;
        DetailColumn.Width = new GridLength(detailBeside ? _detailWidth : 0);
        DetailColumn.MinWidth = detailBeside ? MinimumDetailWidth : 0;
        LimitDetailWidth();
        Grid.SetColumn(DetailPanel, _panels.DetailCovers ? 0 : 3);
        Grid.SetColumnSpan(DetailPanel, _panels.DetailCovers ? 4 : 1);
    }

    /// <summary>
    /// 保留來源與清單最小寬度，其餘才給明細。取外層 Results 的寬度，因為內容過寬時 Layout 本身會被撐大。
    /// </summary>
    private void LimitDetailWidth() => DetailColumn.MaxWidth = Math.Max(
        MinimumDetailWidth, Results.ActualWidth - SourceColumn.Width.Value - MinimumListWidth - Splitter.Width);

    private void FocusTree()
    {
        // 樹狀清單會把焦點交給目前選取的節點。
        SourceTree.UpdateLayout();
        SourceTree.Focus();
    }

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && SourceTree.SelectedItem is SourceNode node)
        {
            node.ToggleCommand.Execute();
            e.Handled = true;
        }
    }

    private void OnFilterClick(object sender, RoutedEventArgs e) =>
        // 標籤移除後按鈕會消失，由清除篩選或來源按鈕接住焦點。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            // 剛停用的按鈕仍可能暫時持有焦點，不能以 Focus 的傳回值判斷。
            (ClearFilterButton.IsEnabled ? ClearFilterButton : SourceButton).Focus();
        });

    private void FocusList()
    {
        if (_model is { IsAnalysisTab: true })
        {
            AnalysisPage.FocusContent();
            return;
        }

        var list = ActiveList;
        if (list.SelectedItem is null)
        {
            list.Focus();
            return;
        }

        list.ScrollIntoView(list.SelectedItem);
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) is ListViewItem row)
        {
            row.Focus();
        }
    }

    /// <summary>
    /// 換頁時先清空清單。若原本曾捲動，WPF 的虛擬化面板會記成「停在末端」，下一頁便從最後一列開始。
    /// 重新指定 ScrollOwner 會清除這項記錄，新的一頁固定從第一列開始。
    /// </summary>
    private static void ResetScroll(ListView list)
    {
        // 尚未顯示過的頁籤還沒有面板。
        if (FindPanel(list) is { ScrollOwner: { } owner } panel)
        {
            panel.ScrollOwner = null;
            panel.ScrollOwner = owner;
            owner.InvalidateScrollInfo();
        }
    }

    private static VirtualizingStackPanel? FindPanel(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if ((child as VirtualizingStackPanel ?? FindPanel(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is ListViewItem)
        {
            _model?.OpenDetailCommand.Execute();
            e.Handled = true;
        }
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement((ListView)sender, (DependencyObject)e.OriginalSource) is ListViewItem)
        {
            _model?.OpenDetailCommand.Execute();
        }
    }

    private void OnPagerClick(object sender, RoutedEventArgs e)
    {
        // Click 先於 Command 執行。到首頁或末頁時按鈕會停用，改由另一個方向接住焦點。
        var (clicked, other) = sender == NextButton ? (NextButton, PreviousButton) : (PreviousButton, NextButton);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!clicked.IsEnabled)
            {
                other.Focus();
            }
        });
    }

    private void OnCancelPageClick(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => RetryPageButton.Focus());

    /// <summary>條件標籤移除後會消失，由清除或返回按鈕接住焦點。整列都消失時交給清單。</summary>
    private void OnConditionClick(object sender, RoutedEventArgs e)
    {
        var source = e.OriginalSource;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (source == ReturnButton)
            {
                AnalysisPage.FocusAfterReturn();
            }
            else if (ClearConditionsInListButton.IsVisible)
            {
                ClearConditionsInListButton.Focus();
            }
            else if (ReturnButton.IsVisible)
            {
                ReturnButton.Focus();
            }
            else
            {
                FocusList();
            }
        });
    }

    private void OnConditionBarVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateRequestArea();

    private void OnRequestAreaChanged(object sender, SizeChangedEventArgs e) => UpdateRequestArea();

    /// <summary>沒有條件列時清單剛好填滿。有條件列時清單至少保留固定高度，其餘由外層捲動。</summary>
    private void UpdateRequestArea()
    {
        var available = Math.Floor(RequestScroll.ActualHeight);
        var bar = ConditionBar.IsVisible ? ConditionBar.ActualHeight : 0;
        RequestArea.Height = bar > 0 ? Math.Max(available, Math.Ceiling(bar + MinimumListHeight)) : available;

        // 載入與無資料的說明放在條件列以下。
        PageState.Margin = new Thickness(0, bar > 0 ? Tabs.ActualHeight - RequestScroll.ActualHeight + bar : 0, 0, 0);
    }

    private void OnRetryPageClick(object sender, RoutedEventArgs e) =>
        // 重試後按鈕會消失，由清單接住焦點。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusList);

    private void OnListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // GridView 沒有比例寬度，由路徑欄吸收剩餘空間。過窄時改為水平捲動。
        var others = ((GridView)RequestList.View).Columns.Where(c => c != PathColumn).Sum(c => c.ActualWidth);
        var available = e.NewSize.Width - others - SystemParameters.VerticalScrollBarWidth - 8;
        PathColumn.Width = Math.Max(MinimumPathWidth, available);
    }
}
