using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Clio.Presentation;

namespace Clio.Desktop;

/// <summary>來源設定。此處只處理焦點、按鍵與朗讀通知，狀態都在 <see cref="SettingsViewModel"/>。</summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is SettingsViewModel settings)
            {
                Watch(settings, (nameof(SettingsViewModel.IsOutdated), OutdatedText));
                Watch(settings.Proxy, (nameof(ProxySettingsViewModel.NetworkError), NetworkErrorText),
                    (nameof(ProxySettingsViewModel.FieldError), FieldErrorText), (nameof(ProxySettingsViewModel.Problem), ProxyProblem));
                Watch(settings.Geo, (nameof(GeoDatabaseViewModel.StateText), GeoState), (nameof(GeoDatabaseViewModel.Problem), GeoProblem));
            }
        };
    }

    public void FocusContent()
    {
        SettingsScroll.ScrollToTop();
        CloseSettingsButton.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is SettingsViewModel settings)
        {
            settings.CloseCommand.Execute();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void Watch(INotifyPropertyChanged? model, params (string Property, TextBlock Text)[] messages)
    {
        if (model is null)
        {
            return;
        }

        model.PropertyChanged += (_, e) =>
        {
            foreach (var (property, text) in messages)
            {
                if (e.PropertyName == property)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Announce(text));
                }
            }
        };
    }

    private void Announce(TextBlock text)
    {
        if (text is { IsVisible: true })
        {
            text.BringIntoView();
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    // 按鈕在儲存期間停用，移除後該列也會消失，由同一區的輸入欄接住焦點。
    private void OnAddNetwork(object sender, RoutedEventArgs e) => FocusWhenReady(NetworkBox);

    private void OnRemoveNetwork(object sender, RoutedEventArgs e) => FocusWhenReady(NetworkBox);

    private void OnAddField(object sender, RoutedEventArgs e) => FocusWhenReady(FieldBox);

    private void OnRemoveField(object sender, RoutedEventArgs e) => FocusWhenReady(FieldBox);

    private void OnResetProxy(object sender, RoutedEventArgs e) => FocusWhenReady(NetworkBox);

    private void OnGeoButton(object sender, RoutedEventArgs e) => FocusWhenReady(ChooseGeoButton);

    /// <summary>Click 先於 Command 執行，因此排到命令之後。目標停用時等它恢復。</summary>
    private void FocusWhenReady(UIElement element, bool hasWaited = false) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        // 等待期間使用者可能已關閉設定或移到其他位置，此時不搶走焦點。
        if (!IsVisible || (hasWaited && IsFocusInUse()))
        {
            return;
        }

        if (element.IsEnabled)
        {
            element.Focus();
            return;
        }

        void OnEnabled(object sender, DependencyPropertyChangedEventArgs e)
        {
            element.IsEnabledChanged -= OnEnabled;
            FocusWhenReady(element, hasWaited: true);
        }

        element.IsEnabledChanged += OnEnabled;
    });

    private bool IsFocusInUse() =>
        IsKeyboardFocusWithin && Keyboard.FocusedElement is Control { IsVisible: true, IsEnabled: true } focused
        && focused != SettingsScroll && focused != CancelGeoButton;
}
