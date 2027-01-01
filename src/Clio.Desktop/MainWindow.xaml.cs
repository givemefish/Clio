using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

public partial class MainWindow : Window
{
    /// <summary>表頭、水平捲軸與至少三列。</summary>
    private const double MinimumTableHeight = 204;

    private readonly ShellViewModel _shell;

    public MainWindow(ShellViewModel shell)
    {
        _shell = shell;
        InitializeComponent();
        DataContext = shell;
        shell.PropertyChanged += OnShellChanged;
        Loaded += (_, _) => FocusCurrentPhase();
        PreparationForm.LayoutUpdated += (_, _) => FitPreparation();
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.Phase):
                // 等新畫面完成配置後再移動焦點。
                Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusCurrentPhase);
                break;
            case nameof(ShellViewModel.Notice) when _shell.Notice is not null:
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Announce(NoticeText));
                break;
            case nameof(ShellViewModel.BusyTitle):
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Announce(BusyHeading));
                break;
        }
    }

    private void FocusCurrentPhase()
    {
        switch (_shell.Phase)
        {
            case ShellPhase.Empty:
                EmptyOpenButton.Focus();
                break;
            case ShellPhase.Prepared:
                PreparationScroll.ScrollToTop();
                StartImportButton.Focus();
                break;
            case ShellPhase.Importing or ShellPhase.Canceling:
                BusyHeading.Focus();
                break;
            case ShellPhase.Results:
                ExplorerView.FocusContent();
                break;
        }
    }

    /// <summary>有空間時表格填滿剩餘高度，不足時保留最小高度，由外層捲動。</summary>
    private void FitPreparation()
    {
        if (!PreparationScroll.IsVisible)
        {
            return;
        }

        var others = PreparationForm.Children.Cast<UIElement>().Where(c => c != TableScroll).Sum(c => c.DesiredSize.Height);
        var height = Math.Max(PreparationScroll.ActualHeight, others + MinimumTableHeight);
        if (double.IsNaN(PreparationForm.Height) || Math.Abs(PreparationForm.Height - height) > 0.5)
        {
            PreparationForm.Height = height;
        }
    }

    private void OnRowsWheel(object sender, MouseWheelEventArgs e)
    {
        // 表格捲到底後，滾輪改為捲動整個確認區。
        var rows = (ScrollViewer)VisualTreeHelper.GetChild(PreparedRows, 0);
        if (e.Delta > 0 ? rows.VerticalOffset <= 0 : rows.VerticalOffset >= rows.ScrollableHeight)
        {
            PreparationScroll.ScrollToVerticalOffset(PreparationScroll.VerticalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private void OnRemoveRule(object sender, RoutedEventArgs e) =>
        // 這一列會消失，由儲存選項接住焦點。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => SaveRulesBox.Focus());

    private static void Announce(UIElement element) =>
        UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = _shell.CanOpen && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            _ = _shell.DropAsync(paths);
        }

        e.Handled = true;
    }
}
