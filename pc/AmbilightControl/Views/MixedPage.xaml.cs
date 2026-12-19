using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>混合模式页。</summary>
public partial class MixedPage : UserControl
{
    private readonly MixedViewModel _viewModel;

    public MixedPage(MixedViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        Loaded += (_, _) => _viewModel.UpdateModeText();
    }
}
