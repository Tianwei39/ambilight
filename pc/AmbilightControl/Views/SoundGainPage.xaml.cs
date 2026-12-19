using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>SoundGainPage。</summary>
public partial class SoundGainPage : UserControl
{
    private readonly SoundViewModel _viewModel;

    public SoundGainPage(SoundViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;

        Loaded += (_, _) => _viewModel.Activate();
        Unloaded += (_, _) => _viewModel.Deactivate();
    }
}
