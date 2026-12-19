using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>连接页：串口选择与链路状态。</summary>
public partial class ConnectionPage : UserControl
{
    public ConnectionPage(ConnectionViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
