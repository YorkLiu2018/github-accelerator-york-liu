using System.Windows;
using GitHubAccelerator.App.ViewModels;

namespace GitHubAccelerator.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
