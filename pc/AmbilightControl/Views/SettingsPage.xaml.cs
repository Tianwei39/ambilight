using System.Windows.Controls;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Views;

/// <summary>设置页：参数与持久化。</summary>
public partial class SettingsPage : UserControl
{
    public SettingsPage(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
