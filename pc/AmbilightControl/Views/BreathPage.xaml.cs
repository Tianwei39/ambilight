using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>呼吸灯页。</summary>
public partial class BreathPage : UserControl
{
    private readonly BreathViewModel _viewModel;

    public BreathPage(BreathViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        Loaded += (_, _) => _viewModel.UpdateModeText();
    }
}
