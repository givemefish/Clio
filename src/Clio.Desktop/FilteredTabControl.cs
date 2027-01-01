using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Clio.Desktop;

/// <summary>頁籤與內容之間有一列共用的篩選列，由 <see cref="FrameworkElement.Tag"/> 提供。</summary>
public sealed class FilteredTabControl : TabControl
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>內建的 Peer 只列出頁籤，須另外補上篩選列，輔助技術才讀得到。</summary>
    private sealed class Peer(FilteredTabControl owner) : TabControlAutomationPeer(owner)
    {
        protected override List<AutomationPeer> GetChildrenCore()
        {
            var children = base.GetChildrenCore() ?? [];
            if (((FilteredTabControl)Owner).Tag is UIElement bar && CreatePeerForElement(bar) is { } peer)
            {
                children.Add(peer);
            }

            return children;
        }
    }
}
