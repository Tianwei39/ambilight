using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>SoundSpectrumPage。</summary>
public partial class SoundSpectrumPage : UserControl
{
    private readonly SoundViewModel _viewModel;

    public SoundSpectrumPage(SoundViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;

        Loaded += (_, _) => _viewModel.Activate();
        Unloaded += (_, _) => _viewModel.Deactivate();
    }
}
