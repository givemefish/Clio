using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

/// <summary>清單與明細。此處只處理版面、焦點與按鍵，狀態都在 <see cref="ExplorerViewModel"/>。</summary>
public partial class ExplorerView : UserControl
{
    /// <summary>視窗寬度達到此值時並排顯示，否則以明細覆蓋清單。</summary>
    private const double WideWindowWidth = 1100;
    private const double MinimumPathWidth = 160;
    private const double MinimumListWidth = 480;
    private const double MinimumDetailWidth = 280;

    public static readonly DependencyProperty OpenFilesCommandProperty =
        DependencyProperty.Register(nameof(OpenFilesCommand), typeof(ICommand), typeof(ExplorerView));

    public static readonly DependencyProperty OpenFolderCommandProperty =
        DependencyProperty.Register(nameof(OpenFolderCommand), typeof(ICommand), typeof(ExplorerView));

    private ExplorerViewModel? _model;
    private double _detailWidth = 340;
    private bool _isDetailOpen;
    private bool _isWide = true;

    public ExplorerView()
    {
        InitializeComponent();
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
        else if (_isDetailOpen && !_isWide)
        {
            CloseDetailButton.Focus();
        }
        else
        {
            FocusList();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isDetailOpen)
        {
            _model!.CloseDetailCommand.Execute();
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

        _model = e.NewValue as ExplorerViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }

        UpdateDetail();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.Detail))
        {
            UpdateDetail();
        }
    }

    private void UpdateDetail()
    {
        var open = _model?.Detail is not null;
        if (open == _isDetailOpen)
        {
            DetailScroll.ScrollToTop();
            return;
        }

        var focusWasInDetail = DetailPanel.IsKeyboardFocusWithin;
        var focusWasInSplitter = Splitter.IsKeyboardFocusWithin;
        _isDetailOpen = open;
        ApplyLayout();
        if (!open && (focusWasInDetail || focusWasInSplitter))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusList);
        }
        else if (open && !_isWide)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => CloseDetailButton.Focus());
        }
    }

    private void UpdateWidth(double windowWidth)
    {
        var wide = windowWidth >= WideWindowWidth;
        if (wide == _isWide)
        {
            return;
        }

        // 覆蓋模式會隱藏清單與分隔線，焦點須移到仍可見的按鈕。
        var focusWillBeHidden = ListPanel.IsKeyboardFocusWithin || Splitter.IsKeyboardFocusWithin;
        _isWide = wide;
        ApplyLayout();
        if (_isDetailOpen && !wide && focusWillBeHidden)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => CloseDetailButton.Focus());
        }
    }

    private void ApplyLayout()
    {
        var sideBySide = _isDetailOpen && _isWide;
        var covering = _isDetailOpen && !_isWide;

        DetailPanel.Visibility = _isDetailOpen ? Visibility.Visible : Visibility.Collapsed;
        Splitter.Visibility = sideBySide ? Visibility.Visible : Visibility.Collapsed;
        BackText.Visibility = covering ? Visibility.Visible : Visibility.Collapsed;
        ListPanel.Visibility = covering ? Visibility.Hidden : Visibility.Visible;

        // 拖曳分隔線會改寫兩欄的寬度，每次都重設。
        ListColumn.Width = new GridLength(1, GridUnitType.Star);
        ListColumn.MinWidth = sideBySide ? MinimumListWidth : 0;
        DetailColumn.Width = new GridLength(sideBySide ? _detailWidth : 0);
        DetailColumn.MinWidth = sideBySide ? MinimumDetailWidth : 0;
        LimitDetailWidth();
        Grid.SetColumn(DetailPanel, covering ? 0 : 2);
        Grid.SetColumnSpan(DetailPanel, covering ? 3 : 1);
    }

    /// <summary>
    /// 保留清單最小寬度，其餘才給明細。取外層 Results 的寬度，因為內容過寬時 Layout 本身會被撐大。
    /// </summary>
    private void LimitDetailWidth() =>
        DetailColumn.MaxWidth = Math.Max(MinimumDetailWidth, Results.ActualWidth - MinimumListWidth - Splitter.Width);

    private void FocusList()
    {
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

    private void OnListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // GridView 沒有比例寬度，由路徑欄吸收剩餘空間。過窄時改為水平捲動。
        var others = ((GridView)RequestList.View).Columns.Where(c => c != PathColumn).Sum(c => c.ActualWidth);
        var available = e.NewSize.Width - others - SystemParameters.VerticalScrollBarWidth - 8;
        PathColumn.Width = Math.Max(MinimumPathWidth, available);
    }
}
