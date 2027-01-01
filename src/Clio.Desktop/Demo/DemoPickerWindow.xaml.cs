using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clio.Demo;

namespace Clio.Desktop.Demo;

public partial class DemoPickerWindow : Window
{
    private sealed record Item(DemoScenario Scenario, string Text)
    {
        public override string ToString() => Text;
    }

    public DemoPickerWindow(bool folder)
    {
        InitializeComponent();
        Title = folder ? "開啟資料夾 · 示範資料" : "開啟檔案 · 示範資料";
        Scenarios.ItemsSource = new Item[]
        {
            new(DemoScenario.Samples, "A.log、B.log：4 筆請求、3 筆解析問題"),
            new(DemoScenario.Slow, "A.log、B.log：慢速匯入，可測試取消"),
            new(DemoScenario.Failure, "A.log、B.log：B.log 沒有讀取權限"),
            new(DemoScenario.Empty, "Empty.log：沒有請求或問題"),
            new(DemoScenario.IssuesOnly, "Broken.log：只有解析問題"),
            new(DemoScenario.Paging, "Paging.log：401 筆請求，可測試翻頁"),
        };
        Scenarios.SelectedIndex = 0;
        Loaded += (_, _) => ((ListBoxItem)Scenarios.ItemContainerGenerator.ContainerFromIndex(0)).Focus();
    }

    public DemoScenario Scenario => ((Item)Scenarios.SelectedItem).Scenario;

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Scenarios, (DependencyObject)e.OriginalSource) is ListBoxItem)
        {
            DialogResult = true;
        }
    }
}
