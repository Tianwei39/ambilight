using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>屏幕页：桌面取色与区域预览。</summary>
public partial class ScreenPage : UserControl
{
    private readonly ScreenViewModel _viewModel;

    public ScreenPage(ScreenViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;

        Loaded += (_, _) => _viewModel.Activate();
        Unloaded += (_, _) => _viewModel.Deactivate();
    }
}
