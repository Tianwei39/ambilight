using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>自动模式页。</summary>
public partial class AutoPage : UserControl
{
    private readonly AutoViewModel _viewModel;

    public AutoPage(AutoViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        Loaded += (_, _) => _viewModel.UpdateModeText();
    }
}
